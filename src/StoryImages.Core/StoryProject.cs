using System.Globalization;

namespace StoryImages;

/// <summary>One thing drawn in a project: a character, a background, an object. Its chat is kept apart.</summary>
/// <param name="Id">Names its folder under <c>resources/</c> and its files.</param>
public sealed record ProjectItem(string Id, ImageSet Set);

/// <summary>
/// A project of StoryImages: one folder with <c>project.yaml</c>, which describes everything in it, the pictures under
/// <c>resources/</c> and the conversations under <c>chat/</c>. See docs/storyimages/FORMAT.md.
/// </summary>
public sealed record StoryProject
{
    public const string FormatName = "storykit-project";
    public const int Version = 2;
    public const string FileName = "project.yaml";
    public const string Resources = "resources";
    /// <summary>The folder of <c>resources/</c> with the pictures that show the style; no item may take the name.</summary>
    public const string StyleFolder = "style";
    /// <summary>How a reference names a picture of the style of the project.</summary>
    public const string StylePrefix = "$style/";

    public string Name { get; init; } = "";
    /// <summary>The drawing technique, in words; when written it replaces that of each item.</summary>
    public string Style { get; init; } = "";
    /// <summary>What always holds; added to the rules of each item.</summary>
    public string Rules { get; init; } = "";
    /// <summary>Pictures that show the style: file names in <c>resources/style/</c>. Sent with every picture.</summary>
    public ImmutableArray<string> StyleImages { get; init; } = [];
    /// <summary>Size of the pictures of new items.</summary>
    public int Width { get; init; } = 1024;
    public int Height { get; init; } = 1024;
    public int SheetWidth { get; init; } = 4096;
    public int SheetHeight { get; init; } = 4096;
    public int CellWidth { get; init; } = 512;
    public int CellHeight { get; init; } = 512;
    public ImmutableArray<ProjectItem> Items { get; init; } = [];

    /// <summary>The item as it is drawn in this project. For requests only: it is never saved.</summary>
    public ImageSet Apply(ImageSet set) => set with
    {
        Style = Style.Length > 0 ? Style : set.Style,
        Rules = string.Join('\n', new[] { Rules, set.Rules }.Where(r => r.Length > 0).Distinct()),
        References =
        [
            .. set.References,
            .. StyleImages.Select((file, i) => new Reference($"style-{i}", StylePrefix + file, ReferenceRole.Style)),
        ],
    };

    public static bool Exists(string folder) => File.Exists(Path.Combine(folder, FileName));

    public static string Write(StoryProject project) => YamlText.Write(new Map()
        .Add("format", FormatName)
        .Add("formatVersion", Version)
        .Add("name", project.Name)
        .Add("style", new Map()
            .Add("description", project.Style.Length == 0 ? null : project.Style)
            .Add("rules", project.Rules.Length == 0 ? null : project.Rules)
            .Add("images", project.StyleImages.Select(f => (object)f).ToList()))
        .Add("size", new Inline([project.Width, project.Height]))
        .Add("spritesheet", new Map()
            .Add("size", new Inline([project.SheetWidth, project.SheetHeight]))
            .Add("cell", new Inline([project.CellWidth, project.CellHeight])))
        .Add("items", project.Items.Select(i => (object)SetFormat.ItemMap(new Map().Add("id", i.Id), i.Set)).ToList()));

    /// <exception cref="DocumentFormatException">The project cannot be read.</exception>
    public static StoryProject Read(string text)
    {
        try
        {
            var m = new MapReader(YamlText.Parse(text), "The project");
            if (m.String("format") != FormatName) throw m.Fail($"This is not a project (format must be '{FormatName}').");
            if (m.Int("formatVersion", 0) != Version) throw m.Fail($"This program reads project version {Version}.");
            var name = m.String("name");
            string style = "", rules = "";
            ImmutableArray<string> images = [];
            if (m.Optional("style") is { } node)
            {
                var s = new MapReader(node, "The style");
                style = s.String("description", "");
                rules = s.String("rules", "");
                images = [.. s.Items("images").Select(n => MapReader.Text(n, "image"))];
                s.Done();
            }
            var project = new StoryProject { Name = name, Style = style, Rules = rules, StyleImages = images };
            if (m.Optional("size") is not null)
            {
                var (w, h) = SetFormat.Size(m);
                project = project with { Width = w, Height = h };
            }
            if (m.Optional("spritesheet") is { } sheet)
            {
                var s = new MapReader(sheet, "The spritesheet");
                var (w, h) = Pair(s, "size", project.SheetWidth, project.SheetHeight);
                var (cw, ch) = Pair(s, "cell", project.CellWidth, project.CellHeight);
                s.Done();
                project = project with { SheetWidth = w, SheetHeight = h, CellWidth = cw, CellHeight = ch };
            }
            var items = m.Items("items").Select(n =>
            {
                var item = new MapReader(n, "An item");
                var id = item.String("id");
                var set = SetFormat.ReadItem(item);
                item.Done();
                if (id != Names.Slug(id) || id is "" or StyleFolder) throw item.Fail($"'{id}' cannot name an item.");
                if (SetFormat.Check(set) is { } problem) throw item.Fail($"{id}: {problem}");
                return new ProjectItem(id, set);
            }).ToImmutableArray();
            m.Done();
            if (items.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
                throw m.Fail("Two items have the same id.");
            if (images.Any(f => !PackagePath.IsSafe(f))) throw m.Fail("A picture of the style is not a file of the project.");
            return project with { Items = items };
        }
        catch (DocumentFormatException e) { throw e.In(FileName); }

        static (int, int) Pair(MapReader m, string key, int width, int height)
        {
            if (m.Optional(key) is null) return (width, height);
            return m.Numbers(key, 2) is [var w, var h] && w is >= 1 and <= 8192 && h is >= 1 and <= 8192
                ? ((int)w, (int)h)
                : throw m.Fail($"'{key}' must be two numbers between 1 and 8192.");
        }
    }

    // One program writes at a time; other windows of the same process wait here.
    private static readonly Lock Writing = new();

    /// <summary>The project of a folder; one is started, named like the folder, when there is none.</summary>
    public static StoryProject Open(string folder)
    {
        lock (Writing)
        {
            if (Exists(folder)) return Read(PackageFiles.Text(File.ReadAllBytes(Path.Combine(folder, FileName)), FileName));
            var project = new StoryProject { Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) };
            Store(folder, project);
            return project;
        }
    }

    /// <summary>Reads the project again, changes it and writes it.</summary>
    public static StoryProject Change(string folder, Func<StoryProject, StoryProject> change)
    {
        lock (Writing)
        {
            var project = change(Open(folder));
            Store(folder, project);
            return project;
        }
    }

    private static void Store(string folder, StoryProject project)
    {
        Directory.CreateDirectory(folder);
        var text = Write(project);
        Read(text);
        PackageFiles.Save(folder, PackageKind.Folder, FileName, PackageFiles.Bytes(text), [], "StoryImages");
    }
}
