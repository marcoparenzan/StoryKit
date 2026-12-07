namespace StoryImages.UI;

/// <summary>
/// The state and the actions of one window of StoryImages, independent of the browser. Every change is saved at once;
/// no picture file is ever deleted.
/// </summary>
public sealed partial class ImagesController(ImageLibrary library, SetAssistant assistant, IImageMaker maker, DocumentLocks? locks = null,
    TimeProvider? time = null, string? font = null) : IDisposable, IDocumentOwner
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private string? taken;

    public ImageLibrary Library { get; private set; } = library;
    public SetSession? Session { get; private set; }
    public ImageSet? Set => Session?.Set;
    public string? Message { get; private set; }
    public bool MessageIsError { get; private set; }
    /// <summary>The stored set was changed by something else; nothing more is written until it is read again.</summary>
    public bool ChangedOnDisk { get; private set; }
    /// <summary>The set that could not be opened because another window holds it.</summary>
    public string? HeldElsewhere { get; private set; }

    public event Action? Changed;
    /// <summary>Something arrived while the model answers or a picture is made.</summary>
    public event Action? Progressed;

    private void Notify() => Changed?.Invoke();

    public void Report(string message, bool error = false)
    {
        (Message, MessageIsError) = (message, error);
        Notify();
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (SetChangedException e)
        {
            ChangedOnDisk = true;
            Report($"{e.Message} Read it again before changing it.", error: true);
        }
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Report(e.Message, error: true);
        }
        return false;
    }

    /// <summary>Makes a change of the open set and saves it.</summary>
    private bool Do(Action<SetSession> change)
    {
        if (Session is not { } session) return false;
        if (locks?.IsHeldByOther(this, session.Folder) == true)
        {
            Report("This set is now open in another window: nothing is written from here.", error: true);
            return false;
        }
        if (!Try(() => change(session))) return false;
        if (!MessageIsError) Message = null;
        MessageIsError = false;
        Notify();
        return true;
    }

    private bool Edit(Func<ImageSet, ImageSet> change) => Do(s => s.Save(change(s.Set)));

    // ───── sets ─────

    /// <summary>Chooses the folder that holds the sets.</summary>
    public void UseLibrary(string folder) => Try(() =>
    {
        if (!Path.IsPathFullyQualified(folder.Trim())) throw new ArgumentException("Write the full path of the folder.");
        Close();
        Library = new ImageLibrary(folder.Trim());
        Home = HomeOf(Library.Root);
        Notify();
    });

    public bool NewSet(string name, string kind = "")
    {
        name = Names.Line(name);
        if (name.Length == 0)
        {
            Report("The set needs a name.", error: true);
            return false;
        }
        return Try(() =>
        {
            var project = StoryProject.Open(Library.Root);
            Load(SetSession.Create(Library.NewFolder(name),
                new ImageSet { Name = name, Tags = Names.Tags([kind]), Width = project.Width, Height = project.Height }));
        });
    }

    public bool Open(string folder) => Try(() =>
    {
        var session = SetSession.Open(folder);
        if (locks?.TryHold(this, session.Folder) == false)
        {
            HeldElsewhere = session.Folder;
            (Message, MessageIsError) = (null, false);
            Notify();
            return;
        }
        Load(session);
    });

    public bool OpenHere() => HeldElsewhere is { } folder && Try(() =>
    {
        locks?.Take(this, folder);
        Load(SetSession.Open(folder));
    });

    public void LeaveElsewhere()
    {
        HeldElsewhere = null;
        Notify();
    }

    private void Load(SetSession session)
    {
        Forget();
        Session = session;
        locks?.TryHold(this, session.Folder);
        Report($"Opened {session.Set.Name}.");
    }

    private void Forget()
    {
        asking?.Cancel();
        making?.Cancel();
        (asking, making) = (null, null);
        (Draft, Streamed, ChangedOnDisk, HeldElsewhere, Waiting, Selected, About) = ("", "", false, null, null, null, null);
        pending.Clear();
    }

    public void Close()
    {
        Forget();
        Session = null;
        locks?.Release(this);
        (Message, MessageIsError) = (null, false);
        Notify();
    }

    public bool Reload() => Session is { } open && Try(() => Load(SetSession.Open(open.Folder)));

    void IDocumentOwner.DocumentTaken(string path)
    {
        taken = path;
        Notify();
    }

    /// <summary>Leaves the set if another window has taken it. Called by this window before it draws again.</summary>
    public void LeaveIfTaken()
    {
        if (Interlocked.Exchange(ref taken, null) is null || Session is not { } session
            || locks?.IsHeldByOther(this, session.Folder) != true) return;
        var name = session.Set.Name;
        Forget();
        Session = null;
        Report($"'{name}' was opened in another window: go on there.");
    }

    // ───── from a folder made earlier, and similar sets ─────

    /// <summary>Looks at a folder of pictures, without writing there; null with the reason in the message.</summary>
    public FoundSource? Look(string folder)
    {
        FoundSource? found = null;
        Try(() =>
        {
            if (!Path.IsPathFullyQualified(folder.Trim())) throw new ArgumentException("Write the full path of the folder.");
            found = SourceFolder.Read(folder.Trim());
            if (found.Characters.Count == 0) Report("No picture was found in that folder.", error: true);
            else (Message, MessageIsError) = (null, false);
        });
        Notify();
        return found;
    }

    /// <summary>Makes one set for each chosen character, copying its reference picture into it.</summary>
    /// <param name="chosen">The characters with the picture that shows who each one is.</param>
    public int CreateFrom(FoundSource source, IReadOnlyList<(FoundCharacter Character, string Reference)> chosen, string style, string rules)
    {
        // The earlier result is only read.
        var inside = Path.TrimEndingDirectorySeparator(source.Folder) + Path.DirectorySeparatorChar;
        if ((Library.Root + Path.DirectorySeparatorChar).StartsWith(inside, StringComparison.OrdinalIgnoreCase))
        {
            Report("The folder of the sets is inside the source folder: choose another one, so that the source is not touched.", error: true);
            return 0;
        }
        var made = 0;
        var problems = new List<string>();
        foreach (var (character, reference) in chosen)
        {
            var done = Try(() =>
            {
                if (!character.Pictures.Contains(reference)) throw new IOException("The picture is not one of the character.");
                var info = new FileInfo(reference);
                if (info.Length > SetSession.MaxFileBytes) throw new IOException($"'{info.Name}' is too large.");
                var bytes = File.ReadAllBytes(reference);
                if (Pixels.Size(bytes) is null) throw new IOException($"'{info.Name}' is not a picture that can be read.");
                var name = Title(character.Name);
                var session = SetSession.Create(Library.NewFolder(name), new ImageSet
                {
                    Name = name, Style = Names.Clean(style).Trim(), Rules = Names.Clean(rules).Trim(), Poses = [.. character.Poses],
                    Width = StoryProject.Open(Library.Root).Width, Height = StoryProject.Open(Library.Root).Height,
                });
                var file = session.Put("references", info.Name, bytes);
                session.Save(session.Set with { References = [new Reference(Names.NewId("r"), file, ReferenceRole.Identity)] });
            });
            if (done) made++;
            else problems.Add($"{character.Name}: {Message}");
        }
        Report(problems.Count == 0 ? $"Created {made} set(s) in {Library.Root}." : $"Created {made} set(s). {string.Join(" ", problems)}", problems.Count > 0);
        return made;

        static string Title(string folder) => string.Join(' ', folder.Split('-', '_', ' ').Where(w => w.Length > 0)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    /// <summary>
    /// A new set of the same kind: style, rules, size and poses are copied, and the pictures of this one are taken as
    /// references for the style only.
    /// </summary>
    public bool CreateSimilar(string name, string description)
    {
        if (Session is not { } source || Names.Line(name) is not { Length: > 0 } title) return false;
        return Try(() =>
        {
            var set = source.Set;
            var session = SetSession.Create(Library.NewFolder(title), new ImageSet
            {
                Name = title, Description = Names.Clean(description).Trim(), Style = set.Style, Rules = set.Rules,
                Width = set.Width, Height = set.Height, Poses = set.Poses, Tags = set.Tags, Parent = set.Parent,
            });
            var files = set.References.Where(r => r.Used && r.Role is ReferenceRole.Identity or ReferenceRole.Body or ReferenceRole.Style)
                .Select(r => r.File).Take(3);
            var references = new List<Reference>();
            foreach (var file in files)
                if (source.Content(file) is { } bytes)
                    references.Add(new Reference(Names.NewId("r"), session.Put("references", Path.GetFileName(file), bytes), ReferenceRole.Style));
            session.Save(session.Set with { References = [.. references] });
            Load(session);
            Report($"Created '{title}' with the style of '{set.Name}'. Describe it in the chat.");
        });
    }

    // ───── the description of the set ─────

    public bool SetProperties(string name, string description, string style, string rules, int width, int height) => Edit(set => set with
    {
        Name = Names.Line(name) is { Length: > 0 } title ? title : set.Name,
        Description = Names.Clean(description).Trim(), Style = Names.Clean(style).Trim(), Rules = Names.Clean(rules).Trim(),
        Width = Math.Clamp(width, Names.MinSide, Names.MaxSide), Height = Math.Clamp(height, Names.MinSide, Names.MaxSide),
    });

    /// <param name="text">Tags separated by commas.</param>
    public bool SetTags(string text) => Edit(set => set with { Tags = Names.Tags(text.Split(',')) });

    public bool SetSize(int width, int height) => Edit(set => set with
    {
        Width = Math.Clamp(width, Names.MinSide, Names.MaxSide), Height = Math.Clamp(height, Names.MinSide, Names.MaxSide),
    });

    public bool AddPose(string name)
    {
        var pose = Names.Slug(name);
        return pose.Length > 0 && Edit(set => set.Poses.Contains(pose) ? set : set with { Poses = set.Poses.Add(pose) });
    }

    /// <summary>The poses listed by another set of the library, which is only read.</summary>
    public IReadOnlyList<string> PosesOf(string folder)
    {
        IReadOnlyList<string> poses = [];
        Try(() => poses = SetSession.Open(folder).Set.Poses);
        return poses;
    }

    /// <summary>
    /// Copies poses from another set: their names, not their pictures. Those without a picture here are also asked for in
    /// the chat, with the words used there, so that they can be made one by one or all together.
    /// </summary>
    public bool CopyPoses(string folder, IReadOnlyCollection<string> poses) => Do(session =>
    {
        var source = SetSession.Open(folder).Set;
        var set = session.Set;
        var chosen = source.Poses.Where(poses.Contains).ToList();
        if (chosen.Count == 0) return;
        var requests = chosen.Where(p => set.Pictures.All(i => i.Pose != p))
            .Select(p => new PictureRequest(Names.NewId("q"), p,
                source.Chat.SelectMany(m => m.Requests).LastOrDefault(r => r.Pose == p)?.Description ?? "", set.Width, set.Height))
            .ToImmutableArray();
        var chat = requests.IsEmpty ? set.Chat : set.Chat.Add(new ChatMessage
        {
            Id = Names.NewId("m"), FromUser = true, Text = $"Poses copied from {source.Name}.", At = time.GetUtcNow(), Requests = requests,
        });
        session.Save(set with { Poses = [.. set.Poses.Union(chosen)], Chat = chat });
    });

    /// <summary>Takes a pose off the list; only one without any picture.</summary>
    public bool RemovePose(string pose) =>
        Set?.Pictures.Any(p => p.Pose == pose) == false && Edit(set => set with { Poses = set.Poses.Remove(pose) });

    public bool AddReference(string name, byte[] bytes, ReferenceRole role) => Do(session =>
    {
        if (bytes.Length > SetSession.MaxFileBytes || Pixels.Size(bytes) is null)
            throw new IOException($"'{name}' is not a picture that can be read, up to {SetSession.MaxFileBytes / 1024 / 1024} MB.");
        var file = session.Put("references", name, bytes);
        session.Save(session.Set with { References = session.Set.References.Add(new Reference(Names.NewId("r"), file, role)) });
    });

    /// <summary>Uses a picture of the set as a reference for the next ones.</summary>
    public bool UseAsReference(string file, ReferenceRole role) =>
        Session?.Content(file) is { } bytes && AddReference(Path.GetFileName(file), bytes, role);

    public bool ChangeReference(string id, Func<Reference, Reference> change) =>
        Edit(set => set with { References = [.. set.References.Select(r => r.Id == id ? change(r) : r)] });

    /// <summary>Takes a reference off the list; its file stays in the folder.</summary>
    public bool RemoveReference(string id) => Edit(set => set with { References = set.References.RemoveAll(r => r.Id == id) });

    // ───── looking at pictures ─────

    /// <summary>The pose shown large.</summary>
    public string? Selected { get; private set; }

    public void Select(string? pose)
    {
        Selected = pose;
        Notify();
    }

    /// <summary>The pose the chat is about; null when it is about the whole item.</summary>
    public string? About { get; private set; }

    public void Discuss(string? pose)
    {
        (About, Selected) = (pose, null);
        Notify();
    }

    public bool Approve(string picture) => Do(s => s.Approve(picture));
    public bool Reject(string picture) => Do(s => s.Reject(picture));
    public bool Restore(string picture) => Do(s => s.Restore(picture));

    private readonly Dictionary<string, (DateTime Written, PictureFacts? Facts)> seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What can be seen about a picture of the set without a model.</summary>
    public PictureFacts? Facts(string file)
    {
        if (Session is not { } session) return null;
        var path = session.PathOf(file);
        if (!File.Exists(path)) return null;
        var written = File.GetLastWriteTimeUtc(path);
        if (seen.TryGetValue(path, out var known) && known.Written == written) return known.Facts;
        var facts = session.Content(file) is { } bytes ? Pixels.Look(bytes) : null;
        seen[path] = (written, facts);
        return facts;
    }

    /// <summary>The things to look at in a picture, in words.</summary>
    public IReadOnlyList<string> Warnings(Picture picture)
    {
        if (Facts(picture.File) is not { } facts) return ["The file is missing or cannot be read."];
        var found = new List<string>();
        if (facts.Width != picture.Width || facts.Height != picture.Height) found.Add($"The file is {facts.Width} × {facts.Height}.");
        if (!facts.White) found.Add("The background is not white at the corners.");
        if (facts.TouchesEdges.Count > 0) found.Add($"The drawing reaches the {string.Join(", ", facts.TouchesEdges)} edge: something may be cut off.");
        return found;
    }

    /// <summary>Writes a sheet with the approved pictures into the set and returns its path inside it.</summary>
    public string? MakeIndexSheet()
    {
        string? file = null;
        Do(session =>
        {
            var pictures = session.Set.Poses.SelectMany(pose => session.Set.Pictures.Where(p => p.Pose == pose && p.State == PictureState.Approved))
                .Select(p => (p.Pose, Bytes: session.Content(p.File))).Where(p => p.Bytes is not null)
                .Select(p => (p.Pose, p.Bytes!)).Take(200).ToList();
            if (pictures.Count == 0) throw new IOException("There is no approved picture yet.");
            file = session.Put("index", "index.png", Pixels.IndexSheet(session.Set.Name, pictures, font));
            Message = $"Index sheet of {pictures.Count} picture(s): {session.PathOf(file)}";
        });
        return file;
    }

    public void Dispose()
    {
        asking?.Cancel();
        making?.Cancel();
        locks?.Release(this);
    }
}
