namespace StoryWords.UI;

public sealed record PendingFile(string Name, byte[] Bytes);

/// <summary>What one chat of the window holds: the messages shown and what is being written.</summary>
public sealed class Conversation
{
    internal readonly List<PendingFile> Files = [];

    public ImmutableArray<Message> Chat { get; internal set; } = [];
    public string Draft { get; set; } = "";
    public IReadOnlyList<PendingFile> Pending => Files;

    internal void Forget()
    {
        Draft = "";
        Files.Clear();
    }
}

/// <summary>
/// The state and the actions of one window of StoryWords, independent of the browser. Every change is saved at once;
/// changes of the tree can be undone while the window is open.
/// </summary>
public sealed partial class WordsController(string home, WordsAssistant assistant, DocumentLocks? locks = null, TimeProvider? time = null)
    : IDisposable, IDocumentOwner
{
    public const int MaxPendingFiles = 6;
    private const int MaxUndo = 100;

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly List<WordsProject> earlier = [];
    private CancellationTokenSource? asking;
    private string? taken;

    /// <summary>The folder that holds the projects.</summary>
    public string Home { get; } = Path.GetFullPath(home);
    public WordsSession? Session { get; private set; }
    public WordsProject? Project => Session?.Project;
    /// <summary>The object shown and talked about.</summary>
    public string? Current { get; private set; }
    public Node? CurrentNode => Project?.Find(Current);
    /// <summary>The chat about the open object.</summary>
    public Conversation ObjectTalk { get; } = new();
    /// <summary>The assistant at the side, about the whole project.</summary>
    public Conversation ProjectTalk { get; } = new();

    // The chat about the open object.
    public ImmutableArray<Message> Chat => ObjectTalk.Chat;
    public string Draft { get => ObjectTalk.Draft; set => ObjectTalk.Draft = value; }
    public IReadOnlyList<PendingFile> Pending => ObjectTalk.Pending;

    public bool Asking => asking is not null;
    /// <summary>The chat that is being answered.</summary>
    public Conversation? Answering { get; private set; }
    public string Streamed { get; private set; } = "";
    public string? AssistantUnavailable => assistant.Unavailable;
    public string AssistantName => assistant.Name;
    public bool CanSend => CanSendIn(ObjectTalk);
    public bool CanSendIn(Conversation talk) => (talk == ProjectTalk ? Project is not null : CurrentNode is not null) && !Asking
        && (talk.Draft.Trim().Length > 0 || talk.Files.Count > 0);
    public bool CanUndo => earlier.Count > 0;

    public string? Message { get; private set; }
    public bool MessageIsError { get; private set; }

    public event Action? Changed;
    /// <summary>More of the answer arrived.</summary>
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
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or FormatException)
        {
            Report(e.Message, error: true);
            return false;
        }
    }

    // ───── projects ─────

    public IReadOnlyList<string> Projects() => !Directory.Exists(Home) ? [] :
        [.. Directory.EnumerateDirectories(Home).Where(WordsSession.Exists).Order(StringComparer.OrdinalIgnoreCase)];

    public bool NewProject(string name)
    {
        name = WordsProject.Line(name);
        if (name.Length == 0 || !PackagePath.IsSafe(name) || name.Contains('/'))
        {
            Report("Give the project a name that can also name a folder.", error: true);
            return false;
        }
        return Try(() => Load(WordsSession.Create(Path.Combine(Home, name), WordsProject.Start(name))));
    }

    public bool Open(string folder) => Try(() =>
    {
        var session = WordsSession.Open(folder);
        // The window that opens a project takes it from any other.
        if (locks?.TryHold(this, session.Folder) == false) locks.Take(this, session.Folder);
        Load(session);
    });

    private void Load(WordsSession session)
    {
        Close();
        Session = session;
        locks?.TryHold(this, session.Folder);
        Try(() => ProjectTalk.Chat = session.Chat(WordsSession.ProjectChat));
        Select(session.Project.Nodes.FirstOrDefault()?.Id);
    }

    public void Close()
    {
        asking?.Cancel();
        asking = null;
        Session = null;
        locks?.Release(this);
        (Current, Streamed, Answering, Message, MessageIsError) = (null, "", null, null, false);
        (ObjectTalk.Chat, ProjectTalk.Chat) = ([], []);
        ObjectTalk.Forget();
        ProjectTalk.Forget();
        earlier.Clear();
        Notify();
    }

    void IDocumentOwner.DocumentTaken(string path)
    {
        taken = path;
        Notify();
    }

    /// <summary>Leaves the project if another window has taken it.</summary>
    public void LeaveIfTaken()
    {
        if (Interlocked.Exchange(ref taken, null) is null || Session is not { } session
            || locks?.IsHeldByOther(this, session.Folder) != true) return;
        var name = session.Project.Name;
        Close();
        Report($"'{name}' was opened in another window: go on there.");
    }

    // ───── the tree ─────

    public void Select(string? id)
    {
        if (id != Current) ObjectTalk.Forget();
        Current = Project?.Find(id)?.Id;
        ObjectTalk.Chat = [];
        if (Current is { } node) Try(() => ObjectTalk.Chat = Session!.Chat(node));
        Notify();
    }

    private bool Edit(Func<WordsProject, WordsProject> change)
    {
        if (Session is not { } session) return false;
        var before = session.Project;
        var next = change(before);
        if (next.Nodes.SequenceEqual(before.Nodes) && next.Name == before.Name) return false;
        if (!Try(() => session.Save(next))) return false;
        earlier.Add(before);
        if (earlier.Count > MaxUndo) earlier.RemoveAt(0);
        if (Current is not null && next.Find(Current) is null) Select(null);
        (Message, MessageIsError) = (null, false);
        Notify();
        return true;
    }

    public void Undo()
    {
        if (Session is not { } session || earlier.Count == 0) return;
        if (!Try(() => session.Save(earlier[^1]))) return;
        earlier.RemoveAt(earlier.Count - 1);
        Select(session.Project.Find(Current)?.Id ?? session.Project.Nodes.FirstOrDefault()?.Id);
    }

    public void AddNode(string? parent, NodeKind kind, string title)
    {
        var node = new Node(WordsProject.NewId(), parent, kind, WordsProject.Line(title) is { Length: > 0 } t ? t : "New");
        if (Edit(p => p.Add(node))) Select(node.Id);
    }

    public bool SetTitle(string id, string title) =>
        WordsProject.Line(title) is { Length: > 0 } t && Edit(p => p.Change(id, n => n with { Title = t }));

    public bool SetText(string id, string text) => Edit(p => p.Change(id, n => n with { Text = WordsProject.Clean(text).Trim() }));
    public bool SetKind(string id, NodeKind kind) => Edit(p => p.Change(id, n => n with { Kind = kind }));
    public bool Move(string id, string? parent) => Edit(p => p.Move(id, parent));
    public bool Shift(string id, int by) => Edit(p => p.Shift(id, by));
    public bool Remove(string id) => Edit(p => p.Remove(id));

    // ───── the chat ─────

    public void Attach(string name, byte[] bytes, Conversation? talk = null)
    {
        talk ??= ObjectTalk;
        if (bytes.Length > Attachments.MaxBytes) Report($"'{name}' is too large.", error: true);
        else if (talk.Files.Count >= MaxPendingFiles) Report($"At most {MaxPendingFiles} files with one message.", error: true);
        else
        {
            talk.Files.Add(new PendingFile(WordsProject.Line(Path.GetFileName(name)), bytes));
            Notify();
        }
    }

    public void RemovePending(PendingFile file, Conversation? talk = null)
    {
        if ((talk ?? ObjectTalk).Files.Remove(file)) Notify();
    }

    /// <summary>
    /// Sends the message written in a chat: that about the open object, or the assistant at the side. Without a model
    /// it is kept as a note.
    /// </summary>
    public async Task SendAsync(Conversation? talk = null)
    {
        talk ??= ObjectTalk;
        var whole = talk == ProjectTalk;
        if (!CanSendIn(talk) || Session is not { } session) return;
        var node = whole ? WordsSession.ProjectChat : Current!;
        // The chat of the object may be showing another one by the time the answer arrives.
        void Show()
        {
            if (whole || Current == node) talk.Chat = session.Chat(node);
        }
        var sent = Try(() =>
        {
            var files = talk.Files.Select(f => session.Put(f.Name, f.Bytes)).ToImmutableArray();
            session.Add(node, new Message(WordsProject.NewId(), true, time.GetUtcNow(), WordsProject.Clean(talk.Draft).Trim()) { Files = files });
            Show();
        });
        if (!sent) return;
        talk.Forget();
        if (assistant.Unavailable is { } reason)
        {
            Report($"Kept as a note. {reason}");
            return;
        }
        var cancellation = new CancellationTokenSource();
        (asking, Answering, Streamed) = (cancellation, talk, "");
        Notify();
        try
        {
            var answer = await assistant.AskAsync(session.Project, (whole ? Current : node) ?? "", session.Chat(node), session.Content,
                session.Chat, arrived =>
                {
                    if (!ReferenceEquals(asking, cancellation) || arrived is not ReplyText words) return;
                    Streamed += words.Added;
                    Progressed?.Invoke();
                }, cancellation.Token, whole);
            if (!ReferenceEquals(session, Session)) return;
            if (answer.Steps.Count > 0)
            {
                session.Remember(time.GetUtcNow());
                Edit(p => answer.Steps.Aggregate(p, (project, step) => step.Apply(project)));
            }
            if (answer.Open is { } shown && session.Project.Find(shown) is not null) Select(shown);
            var said = answer.Text.Length > 0 ? answer.Text : answer.Steps.Count > 0 || answer.Open is not null ? "Done." : "";
            if (said.Length == 0)
            {
                Report("The assistant gave an empty answer.", error: true);
                return;
            }
            session.Add(node, new Message(WordsProject.NewId(), false, time.GetUtcNow(), said)
            {
                Changes = [.. answer.Steps.Select(s => s.Said)],
            });
            Show();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(session, Session)) Report("Stopped. Nothing was changed.");
        }
        // A provider can fail in many ways; none of them may end the window.
        catch (Exception e)
        {
            if (ReferenceEquals(session, Session)) Report($"The assistant could not answer. {Short(e)}", error: true);
        }
        finally
        {
            if (ReferenceEquals(asking, cancellation)) (asking, Answering, Streamed) = (null, null, "");
            Notify();
        }
    }

    public void Stop() => asking?.Cancel();

    public void Dispose()
    {
        asking?.Cancel();
        locks?.Release(this);
    }
}
