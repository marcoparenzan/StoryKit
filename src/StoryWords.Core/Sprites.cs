namespace StoryWords;

/// <summary>The characters, settings and objects of a part of the tree, as things to draw.</summary>
public static class Sprites
{
    // The holders a new project starts with are headings, not things to draw.
    private static readonly HashSet<string> Headings = ["sprites", "characters", "settings", "objects"];

    private static string? KindOf(Node node) => node.Kind switch
    {
        NodeKind.Character => "personaggio",
        NodeKind.Setting => "sfondo",
        NodeKind.Object => "oggetto",
        _ => null,
    };

    private static bool Drawable(Node node) => KindOf(node) is not null && !Headings.Contains(node.Id);

    /// <summary>What can be drawn in an object and below it, in the order of the tree.</summary>
    public static IReadOnlyList<(Node Node, Sprite Sprite)> Of(WordsProject project, string root)
    {
        var found = new List<(Node, Sprite)>();
        void Walk(Node node, int depth)
        {
            if (Drawable(node))
            {
                var holder = project.Find(node.Parent);
                for (var up = 0; holder is not null && !Drawable(holder) && up < 64; up++) holder = project.Find(holder.Parent);
                found.Add((node, new Sprite(node.Title, KindOf(node)!, node.Text, holder?.Title ?? "")));
            }
            if (depth < 64)
                foreach (var child in project.Children(node.Id)) Walk(child, depth + 1);
        }
        if (project.Find(root) is { } start) Walk(start, 0);
        return found;
    }
}
