using StoryPoint.Model;

namespace StoryPoint.Rules;

/// <summary>
/// Searches objects by what they are and what they mean. Every criterion that is set must match; comparisons ignore case.
/// </summary>
public sealed record ObjectQuery
{
    public string? Role { get; init; }
    /// <summary>One of <see cref="TypeNames"/>.</summary>
    public string? Type { get; init; }
    /// <summary>Language of a code block.</summary>
    public string? Language { get; init; }
    public string? Tag { get; init; }
    /// <summary>Part of the name, of the visible text, of the code or of the semantic description.</summary>
    public string? Text { get; init; }
    public string? SlideId { get; init; }
    public string? SectionId { get; init; }

    public static readonly string[] TypeNames = ["text", "image", "shape", "line", "group", "code", "slide"];

    public static string TypeOf(VisualObject o) => o switch
    {
        TextObject => "text", ImageObject => "image", ShapeObject => "shape", LineObject => "line",
        GroupObject => "group", CodeObject => "code", SlideObject => "slide", _ => "unknown",
    };

    /// <summary>Matches in reading order, including objects inside groups.</summary>
    public IEnumerable<(Section Section, Slide Slide, VisualObject Object)> Run(Story story) =>
        from section in story.Sections
        where SectionId is null || section.Id == SectionId
        from slide in section.Slides
        where SlideId is null || slide.Id == SlideId
        from item in slide.Objects.Flatten()
        where Matches(item)
        select (section, slide, item);

    public bool Matches(VisualObject o)
    {
        static bool Same(string? wanted, string? actual) =>
            string.IsNullOrWhiteSpace(wanted) || string.Equals(wanted.Trim(), actual, StringComparison.OrdinalIgnoreCase);

        if (!Same(Role, o.Semantics?.Role) || !Same(Type, TypeOf(o))) return false;
        if (!string.IsNullOrWhiteSpace(Language) && !Same(Language, (o as CodeObject)?.Language)) return false;
        if (!string.IsNullOrWhiteSpace(Tag) && o.Semantics?.Tags.Any(t => Same(Tag, t)) != true) return false;
        if (string.IsNullOrWhiteSpace(Text)) return true;
        return new[] { o.Name, ContentOf(o), o.Semantics?.Description }
            .Any(value => value?.Contains(Text.Trim(), StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>The words an object shows. Code kept in a file is not read.</summary>
    public static string? ContentOf(VisualObject o) => o switch
    {
        TextObject t => t.Body.PlainText,
        CodeObject c => c.Source,
        SlideObject s => string.Join("\n", s.Content.Objects.Flatten().Select(ContentOf)
            .Where(words => !string.IsNullOrWhiteSpace(words)).Prepend(s.Content.Title)),
        _ => null,
    };
}
