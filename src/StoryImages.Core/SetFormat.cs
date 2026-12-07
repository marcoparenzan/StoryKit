using System.Globalization;

namespace StoryImages;

/// <summary>An image set as <c>set.yaml</c>. See docs/storyimages/FORMAT.md.</summary>
public static class SetFormat
{
    public const string FormatName = "storyimages";
    public const int Version = 1;
    public const string FileName = "set.yaml";

    /// <summary>One item with its chat, as a single document.</summary>
    public static string Write(ImageSet set) => YamlText.Write(ItemMap(new Map()
        .Add("format", FormatName)
        .Add("formatVersion", Version), set));

    /// <summary>Adds to a map what describes an item, with its chat.</summary>
    internal static Map ItemMap(Map map, ImageSet set) => map
        .Add("name", set.Name)
        .Add("description", Optional(set.Description))
        .Add("parent", Optional(set.Parent))
        .Add("tags", set.Tags.IsEmpty ? null : List(set.Tags, t => t))
        .Add("style", Optional(set.Style))
        .Add("rules", Optional(set.Rules))
        .Add("size", new Inline([set.Width, set.Height]))
        .Add("poses", List(set.Poses, p => p))
        .Add("references", List(set.References, r => new Map()
            .Add("id", r.Id).Add("file", r.File).Add("role", Word(r.Role)).Add("used", r.Used ? null : false)))
        .Add("pictures", List(set.Pictures, p => new Map()
            .Add("id", p.Id).Add("pose", p.Pose).Add("file", p.File).Add("state", Word(p.State))
            .Add("size", new Inline([p.Width, p.Height]))
            .Add("created", Date(p.Created)).Add("model", p.Model).Add("prompt", Optional(p.Prompt))))
        .Add("sheets", set.Sheets is not { } s ? null : new Map()
            .Add("size", new Inline([s.Width, s.Height]))
            .Add("cell", new Inline([s.CellWidth, s.CellHeight]))
            .Add("sprites", List(s.Cells, c => new Map()
                .Add("pose", c.Pose).Add("sheet", c.Sheet).Add("at", new Inline([c.X, c.Y])).Add("source", c.Source))))
        .Add("chat", ChatList(set.Chat));

    internal static ImmutableArray<ChatMessage> ReadChat(string text)
    {
        var m = new MapReader(YamlText.Parse(text), "The chat");
        var chat = Messages(m);
        m.Done();
        return chat;
    }

    private static List<object> ChatList(ImmutableArray<ChatMessage> chat) => List(chat, m => new Map()
        .Add("id", m.Id).Add("from", m.FromUser ? "you" : "assistant").Add("at", Date(m.At))
        .Add("about", m.Pose)
        .Add("text", Optional(m.Text))
        .Add("files", List(m.Files, f => f))
        .Add("requests", List(m.Requests, r => new Map()
            .Add("id", r.Id).Add("pose", r.Pose).Add("description", Optional(r.Description))
            .Add("size", new Inline([r.Width, r.Height])).Add("done", r.Done ? true : null)))
        .Add("similar", List(m.Similar, s => new Map().Add("name", s.Name).Add("description", Optional(s.Description)))));

