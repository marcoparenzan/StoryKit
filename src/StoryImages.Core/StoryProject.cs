namespace StoryImages;

/// <summary>
/// What a story has in common, as <c>project.yaml</c> in its folder: how it is drawn, what always holds and which sets
/// of the library it uses. The sets say who is drawn; the project says how. See docs/storyimages/FORMAT.md.
/// </summary>
public sealed record StoryProject
{
    public const string FormatName = "storykit-project";
    public const int Version = 1;
    public const string FileName = "project.yaml";

    public string Name { get; init; } = "";
    /// <summary>The drawing technique of the story; when written it replaces that of each set.</summary>
    public string Style { get; init; } = "";
    /// <summary>What always holds in the story; added to the rules of each set.</summary>
    public string Rules { get; init; } = "";
    /// <summary>Folder names of sets of the library.</summary>
    public ImmutableArray<string> Sets { get; init; } = [];

    /// <summary>The set as it is drawn in this story. For prompts only: it is never saved.</summary>
    public ImageSet Apply(ImageSet set) => set with
    {
        Style = Style.Length > 0 ? Style : set.Style,
        Rules = string.Join('\n', new[] { Rules, set.Rules }.Where(r => r.Length > 0).Distinct()),
    };

    public static string Write(StoryProject project) => YamlText.Write(new Map()
        .Add("format", FormatName)
        .Add("formatVersion", Version)
        .Add("name", project.Name)
        .Add("style", project.Style.Length == 0 ? null : project.Style)
        .Add("rules", project.Rules.Length == 0 ? null : project.Rules)
        .Add("sets", project.Sets.Select(s => (object)s).ToList()));

    /// <exception cref="DocumentFormatException">The project cannot be read.</exception>
    public static StoryProject Read(string text)
    {
        try
        {
            var m = new MapReader(YamlText.Parse(text), "The project");
            if (m.String("format") != FormatName) throw m.Fail($"This is not a project (format must be '{FormatName}').");
            if (m.Int("formatVersion", 0) != Version) throw m.Fail($"This program reads project version {Version}.");
            var project = new StoryProject
            {
                Name = m.String("name"), Style = m.String("style", ""), Rules = m.String("rules", ""),
                Sets = [.. m.Items("sets").Select(n => MapReader.Text(n, "set"))],
            };
            m.Done();
            return project;
        }
        catch (DocumentFormatException e) { throw e.In(FileName); }
    }

    /// <summary>The project of a folder; one is started, named like the folder, when there is none.</summary>
    public static StoryProject Open(string folder)
    {
        var file = Path.Combine(folder, FileName);
        if (File.Exists(file)) return Read(File.ReadAllText(file));
        var project = new StoryProject { Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) };
        project.Save(folder);
        return project;
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName);
        File.WriteAllText(file + ".tmp", Write(this));
        File.Move(file + ".tmp", file, overwrite: true);
    }
}
