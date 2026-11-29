using System.Text.RegularExpressions;

namespace StoryWords.UI;

/// <summary>Talking about a theme: writing, attaching, asking the model and taking up what it proposes.</summary>
public sealed partial class IdeaController
{
    public const int MaxPendingFiles = 10;

    private Composing For(string themeId) =>
        composing.TryGetValue(themeId, out var existing) ? existing : composing[themeId] = new Composing();

    /// <summary>The message being written for the current theme.</summary>
    public string Draft
    {
        get => Current is { } theme ? For(theme.Id).Draft : "";
        set
        {
            if (Current is { } theme) For(theme.Id).Draft = value;
        }
    }

    public IReadOnlyList<PendingFile> Pending => Current is { } theme ? For(theme.Id).Files : [];

    public void Attach(string name, ReadOnlySpan<byte> bytes)
    {
        if (Current is not { } theme) return;
        var files = For(theme.Id).Files;
        if (bytes.Length > Attachments.MaxBytes) Report($"'{name}' is larger than {Attachments.MaxBytes / 1024 / 1024} MB.", error: true);
        else if (files.Count >= MaxPendingFiles) Report($"At most {MaxPendingFiles} files with one message.", error: true);
        else
        {
            files.Add(new PendingFile(Texts.Line(Path.GetFileName(name)), [.. bytes]));
            if (Attachments.KindOf(name) == AttachmentKind.NotSent)
                Report($"'{name}' will be kept in the idea, but the assistant cannot read this kind of file.");
            else Notify();
        }
    }

    public void RemovePending(PendingFile file)
    {
        if (Current is { } theme && For(theme.Id).Files.Remove(file)) Notify();
    }

    /// <summary>The files that came with earlier messages of the current theme.</summary>
    public IReadOnlyList<AttachedFile> ThemeFiles => Current is { } theme && Idea is { } idea
        ? [.. theme.Messages.SelectMany(m => m.Files).Distinct().Select(id => idea.Files.FirstOrDefault(f => f.Id == id)).OfType<AttachedFile>()]
        : [];

    public bool SendsAgain(string fileId) => Current is { } theme && For(theme.Id).Again.Contains(fileId);

    /// <summary>Chooses whether an earlier file goes with the next message.</summary>
    public void SendAgain(string fileId, bool send)
    {
        if (Current is not { } theme) return;
        if (send) For(theme.Id).Again.Add(fileId);
        else For(theme.Id).Again.Remove(fileId);
        Notify();
    }

    public bool CanSend => Current is { } theme && !Busy
        && (For(theme.Id).Draft.Trim().Length > 0 || For(theme.Id).Files.Count > 0 || For(theme.Id).Again.Count > 0);

    /// <summary>What the model would receive if the message being written were sent now.</summary>
    public Context? Preview()
    {
        if (Current is not { } theme || Session is not { } session) return null;
        var written = For(theme.Id);
        var pending = written.Files.Select((f, i) => (File: new AttachedFile($"preview-{i}", f.Name, "", "", f.Bytes.Length), f.Bytes)).ToList();
        var idea = session.Idea with { Files = session.Idea.Files.AddRange(pending.Select(p => p.File)) };
        if (written.Draft.Trim().Length > 0 || pending.Count > 0 || written.Again.Count > 0)
        {
            var message = new Message
            {
                Id = "preview", FromUser = true, Text = Texts.Clean(written.Draft).Trim(),
                Files = [.. pending.Select(p => p.File.Id), .. written.Again],
            };
            idea = new AddMessage(theme.Id, message).Apply(idea);
        }
        return ContextBuilder.Build(idea, theme.Id, id => pending.Where(p => p.File.Id == id).Select(p => (ImmutableArray<byte>?)p.Bytes).FirstOrDefault()
            ?? session.Content(id));
    }

