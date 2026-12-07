namespace StoryImages.UI;

public sealed partial class ImagesController
{
    /// <summary>The list pasted from StoryWords; null with the reason in the message.</summary>
    public IReadOnlyList<Sprite>? ReadSprites(string text)
    {
        IReadOnlyList<Sprite>? sprites = null;
        Try(() => sprites = SpriteList.Read(text));
        return sprites;
    }

    /// <summary>The item of the project with this name, if there is one.</summary>
    public string? ItemNamed(string name) => Project is not { } project ? null :
        (project.Items.FirstOrDefault(i => string.Equals(i.Set.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? project.Items.FirstOrDefault(i => i.Id == Names.Slug(name)))?.Id;

    /// <summary>
    /// Makes an item for each sprite, or brings an existing one up to date: its description is replaced when the list
    /// has one; pictures, references, poses and chat stay.
    /// </summary>
    /// <param name="chosen">Each sprite with the id of the item it stands for; null for a new item.</param>
    /// <returns>How many items were made or changed.</returns>
    public int ImportSprites(IReadOnlyList<(Sprite Sprite, string? Item)> chosen)
    {
        if (Project is not { } project) return 0;
        var made = new List<(Sprite Sprite, string Id)>();
        var problems = new List<string>();
        var added = 0;
        foreach (var (sprite, item) in chosen)
        {
            var done = Try(() =>
            {
                var name = Names.Line(sprite.Name);
                var description = Names.Clean(sprite.Description).Trim();
                if (item is null)
                {
                    var session = SetSession.Create(Library.NewFolder(name), new ImageSet
                    {
                        Name = name, Description = description, Tags = Names.Tags([sprite.Kind]), Width = project.Width, Height = project.Height,
                    });
                    made.Add((sprite, session.Slug));
                    added++;
                }
                else
                {
                    var session = SetSession.Open(Library.FolderOf(item));
                    var set = session.Set;
                    session.Save(set with
                    {
                        Description = description.Length > 0 ? description : set.Description,
                        Tags = Names.Tags([.. set.Tags, sprite.Kind]),
                    });
                    made.Add((sprite, item));
                }
            });
            if (!done) problems.Add($"{sprite.Name}: {Message}");
        }

        // The holders are linked when every item exists. A place chosen earlier by hand is kept.
        foreach (var (sprite, id) in made.Where(m => m.Sprite.Inside.Length > 0))
        {
            var holder = made.FirstOrDefault(m => string.Equals(m.Sprite.Name, sprite.Inside, StringComparison.OrdinalIgnoreCase)).Id
                ?? ItemNamed(sprite.Inside);
            if (holder is null || Holds(id, holder)) continue;
            Try(() =>
            {
                var session = SetSession.Open(Library.FolderOf(id));
                if (session.Set.Parent.Length == 0) session.Save(session.Set with { Parent = holder });
            });
        }

        var summary = $"{added} new item(s), {made.Count - added} brought up to date.";
        Report(problems.Count == 0 ? summary : $"{summary} {string.Join(" ", problems)}", problems.Count > 0);
        return made.Count;
    }

    /// <summary>Whether an item is, or holds at any depth, another one.</summary>
    public bool Holds(string holder, string item)
    {
        if (Project is not { } project) return false;
        var seen = new HashSet<string>();
        for (var id = item; id.Length > 0 && seen.Add(id); id = project.Items.FirstOrDefault(i => i.Id == id)?.Set.Parent ?? "")
            if (id == holder) return true;
        return false;
    }

    /// <summary>Puts the open item inside another; empty for the top.</summary>
    public bool SetParent(string parent) => Session is { } open && (parent.Length == 0 || !Holds(open.Slug, parent))
        && Edit(set => set with { Parent = parent });
}
