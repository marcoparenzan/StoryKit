namespace StoryImages.UI;

/// <summary>A file chosen for the next message, not yet in the set.</summary>
public sealed record PendingFile(string Name, byte[] Bytes);

/// <summary>A picture about to be made, with everything that would be sent.</summary>
public sealed record Planned(PictureRequest Request, string Prompt, IReadOnlyList<(string File, ReferenceRole? Role)> References);

/// <summary>Talking about the set and making pictures.</summary>
public sealed partial class ImagesController
{
    public const int MaxPendingFiles = 6;
    public const int MaxReferencesSent = 8;

    private readonly List<PendingFile> pending = [];
    private CancellationTokenSource? asking;
    private CancellationTokenSource? making;
    /// <summary>The series being made goes over many items.</summary>
    private bool spanning;

    public string Draft { get; set; } = "";
    public IReadOnlyList<PendingFile> Pending => pending;
    public string? AssistantUnavailable => assistant.Unavailable;
    public string AssistantName => assistant.Name;
    public string? MakerUnavailable => maker.Unavailable;
    public string MakerName => maker.Name;

    public bool Asking => asking is not null;
    public string Streamed { get; private set; } = "";
    public bool CanSend => Session is not null && !Asking && (Draft.Trim().Length > 0 || pending.Count > 0);

    public void Attach(string name, byte[] bytes)
    {
        if (bytes.Length > Attachments.MaxBytes) Report($"'{name}' is larger than {Attachments.MaxBytes / 1024 / 1024} MB.", error: true);
        else if (pending.Count >= MaxPendingFiles) Report($"At most {MaxPendingFiles} files with one message.", error: true);
        else
        {
            pending.Add(new PendingFile(Names.Line(Path.GetFileName(name)), bytes));
            Notify();
        }
    }

    /// <summary>Makes an attached picture a reference of the set, and takes it off the message.</summary>
    public void KeepAsReference(PendingFile file)
    {
        if (AddReference(file.Name, file.Bytes, ReferenceRole.Identity)) RemovePending(file);
    }

    public void RemovePending(PendingFile file)
    {
        if (pending.Remove(file)) Notify();
    }

    /// <summary>Stores the message being written, with its files; returns it, or null when it could not be stored.</summary>
    private ChatMessage? Store(IEnumerable<PictureRequest> requests)
    {
        ChatMessage? message = null;
        Do(session =>
        {
            var files = pending.Select(f => session.Put("attachments", f.Name, f.Bytes)).ToImmutableArray();
            message = new ChatMessage
            {
                Id = Names.NewId("m"), FromUser = true, Text = Names.Clean(Draft).Trim(), At = time.GetUtcNow(), Files = files,
                Requests = [.. requests], Pose = About,
            };
            session.Save(session.Set with { Chat = session.Set.Chat.Add(message) });
        });
        if (message is null) return null;
        Draft = "";
        pending.Clear();
        Notify();
        return message;
    }

