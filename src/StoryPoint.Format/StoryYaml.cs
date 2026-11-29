using StoryPoint.Model;
using YamlDotNet.RepresentationModel;

namespace StoryPoint.Format;

/// <summary>Changes a document of version <see cref="From"/> into version From + 1, in place.</summary>
public interface IStoryMigration
{
    int From { get; }
    void Apply(YamlMappingNode root);
}

public sealed record StoryReadResult(Story Story, int OriginalVersion)
{
    public bool Migrated => OriginalVersion != StoryYaml.CurrentVersion;
}

/// <summary>The text of <c>story.yaml</c>.</summary>
public static class StoryYaml
{
    public const string FormatName = "storypoint";
    public const int CurrentVersion = 1;
    public const string FileName = "story.yaml";

    public static string Write(Story story) => YamlText.Write(StoryWriter.Write(story));

    /// <summary>Parses, migrates, reads and validates. Throws <see cref="DocumentFormatException"/>.</summary>
    public static StoryReadResult Read(string text, IEnumerable<IStoryMigration>? migrations = null)
    {
        try { return Parse(text, migrations); }
        catch (DocumentFormatException e) { throw e.In(FileName); }
    }

    private static StoryReadResult Parse(string text, IEnumerable<IStoryMigration>? migrations)
    {
        var root = YamlText.Parse(text);
        var header = new MapReader(root, "The document");
        if (header.String("format") != FormatName) throw header.Fail($"This is not a StoryPoint document (format must be '{FormatName}').");
        var versionNode = header.Required("formatVersion");
        var version = header.Int("formatVersion", 0);
        if (version > CurrentVersion)
            throw MapReader.Error(versionNode, $"The document has format version {version}; this program reads up to {CurrentVersion}.");

        var original = version;
        var chain = (migrations ?? []).ToDictionary(m => m.From);
        while (version < CurrentVersion)
        {
            if (!chain.TryGetValue(version, out var migration))
                throw MapReader.Error(versionNode, $"There is no migration from format version {version}.");
            migration.Apply(root);
            version++;
            root.Children[new YamlScalarNode("formatVersion")] = new YamlScalarNode(version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var reader = new StoryReader();
        var story = reader.Read(root);
        var problems = StoryValidator.Validate(story);
        if (problems.Count > 0)
        {
            var first = problems[0];
            var message = first + (problems.Count > 1 ? $" (and {problems.Count - 1} more)" : "");
            throw first.Id is not null && reader.Locations.TryGetValue(first.Id, out var node)
                ? MapReader.Error(node, message)
                : new DocumentFormatException(message);
        }
        return new StoryReadResult(story, original);
    }
}