    private static List<object> List<T>(ImmutableArray<T> items, Func<T, object> write) => [.. items.Select(write)];
    private static string? Optional(string text) => text.Length == 0 ? null : text;
    private static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    private static string Date(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    /// <exception cref="DocumentFormatException">The set cannot be read.</exception>
    public static ImageSet Read(string text)
    {
        try
        {
            var set = ReadRoot(new MapReader(YamlText.Parse(text), "The set"));
            if (Check(set) is { } problem) throw new DocumentFormatException(problem);
            return set;
        }
        catch (DocumentFormatException e) { throw e.In(FileName); }
    }

    private static ImageSet ReadRoot(MapReader m)
    {
        if (m.String("format") != FormatName) throw m.Fail($"This is not an image set (format must be '{FormatName}').");
        if (m.Int("formatVersion", 0) is var version && version != Version)
            throw m.Fail($"The set has format version {version}; this program reads version {Version}.");
        var set = ReadItem(m);
        m.Done();
        return set;
    }

    internal static ImageSet ReadItem(MapReader m)
    {
        var (width, height) = Size(m);
        return new ImageSet
        {
            Name = m.String("name"),
            Description = m.String("description", ""),
            Parent = m.String("parent", ""),
            Tags = Names.Tags(m.Items("tags").Select(n => MapReader.Text(n, "tag"))),
            Style = m.String("style", ""),
            Rules = m.String("rules", ""),
            Width = width, Height = height,
            Poses = [.. m.Items("poses").Select(n => MapReader.Text(n, "pose"))],
            References = Items(m, "references", "A reference", r => new Reference(r.String("id"), r.String("file"),
                r.Enum_("role", ReferenceRole.Identity), r.Bool("used", true))),
            Pictures = Items(m, "pictures", "A picture", p =>
            {
                var (w, h) = Size(p);
                return new Picture
                {
                    Id = p.String("id"), Pose = p.String("pose"), File = p.String("file"),
                    State = p.Enum_("state", PictureState.Candidate), Width = w, Height = h,
                    Created = Date(p, "created"), Model = p.OptionalString("model"), Prompt = p.String("prompt", ""),
                };
            }),
            Sheets = ReadSheets(m),
            Chat = Messages(m),
        };
    }

    private static SpriteSheets? ReadSheets(MapReader m)
    {
        if (m.Optional("sheets") is not { } node) return null;
        var s = new MapReader(node, "The sheets");
        var (width, height) = Pair(s, "size");
        var (cellWidth, cellHeight) = Pair(s, "cell");
        var cells = Items(s, "sprites", "A sprite", c =>
        {
            var (x, y) = Pair(c, "at");
            return new SpriteCell(c.String("pose"), c.String("sheet"), x, y, c.String("source"));
        });
        s.Done();
        return new SpriteSheets(width, height, cellWidth, cellHeight, cells);

        static (int, int) Pair(MapReader map, string key) =>
            map.Numbers(key, 2) is [var a, var b] ? ((int)a, (int)b) : throw map.Fail($"'{key}' must be two numbers.");
    }

    private static ImmutableArray<ChatMessage> Messages(MapReader m) => Items(m, "chat", "A message", c => new ChatMessage
    {
        Id = c.String("id"),
        FromUser = c.String("from") switch { "you" => true, "assistant" => false, _ => throw c.Fail("'from' must be you or assistant.") },
        At = Date(c, "at"), Text = c.String("text", ""),
        Pose = c.OptionalString("about"),
        Files = [.. c.Items("files").Select(n => MapReader.Text(n, "file"))],
        Requests = Items(c, "requests", "A request", r =>
        {
            var (w, h) = Size(r);
            return new PictureRequest(r.String("id"), r.String("pose"), r.String("description", ""), w, h, r.Bool("done", false));
        }),
        Similar = Items(c, "similar", "A similar set", s => new SimilarSet(s.String("name"), s.String("description", ""))),
    });

    internal static (int, int) Size(MapReader m) =>
        m.Numbers("size", 2) is [var w, var h] && w is >= Names.MinSide and <= Names.MaxSide && h is >= Names.MinSide and <= Names.MaxSide
            ? ((int)w, (int)h)
            : throw m.Fail($"'size' must be two numbers between {Names.MinSide} and {Names.MaxSide}.");

    private static DateTimeOffset Date(MapReader m, string key) =>
        DateTimeOffset.TryParse(m.String(key), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            ? date : throw m.Fail($"'{key}' must be a date and time.");

    private static ImmutableArray<T> Items<T>(MapReader m, string key, string what, Func<MapReader, T> read) =>
    [
        .. m.Items(key).Select(node =>
        {
            var item = new MapReader(node, what);
            var result = read(item);
            item.Done();
            return result;
        }),
    ];

    /// <summary>Why a set cannot be used; null when it can. Files must stay inside its folder.</summary>
    public static string? Check(ImageSet set)
    {
        var files = set.References.Select(r => r.File).Concat(set.Pictures.Select(p => p.File)).Concat(set.Chat.SelectMany(m => m.Files));
        if (files.FirstOrDefault(f => !PackagePath.IsSafe(f)) is { } unsafePath) return $"'{unsafePath}' is not a path inside the set.";
        var ids = set.References.Select(r => r.Id).Concat(set.Pictures.Select(p => p.Id)).Concat(set.Chat.Select(m => m.Id))
            .Concat(set.Chat.SelectMany(m => m.Requests).Select(r => r.Id)).ToList();
        if (ids.Count != ids.Distinct(StringComparer.Ordinal).Count()) return "An id is used twice.";
        if (set.Poses.Concat(set.Pictures.Select(p => p.Pose)).FirstOrDefault(p => p != Names.Slug(p) || p.Length == 0) is { } pose)
            return $"'{pose}' is not a pose name (lower case words joined by hyphens).";
        return null;
    }
}