    /// <summary>
    /// Stores the message of the current theme and asks the model about it. Words written as #class set the class of
    /// the theme; other #words become tags. Without an assistant the message is simply kept, as a note.
    /// </summary>
    public async Task SendAsync()
    {
        if (!CanSend || Current is not { } theme || Session is not { } session) return;
        var written = For(theme.Id);
        var text = Texts.Clean(written.Draft).Trim();
        var added = written.Files.Select(f => session.Import(f.Bytes.AsSpan(), f.Name)).ToList();
        var message = new Message
        {
            Id = Ids.New("m"), FromUser = true, Text = text, At = time.GetUtcNow(),
            Files = [.. added.Select(f => f.Id).Concat(written.Again).Distinct()],
        };
        List<ICommand> commands = [.. added.Select(f => new AddFile(f)), new AddMessage(theme.Id, message), .. Marks(theme, text)];
        if (!Do("Message", commands)) return;
        composing.Remove(theme.Id);
        Notify();
        if (assistant.Unavailable is { } reason) Report($"Kept as a note. {reason}");
        else await AskAsync(theme.Id);
    }

    private IEnumerable<ICommand> Marks(Theme theme, string text)
    {
        var tags = theme.Tags.ToList();
        string? chosen = null;
        foreach (Match match in Hashtag().Matches(text))
        {
            var word = match.Groups[1].Value;
            var found = Idea!.Classes.FirstOrDefault(c => string.Equals(c.Id, word, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Name.Replace(" ", ""), word.Replace("-", "").Replace("_", ""), StringComparison.OrdinalIgnoreCase));
            if (found is not null) chosen = found.Id;
            else if (!tags.Contains(word, StringComparer.OrdinalIgnoreCase)) tags.Add(word);
        }
        if (chosen is not null) yield return new SetThemeClass(theme.Id, chosen);
        if (tags.Count != theme.Tags.Length) yield return new SetThemeTags(theme.Id, [.. tags]);
    }

    /// <summary>Whether the last message of the current theme is still without an answer.</summary>
    public bool CanAskAgain => !Busy && assistant.Unavailable is null && Current?.Messages.LastOrDefault()?.FromUser == true;

    public Task AskAgainAsync() => CanAskAgain ? AskAsync(Current!.Id) : Task.CompletedTask;

    private async Task AskAsync(string themeId)
    {
        if (Session is not { } session) return;
        // The answer belongs to the document as it was asked, also if it changes meanwhile.
        var asked = session.Idea;
        Answer? answer = null;
        await Request(themeId, "Thinking", async (events, token) =>
        {
            var context = ContextBuilder.Build(asked, themeId, session.Content);
            answer = await assistant.AskAsync(asked, context, events, token);
        }, session);
        if (answer is null || !ReferenceEquals(session, Session)) return;
        if (Idea!.Theme(themeId) is null)
        {
            Report("The theme was removed while the assistant was answering.", error: true);
            return;
        }
        if (answer.Text.Length == 0 && answer.Proposals.Count == 0)
        {
            Report("The assistant gave an empty answer.", error: true);
            return;
        }
        var message = new Message
        {
            Id = Ids.New("m"), Text = answer.Text.Length > 0 ? answer.Text : "Here are some proposals.", At = time.GetUtcNow(),
            Context = asked.ContextOf(themeId), Model = assistant.Name, Tokens = answer.Tokens,
        };
        if (answer.Proposals.Count > 0) proposals[message.Id] = [.. answer.Proposals];
        Do("Answer", new AddMessage(themeId, message));
    }

    /// <summary>Asks for a summary of the current theme and stores it.</summary>
    public async Task SummarizeAsync()
    {
        if (Busy || assistant.Unavailable is not null || Current is not { Messages.IsEmpty: false } theme || Session is not { } session) return;
        string? summary = null;
        await Request(theme.Id, "Summarizing",
            async (events, token) => summary = await assistant.SummarizeAsync(session.Idea, theme.Id, events, token), session);
        if (summary is { Length: > 0 } && ReferenceEquals(session, Session) && Idea!.Theme(theme.Id) is not null)
            Do("Summary", new SetSummary(theme.Id, summary));
    }

