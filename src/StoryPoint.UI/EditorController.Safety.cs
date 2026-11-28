using StoryPoint.Application;

namespace StoryPoint.UI;

/// <summary>One writer per document, and copies of unsaved work.</summary>
public sealed partial class EditorController : IDisposable
{
    private RecoveryTracker? recovery;

    /// <summary>The document is open in another window, which is the one that may save it.</summary>
    public bool OpenElsewhere { get; private set; }
    /// <summary>The last save was refused because the stored document had changed.</summary>
    public bool ChangedOnDisk { get; private set; }

    private void StartRecovery()
    {
        if (store is null) return;
        recovery = new RecoveryTracker(store);
        recovery.Failed += () => Report($"The recovery copy could not be written: {recovery.Error}", error: true);
        recovery.Track(Session, () => DocumentName);
    }

    /// <summary>Unsaved work left behind by windows that ended.</summary>
    public IReadOnlyList<RecoveryEntry> Recoverable() => store?.Orphans() ?? [];

    /// <summary>Writes the recovery copy now instead of after the usual delay.</summary>
    public void SaveRecoveryNow() => recovery?.Flush();

    /// <summary>Replaces the current document with a recovered one.</summary>
    public bool Restore(string id) => Try(() =>
    {
        var slot = store?.TryHold(id) ?? throw new IOException("This copy is in use in another window.");
        DocumentSession session;
        string? name;
        try
        {
            name = slot.Entry()?.DocumentName;
            session = slot.Load();
        }
        catch
        {
            slot.Dispose();
            throw;
        }
        Load(session, name, slot);
        Report(OpenElsewhere
            ? "Recovered. The original is open in another window: save under another name."
            : "Recovered unsaved work. Save it to keep it.");
    });

    public void DeleteRecovery(string id) => Try(() =>
    {
        using var slot = store?.TryHold(id);
        slot?.Clear();
        Notify();
    });

    /// <summary>Ends the editor. Unsaved changes stay available as a recovery copy.</summary>
    public void Dispose()
    {
        asking?.Cancel();
        scriptRunning?.Cancel();
        drawing?.Cancel();
        AbandonListening();
        recovery?.Dispose();
        locks?.Release(this);
    }
}