    /// <summary>Sends the message to the assistant. Without one it is kept as a note.</summary>
    public async Task SendAsync()
    {
        if (!CanSend || Session is not { } session) return;
        // A discussion of a pose goes with its picture as it is now.
        var about = About;
        if (about is not null && assistant.Unavailable is null && (session.Set.Approved(about) ?? session.Set.Candidates(about).LastOrDefault()) is { } now
            && session.Content(now.File) is { } picture)
            pending.Insert(0, new PendingFile(SetAssistant.CurrentPrefix + about + ".png", picture));
        if (Store([]) is null) return;
        if (assistant.Unavailable is { } reason)
        {
            Report($"Kept as a note. {reason}");
            return;
        }
        var cancellation = new CancellationTokenSource();
        asking = cancellation;
        Streamed = "";
        Notify();
        try
        {
            var answer = await assistant.AskAsync(Drawn(session.Set), session.Content, arrived =>
            {
                if (!ReferenceEquals(asking, cancellation) || arrived is not ReplyText words) return;
                Streamed += words.Added;
                Progressed?.Invoke();
            }, cancellation.Token, about);
            if (!ReferenceEquals(session, Session)) return;
            var text = answer.Text;
            if (text.Length == 0 && (answer.Requests.Count > 0 || answer.Similar.Count > 0 || answer.Poses.Count > 0)) text = "Here is what I propose.";
            var removing = answer.RemovedPoses.Count > 0 || answer.RemovedReferences.Count > 0;
            if (text.Length == 0 && removing) text = "Done.";
            if (text.Length == 0)
            {
                Report("The assistant gave an empty answer.", error: true);
                return;
            }
            // What is taken off goes first, so that a pose asked for again in the same answer stays.
            if (answer.RemovedPoses.Count > 0 && RemovePoses(answer.RemovedPoses) is var gone and > 0) text += $"\n[Poses removed: {gone}]";
            if (answer.RemovedReferences.Count > 0 && RemoveReferences(answer.RemovedReferences) is var taken and > 0)
                text += $"\n[References removed: {taken}]";
            if (answer.Poses.Count > 0) text += $"\n[Poses added: {string.Join(", ", answer.Poses)}]";
            var reply = new ChatMessage
            {
                Id = Names.NewId("m"), Text = text, At = time.GetUtcNow(), Requests = [.. answer.Requests], Similar = [.. answer.Similar], Pose = about,
            };
            Edit(set => set with
            {
                Chat = set.Chat.Add(reply),
                Poses = [.. set.Poses.Concat(answer.Poses).Concat(answer.Requests.Select(r => r.Pose)).Distinct()],
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(session, Session)) Report("Stopped. The answer was not kept.");
        }
        // A provider can fail in many ways; none of them may end the window.
        catch (Exception e)
        {
            if (ReferenceEquals(session, Session)) Report($"The assistant could not answer. {Cut(e.Message.ReplaceLineEndings(" "))}", error: true);
        }
        finally
        {
            if (ReferenceEquals(asking, cancellation)) (asking, Streamed) = (null, "");
            Notify();
        }

        static string Cut(string text) => text.Length > 300 ? text[..300] + "…" : text;
    }

    public void StopAsking() => asking?.Cancel();

    // ───── making pictures ─────

    /// <summary>The pictures waiting for the person to say whether to make them.</summary>
    public IReadOnlyList<Planned>? Waiting { get; private set; }
    public bool Making => making is not null;
    /// <summary>How many pictures are made for each request.</summary>
    public int Copies { get; set; } = 1;
    public (int Current, int Total, string Pose) Progress { get; private set; }

    /// <summary>
    /// A picture asked for directly: the words in the box describe it. Nothing is made before it is confirmed.
    /// </summary>
    public void PlanFromDraft(string pose, int width, int height)
    {
        var name = Names.Slug(pose);
        if (Session is null || Making) return;
        if (name.Length == 0)
        {
            Report("Give the pose a name.", error: true);
            return;
        }
        var request = new PictureRequest(Names.NewId("q"), name, Names.Clean(Draft).Trim(),
            Math.Clamp(width, Names.MinSide, Names.MaxSide), Math.Clamp(height, Names.MinSide, Names.MaxSide));
        if (Store([request]) is null) return;
        AddPose(name);
        Plan([request.Id]);
    }

    /// <summary>Asks for one picture again, saying what should be different.</summary>
    public void PlanAgain(Picture picture, string correction)
    {
        if (Session is not { } session || Making) return;
        var earlier = session.Set.Chat.SelectMany(m => m.Requests).LastOrDefault(r => r.Pose == picture.Pose)?.Description ?? "";
        Draft = correction.Trim().Length > 0 ? $"{earlier}\nCorrection: {correction.Trim()}".Trim() : earlier;
        pending.Clear();
        Selected = null;
        PlanFromDraft(picture.Pose, picture.Width, picture.Height);
    }

    /// <summary>Shows what making these requests of the chat would send.</summary>
    public void Plan(IReadOnlyCollection<string> requestIds)
    {
        if (Session is not { } session || Making) return;
        if (maker.Unavailable is { } reason)
        {
            Report(reason, error: true);
            return;
        }
        var planned = session.Set.Chat.SelectMany(m => m.Requests).Where(r => requestIds.Contains(r.Id))
            .Select(r => Prepare(session, r)).ToList();
        Waiting = planned.Count > 0 ? planned : null;
        Notify();
    }

    /// <summary>The words and pictures that making one request of an item sends.</summary>
    private Planned Prepare(SetSession session, PictureRequest request)
    {
        // The pictures attached to the request, or to the message it answers, come first.
        var chat = session.Set.Chat;
        var at = chat.Index().FirstOrDefault(m => m.Item.Requests.Any(r => r.Id == request.Id));
        var asked = at.Item is null ? null : at.Item.FromUser ? at.Item : chat.Take(at.Index).LastOrDefault(m => m.FromUser);
        var attached = (asked?.Files ?? []).Where(f => Attachments.KindOf(f) == AttachmentKind.Image).Select(f => (f, (ReferenceRole?)null));
        var drawn = Drawn(session.Set);
        var references = drawn.References.Where(r => r.Used).OrderBy(r => r.Role).Select(r => (r.File, (ReferenceRole?)r.Role))
            .Concat(attached).Where(r => File.Exists(session.PathOf(r.Item1))).Take(MaxReferencesSent).ToList();
        return new Planned(request, SetAssistant.Prompt(drawn, request, [.. references.Select(r => (r.Item1, r.Item2))]), references);
    }

    public void CancelPlan()
    {
        Waiting = null;
        Notify();
    }

    /// <summary>One picture to be made: where it goes, how it is called while it is made, and what is sent.</summary>
    private sealed record Job(string Folder, string Label, Planned Planned, bool IsNew = false);

    /// <summary>Makes the pictures that were confirmed, one after the other; each is kept as a candidate.</summary>
    public async Task MakeAsync()
    {
        if (Waiting is not { } waiting || Making || Session is not { } session) return;
        var jobs = waiting.SelectMany(p => Enumerable.Repeat(new Job(session.Folder, p.Request.Pose, p), Math.Clamp(Copies, 1, 8))).ToList();
        Copies = 1;
        Waiting = null;
        await RunAsync(jobs, together: false);
    }

    /// <param name="together">A series over many items: it goes on while the person looks at another one.</param>
    private async Task RunAsync(IReadOnlyList<Job> jobs, bool together)
    {
        var cancellation = new CancellationTokenSource();
        (making, spanning) = (cancellation, together);
        var root = Library.Root;
        var grid = Project?.PixelGrid ?? 0;
        var made = 0;
        var problems = new List<string>();
        try
        {
            for (var i = 0; i < jobs.Count && root == Library.Root; i++)
            {
                var (folder, label, (request, prompt, references), isNew) = jobs[i];
                Progress = (i + 1, jobs.Count, label);
                Notify();
                // The item may be the one open here: then it is written through what is shown.
                SetSession Item() => Session is { } open && open.Folder == folder ? open : SetSession.Open(folder);
                try
                {
                    var source = Item();
                    var sent = references.Select(r => new ReferenceImage(Path.GetFileName(r.File), Attachments.MediaType(r.File),
                        source.Content(r.File) ?? throw new IOException($"'{Path.GetFileName(r.File)}' cannot be read."))).ToList();
                    var bytes = await maker.MakeAsync(prompt, Pixels.ShapeFor(request.Width, request.Height), sent, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (root != Library.Root) break;
                    var png = Pixels.Fit(bytes, request.Width, request.Height) ?? throw new ImageException("The answer is not a picture.");
                    if (grid > 0) png = Pixels.Blocks(png, grid) ?? png;
                    if (locks?.IsHeldByOther(this, folder) == true) throw new IOException("It is open in another window: nothing was written.");
                    var kept = Try(() =>
                    {
                        var item = Item();
                        if (isNew && item.Set.Chat.All(m => m.Requests.All(r => r.Id != request.Id)))
                            item.Save(item.Set with
                            {
                                Chat = item.Set.Chat.Add(new ChatMessage
                                {
                                    Id = Names.NewId("m"), FromUser = true, Text = "Asked together with the missing pictures.",
                                    At = time.GetUtcNow(), Requests = [request],
                                }),
                            });
                        item.AddCandidate(request.Pose, png, request.Width, request.Height, prompt, maker.Name, time.GetUtcNow());
                        item.Save(item.Set with
                        {
                            Chat = [.. item.Set.Chat.Select(m => m with { Requests = [.. m.Requests.Select(r => r.Id == request.Id ? r with { Done = true } : r)] })],
                        });
                    });
                    Notify();
                    if (kept) made++;
                    else
                    {
                        problems.Add($"{label}: {Message}");
                        break;
                    }
                }
                catch (ImageException e)
                {
                    problems.Add($"{label}: {e.Message}");
                    if (e.StopsSeries) break;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    problems.Add($"{label}: {e.Message.ReplaceLineEndings(" ")}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            problems.Add("Stopped.");
        }
        finally
        {
            if (ReferenceEquals(making, cancellation)) (making, spanning) = (null, false);
        }
        if (root == Library.Root)
            Report($"{made} of {jobs.Count} picture(s) made, waiting for you to look at them. {string.Join(" ", problems.Take(5))}".TrimEnd(),
                problems.Count > 0);
    }

    public void StopMaking() => making?.Cancel();
}
