namespace StoryKit.Packages;

/// <summary>Something to be drawn, as it passes from the story to the pictures.</summary>
/// <param name="Kind">"personaggio", "sfondo" or "oggetto".</param>
/// <param name="Inside">The name of what holds it, such as the group of a character; empty when it stands alone.</param>
public sealed record Sprite(string Name, string Kind, string Description = "", string Inside = "");

/// <summary>
/// A list of sprites as text, copied from StoryWords and pasted into StoryImages. It is plain YAML, so it can be read
/// and corrected on the way.
/// </summary>
public static class SpriteList
{
    public const string Format = "storykit-sprites";

    public static string Write(IEnumerable<Sprite> sprites) =>
        "# Things to draw. In StoryImages open a project, press \"From StoryWords…\" and paste all of this.\n" +
        YamlText.Write(new Map()
            .Add("format", Format)
            .Add("items", sprites.Select(s => (object)new Map()
                .Add("name", s.Name)
                .Add("kind", s.Kind)
                .Add("inside", s.Inside.Length == 0 ? null : s.Inside)
                .Add("description", s.Description.Length == 0 ? null : s.Description)).ToList()));

    /// <exception cref="DocumentFormatException">The text is not a list of sprites.</exception>
    public static IReadOnlyList<Sprite> Read(string text)
    {
        // A list taken from a chat often comes inside a code block.
        var lines = text.ReplaceLineEndings("\n").Split('\n').Where(l => !l.StartsWith("```", StringComparison.Ordinal));
        var m = new MapReader(YamlText.Parse(string.Join('\n', lines)), "The list");
        if (m.String("format", "") != Format) throw m.Fail($"This is not a list copied from StoryWords (it has no 'format: {Format}').");
        var sprites = m.Items("items").Select(node =>
        {
            var item = new MapReader(node, "An item");
            var sprite = new Sprite(item.String("name").Trim(), item.String("kind", "").Trim(),
                item.String("description", "").Trim(), item.String("inside", "").Trim());
            item.Done();
            return sprite.Name.Length > 0 ? sprite : throw item.Fail("An item has no name.");
        }).ToList();
        m.Done();
        return sprites;
    }
}
