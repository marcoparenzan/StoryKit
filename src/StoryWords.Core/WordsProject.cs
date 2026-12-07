using System.Text;

namespace StoryWords;

/// <summary>What an object of a story is. A folder only holds others.</summary>
public enum NodeKind { Folder, Story, Scene, Character, Setting, Object }

/// <param name="Parent">The id of the node that holds it; null at the top.</param>
/// <param name="Text">The description of the object, written by the person or by the assistant.</param>
public sealed record Node(string Id, string? Parent, NodeKind Kind, string Title, string Text = "");

/// <summary>
/// A story and what it is made of, as a tree: the story, the scenes, the characters, settings and objects to draw.
/// The order of the list is the order among brothers.
/// </summary>
public sealed record WordsProject
{
    public const string FormatName = "storywords";
    public const int Version = 2;
    public const string FileName = "words.yaml";

    public string Name { get; init; } = "";
    /// <summary>The project of StoryImages where the characters and the scenes of this story are drawn.</summary>
    public string PictureProject { get; init; } = "";
    public ImmutableArray<Node> Nodes { get; init; } = [];

    public Node? Find(string? id) => Nodes.FirstOrDefault(n => n.Id == id);
    public IEnumerable<Node> Children(string? id) => Nodes.Where(n => n.Parent == id);

    public static string NewId() => "n-" + Guid.NewGuid().ToString("N")[..8];

    /// <summary>One line, without control characters.</summary>
    public static string Line(string text) => Clean(text).Replace('\n', ' ').Replace('\t', ' ').Trim();

    /// <summary>Text as it is stored: line feeds only, no other control characters, no unpaired surrogates.</summary>
    public static string Clean(string text)
    {
        text = text.ReplaceLineEndings("\n");
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) result.Append(c).Append(text[++i]);
            else if (!char.IsSurrogate(c) && c < 0xFFFE && (!char.IsControl(c) || c is '\n' or '\t')) result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>A project just started: the places where the objects of a story go.</summary>
    public static WordsProject Start(string name) => new()
    {
        Name = name,
        Nodes =
        [
            new Node("story", null, NodeKind.Story, "Story"),
            new Node("scenes", null, NodeKind.Folder, "Scenes"),
            new Node("sprites", null, NodeKind.Folder, "Sprites"),
            new Node("characters", "sprites", NodeKind.Folder, "Characters"),
            new Node("settings", "sprites", NodeKind.Folder, "Settings"),
            new Node("objects", "sprites", NodeKind.Folder, "Objects"),
        ],
    };

    public WordsProject Add(Node node) =>
        Find(node.Id) is null && (node.Parent is null || Find(node.Parent) is not null) ? this with { Nodes = Nodes.Add(node) } : this;

    public WordsProject Change(string id, Func<Node, Node> change) =>
        this with { Nodes = [.. Nodes.Select(n => n.Id == id ? change(n) with { Id = n.Id, Parent = n.Parent } : n)] };

    /// <summary>Whether <paramref name="id"/> is <paramref name="ancestor"/> or lies below it.</summary>
    public bool Within(string? id, string ancestor)
    {
        for (var node = Find(id); node is not null; node = Find(node.Parent))
            if (node.Id == ancestor) return true;
        return false;
    }

    /// <summary>Puts a node, with what it holds, last under another; unchanged when that would make a loop.</summary>
    public WordsProject Move(string id, string? parent)
    {
        if (Find(id) is not { } node || (parent is not null && (Find(parent) is null || Within(parent, id)))) return this;
        return this with { Nodes = Nodes.Remove(node).Add(node with { Parent = parent }) };
    }

    /// <summary>Moves a node before or after its brother.</summary>
    public WordsProject Shift(string id, int by)
    {
        if (Find(id) is not { } node) return this;
        var brothers = Children(node.Parent).ToList();
        var at = brothers.IndexOf(node) + by;
        if (at < 0 || at >= brothers.Count) return this;
        var (a, b) = (Nodes.IndexOf(node), Nodes.IndexOf(brothers[at]));
        return this with { Nodes = Nodes.SetItem(a, brothers[at]).SetItem(b, node) };
    }

    /// <summary>Removes a node and what it holds.</summary>
    public WordsProject Remove(string id) => this with { Nodes = [.. Nodes.Where(n => !Within(n.Id, id))] };

    /// <summary>The tree in words, one line per node.</summary>
    public string Outline()
    {
        var text = new StringBuilder();
        void Walk(string? parent, int depth)
        {
            foreach (var node in Children(parent))
            {
                text.Append(' ', depth * 2).Append("- ").Append(node.Title).Append(" [id: ").Append(node.Id).Append(", ")
                    .Append(node.Kind.ToString().ToLowerInvariant())
                    .Append(node.Text.Length == 0 && node.Kind != NodeKind.Folder ? ", empty" : "").Append("]\n");
                if (depth < 12) Walk(node.Id, depth + 1);
            }
        }
        Walk(null, 0);
        return text.ToString();
    }

    public static string Write(WordsProject project) => YamlText.Write(new Map()
        .Add("format", FormatName)
        .Add("formatVersion", Version)
        .Add("name", project.Name)
        .Add("pictures", project.PictureProject.Length == 0 ? null : project.PictureProject)
        .Add("objects", project.Nodes.Select(n => (object)new Map()
            .Add("id", n.Id).Add("parent", n.Parent).Add("kind", n.Kind.ToString().ToLowerInvariant()).Add("title", n.Title)
            .Add("text", n.Text.Length == 0 ? null : n.Text)).ToList()));

    /// <exception cref="DocumentFormatException">The project cannot be read.</exception>
    public static WordsProject Read(string text)
    {
        try
        {
            var m = new MapReader(YamlText.Parse(text), "The project");
            if (m.String("format") != FormatName) throw m.Fail($"This is not a StoryWords project (format must be '{FormatName}').");
            if (m.Int("formatVersion", 0) is var version && version != Version)
                throw m.Fail($"The project has format version {version}; this program reads version {Version}.");
            var project = new WordsProject
            {
                Name = m.String("name"),
                PictureProject = m.String("pictures", ""),
                Nodes =
                [
                    .. m.Items("objects").Select(item =>
                    {
                        var o = new MapReader(item, "An object");
                        var node = new Node(o.String("id"), o.OptionalString("parent"), o.Enum_("kind", NodeKind.Folder), o.String("title"),
                            o.String("text", ""));
                        o.Done();
                        return node;
                    }),
                ],
            };
            m.Done();
            if (project.Nodes.Select(n => n.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != project.Nodes.Length)
                throw m.Fail("Two objects have the same id.");
            if (project.Nodes.Any(n => !PackagePath.IsSafe(n.Id) || n.Id.Contains('/'))) throw m.Fail("An id cannot name a file.");
            // Every node must reach the top: no missing parent and no loop.
            var reached = new HashSet<string>(StringComparer.Ordinal);
            void Walk(string? parent)
            {
                foreach (var node in project.Children(parent))
                    if (reached.Add(node.Id)) Walk(node.Id);
            }
            Walk(null);
            return reached.Count == project.Nodes.Length ? project : throw m.Fail("An object has a missing parent, or the tree has a loop.");
        }
        catch (DocumentFormatException e) { throw e.In(FileName); }
    }
}
