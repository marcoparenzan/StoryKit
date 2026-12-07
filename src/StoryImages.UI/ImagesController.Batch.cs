namespace StoryImages.UI;

/// <summary>One picture that can be made together with others.</summary>
/// <param name="Id">The item it belongs to.</param>
/// <param name="Exists">The pose has a picture already.</param>
/// <param name="IsNew">The request is not in the chat of the item yet.</param>
public sealed record BatchEntry(string Id, string Item, string Pose, bool Exists, PictureRequest Request, bool IsNew);

/// <summary>Making what is missing in many items at once.</summary>
public sealed partial class ImagesController
{
    /// <summary>The pose given to an item that has none.</summary>
    public const string BasePose = "base";

    /// <summary>The item whose window of missing pictures is open; empty for the whole project.</summary>
    public string? Batching { get; private set; }

    public void OpenBatch(string root)
    {
        Batching = root;
        Notify();
    }

    public void CloseBatch()
    {
        Batching = null;
        Notify();
    }

    /// <summary>
    /// The pictures of the items that hold no other item, from one item down or in the whole project: those missing,
    /// or all of them. An item without poses gets one.
    /// </summary>
    public IReadOnlyList<BatchEntry> Missing(string root = "", bool redo = false)
    {
        var entries = new List<BatchEntry>();
        if (Project is not { } project) return entries;
        var tree = Library.Tree();
        var under = tree.AsEnumerable();
        if (root.Length > 0)
        {
            var from = tree.Index().FirstOrDefault(e => e.Item.Entry.Id == root);
            if (from.Item.Entry is null) return entries;
            under = tree.Skip(from.Index + 1).TakeWhile(e => e.Depth > from.Item.Depth).Prepend(from.Item);
        }
        foreach (var (entry, _) in under)
        {
            if (project.Items.Any(i => i.Set.Parent == entry.Id)) continue;
            var set = project.Items.First(i => i.Id == entry.Id).Set;
            foreach (var pose in set.Poses.IsEmpty && set.Pictures.IsEmpty ? [BasePose] : set.Poses.ToArray())
            {
                var exists = set.Pictures.Any(p => p.Pose == pose);
                if (exists && !redo) continue;
                var asked = set.Chat.SelectMany(m => m.Requests).LastOrDefault(r => r.Pose == pose);
                var request = asked ?? new PictureRequest(Names.NewId("q"), pose, pose == BasePose ? BaseDescription(set.Tags) : "", set.Width, set.Height);
                entries.Add(new BatchEntry(entry.Id, set.Name, pose, exists, request, asked is null));
            }
        }
        return entries;
    }

    // A description of an item may list several views or states; the base picture is only the first of them.
    private static string BaseDescription(ImmutableArray<string> tags) => KindOf(tags) == StoryScenes.Kind ? "" : KindOf(tags) switch
    {
        "personaggio" => "Standing, whole figure, seen from the front, relaxed and cheerful.",
        "sfondo" => "The whole setting in one wide view, as its main backdrop, with no people in it.",
        _ => "The subject alone, whole, in a three-quarter view.",
    } + " One single picture: no panels, no strip, no sheet of variants. Where several views or states are described above, draw only the first.";

    /// <summary>Makes the pictures chosen, one after the other, each in its item.</summary>
    public async Task MakeBatchAsync(IReadOnlyCollection<BatchEntry> chosen)
    {
        Batching = null;
        if (Making || chosen.Count == 0) return;
        if (maker.Unavailable is { } reason)
        {
            Report(reason, error: true);
            return;
        }
        var jobs = new List<Job>();
        if (!Try(() =>
        {
            foreach (var entry in chosen)
            {
                var session = SetSession.Open(Library.FolderOf(entry.Id));
                jobs.Add(new Job(session.Folder, $"{entry.Item} · {entry.Pose}", Prepare(session, entry.Request), entry.IsNew));
            }
        })) return;
        await RunAsync(jobs, together: true);
    }
}
