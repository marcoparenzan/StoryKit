using System.Text.RegularExpressions;

namespace StoryWords.UI;

/// <summary>A file chosen for the next message, not yet part of the document.</summary>
public sealed record PendingFile(string Name, ImmutableArray<byte> Bytes);

/// <summary>
/// The state and the actions of one window of StoryWords, independent of the browser. Every change goes through a
/// command and is saved at once: there is nothing to save by hand.
/// </summary>
public sealed partial class IdeaController(IdeaFolder folder, IdeaAssistant assistant, DocumentLocks? locks = null, TimeProvider? time = null)
    : IDisposable, IDocumentOwner
{
    /// <summary>What is being written for a theme and not yet sent.</summary>
    private sealed class Composing
    {
        public string Draft = "";
        public List<PendingFile> Files { get; } = [];
        public HashSet<string> Again { get; } = new(StringComparer.Ordinal);
    }

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Dictionary<string, Composing> composing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Proposal>> proposals = new(StringComparer.Ordinal);
    private CancellationTokenSource? asking;
    private long lastProgress;

    public IdeaFolder Folder => folder;
    public IdeaSession? Session { get; private set; }
    public Idea? Idea => Session?.Idea;
    /// <summary>The theme being developed.</summary>
    public Theme? Current { get => Idea?.Theme(currentId) ?? Idea?.Themes.FirstOrDefault(t => t.Parent is null); }
    private string? currentId;

    public string? Message { get; private set; }
    public bool MessageIsError { get; private set; }
    /// <summary>The stored document was changed by something else; nothing is written until the person decides.</summary>
    public bool ChangedOnDisk { get; private set; }

    public string? AssistantUnavailable => assistant.Unavailable;
    public string AssistantName => assistant.Name;

    public bool Busy => asking is not null;
    /// <summary>The theme the model is answering about.</summary>
    public string? BusyTheme { get; private set; }
    public string Activity { get; private set; } = "";
    /// <summary>The words of the answer as they arrive.</summary>
    public string Streamed { get; private set; } = "";

    public event Action? Changed;
    /// <summary>More words arrived; only the conversation needs to be drawn again.</summary>
    public event Action? Progressed;

    private void Notify() => Changed?.Invoke();

    public void Report(string message, bool error = false)
    {
        (Message, MessageIsError) = (message, error);
        Notify();
    }

    // ───── documents ─────

    /// <summary>Starts a new idea in the folder of the ideas, named after it.</summary>
    public bool New(string title)
    {
        title = Texts.Line(title);
        if (title.Length == 0) title = "New idea";
        var name = new string([.. title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ')]);
        name = Spaces().Replace(name, " ").Trim();
        if (name.Length > 60) name = name[..60].Trim();
        if (name.Length == 0 || !PackagePath.IsSafe(name)) name = "New idea";
        return Try(() =>
        {
            var path = folder.PathOf(name, PackageKind.Folder);
            for (var n = 2; Path.Exists(path); n++) path = folder.PathOf($"{name} {n}", PackageKind.Folder);
            Load(IdeaSession.Create(path, StoryWords.Idea.New(title)));
            Report($"Created {path}");
        });
    }

    /// <summary>The idea that could not be opened because another window holds it; null when there is none.</summary>
    public string? HeldElsewhere { get; private set; }
    private string? taken;

    /// <summary>Opens an idea, unless another window holds it: then <see cref="HeldElsewhere"/> says so.</summary>
    public bool Open(string name, PackageKind kind) => Try(() => OpenPath(folder.PathOf(name, kind), takeOver: false));

    /// <summary>Opens the idea held by another window, which goes back to its list.</summary>
    public bool OpenHere() => HeldElsewhere is { } path && Try(() => OpenPath(path, takeOver: true));

    public void LeaveElsewhere()
    {
        HeldElsewhere = null;
        Notify();
    }

    private void OpenPath(string path, bool takeOver)
    {
        // Read first: a document that cannot be read changes nothing.
        var session = IdeaSession.Open(path);
        if (takeOver)
        {
            locks?.Take(this, session.Location);
            // Read again now that nobody else writes it.
            session = IdeaSession.Open(path);
        }
        else if (locks?.TryHold(this, session.Location) == false)
        {
            HeldElsewhere = session.Location;
            (Message, MessageIsError) = (null, false);
            Notify();
            return;
        }
        Load(session);
        Report(session.Warnings.Count == 0 ? $"Opened {session.Name}." : string.Join(" ", session.Warnings), session.Warnings.Count > 0);
    }

    private void Load(IdeaSession session)
    {
        Forget();
        Session = session;
        locks?.TryHold(this, session.Location);
        currentId = session.Idea.Themes.FirstOrDefault(t => t.Parent is null)?.Id;
    }

    void IDocumentOwner.DocumentTaken(string path)
    {
        // From the other window's thread: only noted here, and acted on by this window.
        taken = path;
        Notify();
    }

    /// <summary>Leaves the idea if another window has taken it. Called by this window before it draws again.</summary>
    public void LeaveIfTaken()
    {
        if (Interlocked.Exchange(ref taken, null) is null || Session is not { } session
            || locks?.IsHeldByOther(this, session.Location) != true) return;
        var name = session.Name;
        Forget();
        Session = null;
        Report($"'{name}' was opened in another window: go on there. Everything written here is saved.");
    }

    /// <summary>Drops what belonged to the open document.</summary>
    private void Forget()
    {
        asking?.Cancel();
        asking = null;
        composing.Clear();
        proposals.Clear();
        (ChangedOnDisk, Streamed, BusyTheme, currentId, HeldElsewhere) = (false, "", null, null, null);
        (Search, ClassFilter) = ("", null);
    }

    public void Close()
    {
        Forget();
        Session = null;
        locks?.Release(this);
        (Message, MessageIsError) = (null, false);
        Notify();
    }

    /// <summary>Reads the document again, giving up what was changed here since it was changed outside.</summary>
    public bool Reload() => Session is { } open && Try(() =>
    {
        var current = currentId;
        Load(IdeaSession.Open(open.Location));
        if (Idea!.Theme(current) is not null) currentId = current;
        Report("Read again from disk.");
    });

    /// <summary>Writes over what was changed outside.</summary>
    public void Overwrite()
    {
        ChangedOnDisk = false;
        if (Save(overwrite: true)) Report("Saved over the changes made outside.");
    }

    private bool Save(bool overwrite = false)
    {
        if (Session is null || (ChangedOnDisk && !overwrite)) return false;
        if (locks?.IsHeldByOther(this, Session.Location) == true)
        {
            Report("This idea is now open in another window: nothing is written from here.", error: true);
            return false;
        }
        try
        {
            Session.Save(overwrite);
            return true;
        }
        catch (DocumentChangedException e)
        {
            ChangedOnDisk = true;
            Report($"{e.Message} Nothing is saved until you choose: read it again, or write over it.", error: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DocumentFormatException)
        {
            Report($"Not saved: {e.Message}", error: true);
        }
        return false;
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Report(e.Message, error: true);
            return false;
        }
    }

    // ───── changes ─────

    private bool Do(string label, params IEnumerable<ICommand> commands)
    {
        if (Session is null) return false;
        if (Session.Execute(label, commands) is { } refused)
        {
            Report(refused, error: true);
            return false;
        }
        (Message, MessageIsError) = ChangedOnDisk ? (Message, MessageIsError) : (null, false);
        Save();
        Notify();
        return true;
    }

    public void Undo()
    {
        if (Session?.Undo() != true) return;
        Save();
        Notify();
    }

    public void Redo()
    {
        if (Session?.Redo() != true) return;
        Save();
        Notify();
    }

    public void SetTitle(string title) => Do("Title", new SetIdeaTitle(title.Trim().Length == 0 ? "Untitled" : title));

    public bool SetClasses(IEnumerable<ThemeClass> classes) => Do("Classes", new SetClasses([.. classes]));

    // ───── the tree ─────

    public void Select(string id)
    {
        if (Idea?.Theme(id) is null) return;
        currentId = id;
        // A chosen theme is shown in the tree.
        var closed = Idea.PathTo(id).SkipLast(1).Where(t => t.Collapsed).Select(t => (ICommand)new SetCollapsed(t.Id, false)).ToList();
        if (closed.Count > 0) Do("Show", closed);
        else Notify();
    }

    /// <summary>Adds a theme under another one (or at the top) and chooses it; returns its id.</summary>
    public string? AddTheme(string? parent, string title = "New theme", string? after = null)
    {
        var theme = new Theme { Id = Ids.New("t"), Parent = parent, Title = Texts.Line(title) };
        List<ICommand> commands = [new AddTheme(theme, after)];
        if (Idea?.Theme(parent)?.Collapsed == true) commands.Add(new SetCollapsed(parent!, false));
        if (!Do("Add theme", commands)) return null;
        Select(theme.Id);
        return theme.Id;
    }

    public string? AddSibling(string id) => Idea?.Theme(id) is { } theme ? AddTheme(theme.Parent, after: id) : null;

    public void Rename(string id, string title)
    {
        if (Texts.Line(title) is { Length: > 0 } name) Do("Rename", new RenameTheme(id, name));
    }

    public void Delete(string id)
    {
        if (Idea?.Theme(id) is not { } theme) return;
        var gone = Idea.Branch(id).Select(t => t.Id).ToHashSet();
        if (BusyTheme is not null && gone.Contains(BusyTheme)) Stop();
        var current = Current?.Id;
        if (!Do("Delete theme", new DeleteTheme(id))) return;
        if (current is not null && gone.Contains(current)) currentId = theme.Parent;
        Report(gone.Count == 1 ? "Theme deleted. Undo brings it back." : $"{gone.Count} themes deleted. Undo brings them back.");
    }

    public void ToggleCollapsed(string id)
    {
        if (Idea?.Theme(id) is { } theme) Do(theme.Collapsed ? "Expand" : "Collapse", new SetCollapsed(id, !theme.Collapsed));
    }

    private (Theme Theme, List<Theme> Siblings, int Index)? PlaceOf(string id)
    {
        if (Idea?.Theme(id) is not { } theme) return null;
        var siblings = Idea.Children(theme.Parent).ToList();
        return (theme, siblings, siblings.IndexOf(theme));
    }

    public bool CanMoveUp(string id) => PlaceOf(id) is { Index: > 0 };
    public bool CanMoveDown(string id) => PlaceOf(id) is { } at && at.Index < at.Siblings.Count - 1;
    public bool CanIndent(string id) => PlaceOf(id) is { Index: > 0 };
    public bool CanOutdent(string id) => PlaceOf(id) is { Theme.Parent: not null };

    public void MoveUp(string id)
    {
        if (PlaceOf(id) is { Index: > 0 } at) Do("Move up", new MoveTheme(id, at.Theme.Parent, at.Index - 1));
    }

    public void MoveDown(string id)
    {
        if (PlaceOf(id) is { } at && at.Index < at.Siblings.Count - 1) Do("Move down", new MoveTheme(id, at.Theme.Parent, at.Index + 1));
    }

    /// <summary>Puts a theme under the sibling before it.</summary>
    public void Indent(string id)
    {
        if (PlaceOf(id) is { Index: > 0 } at) MoveUnder(id, at.Siblings[at.Index - 1].Id);
    }

    /// <summary>Puts a theme beside its parent, just after it.</summary>
    public void Outdent(string id)
    {
        if (PlaceOf(id) is not { Theme.Parent: { } parent } || PlaceOf(parent) is not { } above) return;
        Do("Move out", new MoveTheme(id, above.Theme.Parent, above.Index + 1));
    }

    /// <summary>Puts a theme under another one, or at the top, as the last of its new siblings.</summary>
    public void MoveUnder(string id, string? parent)
    {
        if (Idea?.Theme(id) is not { } theme || theme.Parent == parent || id == parent) return;
        List<ICommand> commands = [new MoveTheme(id, parent, int.MaxValue)];
        if (Idea.Theme(parent)?.Collapsed == true) commands.Add(new SetCollapsed(parent!, false));
        Do("Move theme", commands);
    }

    // ───── one theme ─────

    public void SetClass(string id, string? classId) => Do("Class", new SetThemeClass(id, string.IsNullOrEmpty(classId) ? null : classId));

    public void SetTags(string id, string tags) =>
        Do("Tags", new SetThemeTags(id, [.. tags.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries)]));

    public void SetSummary(string id, string summary) => Do("Summary", new SetSummary(id, summary));

    public void Link(string id, string target, bool full = false) => Do("Link", new SetLink(id, target, full));

    public void Unlink(string id, string target) => Do("Remove link", new RemoveLink(id, target));

    // ───── the tree filter ─────

    public string Search { get; private set; } = "";
    public string? ClassFilter { get; private set; }
    public bool Filtering => Search.Length > 0 || ClassFilter is not null;

    public void Filter(string search, string? classId)
    {
        (Search, ClassFilter) = (search.Trim(), string.IsNullOrEmpty(classId) ? null : classId);
        Notify();
    }

    /// <summary>Whether a theme itself answers the search and the chosen class.</summary>
    public bool Matches(Theme theme) =>
        (ClassFilter is null || theme.Class == ClassFilter)
        && (Search.Length == 0
            || theme.Tags.Any(t => Contains(t)) || Contains(theme.Title) || Contains(theme.Summary) || theme.Messages.Any(m => Contains(m.Text)));

    private bool Contains(string text) => text.Contains(Search.TrimStart('#'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the tree shows a theme: it matches, or something below it does.</summary>
    public bool IsListed(Theme theme) => !Filtering || Idea!.Branch(theme.Id).Any(Matches);

    // ───── the end ─────

    public void Dispose()
    {
        asking?.Cancel();
        locks?.Release(this);
    }

    [GeneratedRegex(@" +")] private static partial Regex Spaces();
}