    private async Task Request(string themeId, string activity, Func<Action<ReplyEvent>, CancellationToken, Task> request, IdeaSession session)
    {
        var cancellation = new CancellationTokenSource();
        asking = cancellation;
        (BusyTheme, Activity, Streamed) = (themeId, activity, "");
        (Message, MessageIsError) = (null, false);
        Notify();
        try
        {
            await request(arrived =>
            {
                if (!ReferenceEquals(asking, cancellation)) return;
                if (arrived is ReplyText words) (Activity, Streamed) = ("Writing", Streamed + words.Added);
                else if (arrived is ReplyToolRequest) Activity = "Preparing a proposal";
                // Not for every word.
                var now = Environment.TickCount64;
                if (now - lastProgress < 150) return;
                lastProgress = now;
                Progressed?.Invoke();
            }, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(session, Session)) Report("Stopped. The answer was not kept.");
        }
        // A provider can fail in many ways (network, quota, refusal); none of them may end the window.
        catch (Exception e)
        {
            if (ReferenceEquals(session, Session))
                Report($"The assistant could not answer. {Texts.Cut(e.Message.ReplaceLineEndings(" "), 300)}", error: true);
        }
        finally
        {
            if (ReferenceEquals(asking, cancellation))
            {
                asking = null;
                (BusyTheme, Activity, Streamed) = (null, "", "");
            }
            Notify();
        }
    }

    public void Stop() => asking?.Cancel();

    // ───── proposals and branches ─────

    public IReadOnlyList<Proposal> ProposalsOf(string messageId) => proposals.GetValueOrDefault(messageId) ?? [];

    private Theme? ThemeOf(string messageId) => Idea?.Themes.FirstOrDefault(t => t.Messages.Any(m => m.Id == messageId));

    /// <summary>Makes the proposed change, as one step that can be undone.</summary>
    public void Accept(string messageId, Proposal proposal)
    {
        if (ThemeOf(messageId) is not { } theme) return;
        var done = proposal.Kind switch
        {
            ProposalKind.Class => Do("Accept class", new SetThemeClass(theme.Id, proposal.Value)),
            ProposalKind.Tags => Do("Accept tags", new SetThemeTags(theme.Id, [.. theme.Tags, .. proposal.Value.Split(',')])),
            _ => AcceptTheme(theme, messageId, proposal),
        };
        if (done) Dismiss(messageId, proposal);
    }

    private bool AcceptTheme(Theme parent, string messageId, Proposal proposal)
    {
        var child = new Theme { Id = Ids.New("t"), Parent = parent.Id, Title = Texts.Line(proposal.Value), From = messageId };
        if (!Do("Accept sub-theme", new AddTheme(child), new SetCollapsed(parent.Id, false))) return false;
        // The way to start it is ready to be sent; the person stays where they are.
        For(child.Id).Draft = proposal.Why;
        Report($"Added '{child.Title}' under '{parent.Title}'.");
        return true;
    }

    public void Dismiss(string messageId, Proposal proposal)
    {
        if (proposals.TryGetValue(messageId, out var list) && list.Remove(proposal)) Notify();
    }

    /// <summary>Starts a sub-theme from a message, named after the selected words or the beginning of the message.</summary>
    public void Branch(string messageId, string? selected = null)
    {
        if (ThemeOf(messageId) is not { } theme || theme.Messages.FirstOrDefault(m => m.Id == messageId) is not { } message) return;
        var words = Texts.Clean(string.IsNullOrWhiteSpace(selected) ? message.Text : selected).Trim();
        var title = Texts.Line(Texts.Cut(words.Split('\n')[0], 60));
        var child = new Theme { Id = Ids.New("t"), Parent = theme.Id, Title = title.Length > 0 ? title : "New theme", From = messageId };
        if (!Do("Start sub-theme", new AddTheme(child), new SetCollapsed(theme.Id, false))) return;
        if (!string.IsNullOrWhiteSpace(selected)) For(child.Id).Draft = $"About \"{Texts.Cut(words, 500)}\": ";
        Select(child.Id);
    }

    [GeneratedRegex(@"(?<![\w#/])#(\p{L}[\p{L}\p{Nd}_-]*)")] private static partial Regex Hashtag();
}
