using System.Text.Json;
using StoryPoint.Format;

namespace StoryPoint.Application;

/// <summary>What is known about a recovery copy without opening it.</summary>
public sealed record RecoveryEntry(
    string Id, string Title, string? DocumentName, string? Location, PackageKind Kind, string? Fingerprint, DateTimeOffset Saved);

/// <summary>
/// Copies of unsaved documents, kept outside the documents themselves. Each copy in use is held open by a lock file,
/// so a copy whose lock is free was left behind by a session that ended without saving.
/// </summary>
public sealed class RecoveryStore(string folder)
{
    public string Folder { get; } = Path.GetFullPath(folder);

    private string PathOf(string id, string extension) => Path.Combine(Folder, id + extension);
    private static bool IsId(string id) => id.Length == 32 && id.All(char.IsAsciiHexDigitLower);

    public RecoverySlot Create() => TryHold(Guid.NewGuid().ToString("N")) ?? throw new IOException("A recovery copy could not be created.");

    /// <summary>Takes a copy for exclusive use; null when somebody else is using it.</summary>
    public RecoverySlot? TryHold(string id)
    {
        if (!IsId(id)) return null;
        Directory.CreateDirectory(Folder);
        try
        {
            var handle = new FileStream(PathOf(id, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return new RecoverySlot(this, id, handle);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Copies that no session is using, newest first.</summary>
    public IReadOnlyList<RecoveryEntry> Orphans()
    {
        if (!Directory.Exists(Folder)) return [];
        var found = new List<RecoveryEntry>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            using var slot = TryHold(id);
            if (slot is not null && slot.Entry() is { } entry) found.Add(entry);
        }
        return [.. found.OrderByDescending(e => e.Saved)];
    }

    /// <summary>One held copy. Disposing releases it and leaves its files in place.</summary>
    public sealed class RecoverySlot(RecoveryStore store, string id, FileStream handle) : IDisposable
    {
        private string Package => store.PathOf(id, PackageStore.ZipExtension);
        private string Info => store.PathOf(id, ".json");

        public string Id => id;

        public RecoveryEntry? Entry()
        {
            try
            {
                if (!File.Exists(Info) || !File.Exists(Package)) return null;
                return JsonSerializer.Deserialize<RecoveryEntry>(File.ReadAllText(Info)) is { } entry && entry.Id == id ? entry : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public void Write(SessionSnapshot snapshot, string? documentName, DateTimeOffset now)
        {
            PackageStore.Save(snapshot.Package, Package, PackageKind.Zip);
            var entry = new RecoveryEntry(id, snapshot.Package.Story.Metadata.Title, documentName, snapshot.Location, snapshot.Kind, snapshot.Fingerprint, now);
            var temporary = Info + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(entry));
            File.Move(temporary, Info, overwrite: true);
        }

        /// <summary>Rebuilds the unsaved document. It still belongs to the location it came from.</summary>
        public DocumentSession Load()
        {
            var entry = Entry() ?? throw new FileNotFoundException("The recovery copy is not complete.");
            return DocumentSession.Recover(PackageStore.Load(Package).Package, entry.Location, entry.Kind, entry.Fingerprint);
        }

        /// <summary>Deletes the copy.</summary>
        public void Clear()
        {
            File.Delete(Info);
            File.Delete(Package);
        }

        public void Dispose() => handle.Dispose();
    }
}

/// <summary>
/// Keeps the recovery copy of one editor up to date: written a short while after a change, removed once the document
/// is saved or deliberately abandoned, and left behind when the editor ends with unsaved changes.
/// </summary>
public sealed class RecoveryTracker : IDisposable
{
    private readonly Lock gate = new();
    private readonly RecoveryStore store;
    private readonly TimeSpan delay;
    private readonly TimeProvider time;
    private readonly ITimer timer;
    private DocumentSession? session;
    private Func<string?> name = () => null;
    private RecoveryStore.RecoverySlot? slot;
    private bool pending;
    private bool disposed;

    public RecoveryTracker(RecoveryStore store, TimeSpan? delay = null, TimeProvider? time = null)
    {
        this.store = store;
        this.delay = delay ?? TimeSpan.FromSeconds(2);
        this.time = time ?? TimeProvider.System;
        timer = this.time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Why the last copy could not be written; null when it was.</summary>
    public string? Error { get; private set; }

    public event Action? Failed;

    /// <summary>
    /// Follows another document. The copy of the previous one is removed: leaving a document is the user's decision.
    /// </summary>
    /// <param name="existing">The held copy the new document was recovered from.</param>
    public void Track(DocumentSession next, Func<string?> documentName, RecoveryStore.RecoverySlot? existing = null)
    {
        lock (gate)
        {
            if (session is not null) session.Changed -= Schedule;
            if (slot is not null) Try(() => { slot.Clear(); slot.Dispose(); });
            (session, name, slot, pending) = (next, documentName, existing, false);
            next.Changed += Schedule;
        }
    }

    private void Schedule()
    {
        // A saved document needs no copy any more, so that is handled at once.
        if (session is { IsDirty: false }) { Flush(); return; }
        lock (gate)
        {
            if (pending || disposed) return;
            pending = true;
            timer.Change(delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Flush()
    {
        var failed = false;
        lock (gate)
        {
            if (disposed || session is null) return;
            pending = false;
            failed = !Try(() =>
            {
                if (!session.IsDirty) slot?.Clear();
                else (slot ??= store.Create()).Write(session.Snapshot(), name(), time.GetUtcNow());
            });
        }
        if (failed) Failed?.Invoke();
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            Error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DocumentFormatException)
        {
            Error = e.Message;
            return false;
        }
    }

    public void Dispose()
    {
        Flush();
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (session is not null) session.Changed -= Schedule;
            slot?.Dispose();
            timer.Dispose();
        }
    }
}
