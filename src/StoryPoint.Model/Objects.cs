using System.Collections.Immutable;

namespace StoryPoint.Model;

public sealed record RichText
{
    public ImmutableArray<Paragraph> Paragraphs { get; init; } = [];

    public static RichText Empty { get; } = new() { Paragraphs = [new Paragraph()] };

    public static RichText Plain(string text) => new()
    {
        Paragraphs = [.. text.ReplaceLineEndings("\n").Split('\n').Select(line =>
            new Paragraph { Runs = line.Length == 0 ? [] : [new Run { Text = line }] })],
    };

    public string PlainText => string.Join("\n", Paragraphs.Select(p => p.PlainText));
    public bool IsEmpty => Paragraphs.All(p => p.Runs.All(r => r.Text.Length == 0));
}

public sealed record Paragraph
{
    public ImmutableArray<Run> Runs { get; init; } = [];
    public TextAlign? Align { get; init; }
    public ListKind? List { get; init; }
    public int Level { get; init; }
    /// <summary>Multiple of the natural line height.</summary>
    public double? LineSpacing { get; init; }
    public double? SpaceBefore { get; init; }
    public double? SpaceAfter { get; init; }

    public string PlainText => string.Concat(Runs.Select(r => r.Text));
}

/// <summary>Text with uniform formatting. A '\n' inside the text is a line break within the paragraph.</summary>
public sealed record Run
{
    public required string Text { get; init; }
    public TextProps Props { get; init; } = TextProps.None;
}

public sealed record Semantics
{
    /// <summary>Open vocabulary; see <see cref="Roles"/> for the well-known values.</summary>
    public string? Role { get; init; }
    public int? Level { get; init; }
    public string? Description { get; init; }
    public ImmutableArray<string> Tags { get; init; } = [];
    public ImmutableArray<Relation> Relations { get; init; } = [];
}

public sealed record Relation(string Type, string Target);

public static class Roles
{
    public static readonly ImmutableArray<string> WellKnown =
        ["title", "subtitle", "body", "caption", "explanation", "code-example"];
}

/// <summary>Base of everything drawn on a slide. The order in the list is the z-order (first = back).</summary>
public abstract record VisualObject
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public required Rect Frame { get; init; }
    /// <summary>Degrees, clockwise, around the centre of the frame.</summary>
    public double Rotation { get; init; }
    public double Opacity { get; init; } = 1;
    /// <summary>Objects with the same value on consecutive slides are the same thing in a transition.</summary>
    public string? Continuity { get; init; }
    public string? Style { get; init; }
    public Semantics? Semantics { get; init; }
    /// <summary>Kept in the document, but neither shown nor exported.</summary>
    public bool Hidden { get; init; }
}

public sealed record TextObject : VisualObject
{
    public RichText Body { get; init; } = RichText.Empty;
    public VerticalAlign VerticalAlign { get; init; }
    /// <summary>Local overrides applied to all the text, under the run properties.</summary>
    public TextProps Props { get; init; } = TextProps.None;
    public Paint Paint { get; init; } = Paint.None;
}

public sealed record ImageObject : VisualObject
{
    public required string Resource { get; init; }
    public Paint Paint { get; init; } = Paint.None;
}

public sealed record ShapeObject : VisualObject
{
    /// <summary>rect, roundRect, ellipse, triangle, diamond; unknown values are kept and drawn as rect.</summary>
    public string Geometry { get; init; } = "rect";
    public Paint Paint { get; init; } = Paint.None;
}

/// <summary>
/// A copy of a slide, usually of another document, shown as one object: it is moved and resized as a whole and keeps
/// the proportions of the slide. The copy is self-contained: it has no shared styles, palette colors or animations, and
/// the files it uses are resources of this document. Its ids are its own.
/// </summary>
public sealed record SlideObject : VisualObject
{
    public required Slide Content { get; init; }
    /// <summary>Where the copy comes from, so that it can be taken again.</summary>
    public SlideSource? Source { get; init; }
    public Paint Paint { get; init; } = Paint.None;
}

/// <param name="Document">The name of a document of the documents folder, or the full path of a document.</param>
/// <param name="Slide">The id of the slide in that document.</param>
public sealed record SlideSource(string Document, string Slide);

/// <summary>A segment between two opposite corners of the frame.</summary>
public sealed record LineObject : VisualObject
{
    public bool FlipX { get; init; }
    public bool FlipY { get; init; }
    public string StartCap { get; init; } = "none";
    public string EndCap { get; init; } = "none";
    public Paint Paint { get; init; } = Paint.None;
}

/// <summary>Children use coordinates relative to the group origin.</summary>
public sealed record GroupObject : VisualObject
{
    public ImmutableArray<VisualObject> Children { get; init; } = [];
}

public sealed record CodeObject : VisualObject
{
    public required string Language { get; init; }
    /// <summary>Exactly one of <see cref="Source"/> and <see cref="Resource"/> is set.</summary>
    public string? Source { get; init; }
    public string? Resource { get; init; }
    public string Theme { get; init; } = "light";
    public bool LineNumbers { get; init; }
    /// <summary>Lines to emphasise, for example "2,5-7".</summary>
    public string? Highlight { get; init; }
    public CodeOverflow Overflow { get; init; }
    public TextProps Props { get; init; } = TextProps.None;
    public RunAction? Run { get; init; }
}

/// <summary>An explicit action that runs code. Without a script, the displayed source is what runs.</summary>
public sealed record RunAction
{
    public string? Script { get; init; }
    public string? Output { get; init; }
}
