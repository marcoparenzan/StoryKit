namespace StoryImages.UI;

/// <summary>The tree of the items: adding, naming, moving and removing them.</summary>
public sealed partial class ImagesController
{
    public static readonly IReadOnlyList<string> Kinds = ["personaggio", "sfondo", "oggetto", StoryScenes.Kind, "altro"];

    /// <summary>The kind of an item: the first of its tags that is one; "altro" when none is.</summary>
    public static string KindOf(IEnumerable<string> tags) => tags.FirstOrDefault(Kinds.Contains) ?? "altro";

    /// <summary>A new item inside another, empty for the top; of the kind of those already there. It is opened.</summary>
    public bool NewItem(string name, string parent)
    {
        if (Project is not { } project) return false;
        var near = project.Items.LastOrDefault(i => i.Set.Parent == parent) ?? project.Items.FirstOrDefault(i => i.Id == parent);
        return NewSet(name, near is null ? Kinds[0] : KindOf(near.Set.Tags)) && (parent.Length == 0 || SetParent(parent));
    }

    public bool SetName(string name) => Names.Line(name) is { Length: > 0 } title && Edit(set => set with { Name = title });
    public bool SetDescription(string text) => Edit(set => set with { Description = Names.Clean(text).Trim() });
    public bool SetRules(string text) => Edit(set => set with { Rules = Names.Clean(text).Trim() });

    public bool SetKind(string kind) => Edit(set => set with
    {
        Tags = Names.Tags([kind, .. set.Tags.Where(t => !Kinds.Contains(t))]),
    });

    /// <summary>Puts an item, with what it holds, inside another; empty for the top.</summary>
    public bool Move(string id, string parent)
    {
        if (Project is not { } project || id == parent || (parent.Length > 0 && Holds(id, parent))) return false;
        if (project.Items.FirstOrDefault(i => i.Id == id) is not { } item || item.Set.Parent == parent) return false;
        if (Session?.Slug == id) return SetParent(parent);
        return Try(() =>
        {
            var session = SetSession.Open(Library.FolderOf(id));
            session.Save(session.Set with { Parent = parent });
            Notify();
        });
    }

    /// <summary>Moves an item earlier or later among those held by the same one.</summary>
    public bool Shift(string id, int by) => ChangeItems(items =>
    {
        var from = items.FindIndex(i => i.Id == id);
        if (from < 0) return false;
        var brothers = items.Select((item, i) => (item, i)).Where(x => x.item.Set.Parent == items[from].Set.Parent).Select(x => x.i).ToList();
        var to = brothers.IndexOf(from) + Math.Sign(by);
        if (to < 0 || to >= brothers.Count) return false;
        (items[from], items[brothers[to]]) = (items[brothers[to]], items[from]);
        return true;
    });

    /// <summary>
    /// Takes an item out of the project; what it holds goes up to where it was. Its pictures stay in its folder and a
    /// copy of the project is kept, so that it can be brought back by hand.
    /// </summary>
    public bool Remove(string id)
    {
        if (Session?.Slug == id) Close();
        return ChangeItems(items =>
        {
            var from = items.FindIndex(i => i.Id == id);
            if (from < 0) return false;
            var parent = items[from].Set.Parent;
            items.RemoveAt(from);
            for (var i = 0; i < items.Count; i++)
                if (items[i].Set.Parent == id) items[i] = items[i] with { Set = items[i].Set with { Parent = parent } };
            StoryProject.Keep(Library.Root, "before-removing");
            return true;
        });
    }

    private bool ChangeItems(Func<List<ProjectItem>, bool> change)
    {
        var changed = false;
        if (Project is null || !Try(() => StoryProject.Change(Library.Root, project =>
        {
            var items = project.Items.ToList();
            changed = change(items);
            return changed ? project with { Items = [.. items] } : project;
        }))) return false;
        if (changed) Notify();
        return changed;
    }
}
