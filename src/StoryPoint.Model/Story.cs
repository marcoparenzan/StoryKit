using System.Collections.Immutable;

namespace StoryPoint.Model;

// The document is an immutable value: a change produces a new Story that shares the unchanged parts.

public sealed record Story
{
    public required string Id { get; init; }
    public Metadata Metadata { get; init; } = new();
    public ImmutableArray<Resource> Resources { get; init; } = [];
    public Styles Styles { get; init; } = new();
    public ImmutableArray<Rule> Rules { get; init; } = [];
    public ImmutableArray<Script> Scripts { get; init; } = [];
    public Presentation Presentation { get; init; } = new();
    public PageLayout Layout { get; init; } = new();
    public ImmutableArray<Section> Sections { get; init; } = [];

    /// <summary>Slides in presentation and reading order.</summary>
    public IEnumerable<Slide> Slides => Sections.SelectMany(s => s.Slides);
}

public sealed record Metadata
{
    public string Title { get; init; } = "Untitled";
    public Size DefaultSlideSize { get; init; } = SlidePresets.Landscape;
}

public sealed record Resource
{
    public required string Id { get; init; }
    public required ResourceKind Kind { get; init; }
    /// <summary>Path inside the package, relative, with '/'.</summary>
    public required string Path { get; init; }
    public required string MediaType { get; init; }
    public required string Sha256 { get; init; }
}

public sealed record Styles
{
    public ImmutableArray<NamedColor> Colors { get; init; } = [];
    public ImmutableArray<TextStyle> Text { get; init; } = [];
    public ImmutableArray<ShapeStyle> Shapes { get; init; } = [];
    public ImmutableArray<ShapeStyle> SlideBorders { get; init; } = [];
}

public sealed record NamedColor(string Id, string Value);
public sealed record TextStyle(string Id, TextProps Props);
public sealed record ShapeStyle(string Id, Paint Paint);

/// <summary>Text properties. A null value is inherited.</summary>
public sealed record TextProps
{
    public string? Font { get; init; }
    public double? Size { get; init; }
    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public bool? Underline { get; init; }
    public string? Color { get; init; }

    public static TextProps None { get; } = new();

    /// <summary>Values set in <paramref name="over"/> win.</summary>
    public TextProps With(TextProps over) => new()
    {
        Font = over.Font ?? Font, Size = over.Size ?? Size, Bold = over.Bold ?? Bold,
        Italic = over.Italic ?? Italic, Underline = over.Underline ?? Underline, Color = over.Color ?? Color,
    };
}

/// <summary>Fill and border. A null value is inherited.</summary>
public sealed record Paint
{
    public string? Fill { get; init; }
    public string? Stroke { get; init; }
    public double? StrokeWidth { get; init; }
    public DashStyle? Dash { get; init; }
    public double? CornerRadius { get; init; }

    public static Paint None { get; } = new();

    public Paint With(Paint over) => new()
    {
        Fill = over.Fill ?? Fill, Stroke = over.Stroke ?? Stroke, StrokeWidth = over.StrokeWidth ?? StrokeWidth,
        Dash = over.Dash ?? Dash, CornerRadius = over.CornerRadius ?? CornerRadius,
    };
}

public sealed record Rule
{
    public required string Id { get; init; }
    public RuleScope Scope { get; init; }
    /// <summary>Section or slide id when the scope is not the document.</summary>
    public string? Target { get; init; }
    public bool Enabled { get; init; } = true;
    public string? Prompt { get; init; }
    public string? Script { get; init; }
    public string? WhenSlideHasRole { get; init; }
    public ImmutableArray<RulePlacement> Apply { get; init; } = [];
}

/// <summary>Where objects with a role go, as fractions of the slide.</summary>
public sealed record RulePlacement
{
    public required string Role { get; init; }
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }
    public string? Style { get; init; }
}

public sealed record Script
{
    public required string Id { get; init; }
    public required string Language { get; init; }
    public string? Source { get; init; }
    public string? Resource { get; init; }
}

public sealed record Presentation
{
    public string Background { get; init; } = "#000000";
    public string? BackgroundImage { get; init; }
}

/// <summary>Page composition. All lengths are points.</summary>
public sealed record PageLayout
{
    public PageSetup Page { get; init; } = new();
    public LayoutMode Mode { get; init; } = LayoutMode.Flow;
    public int Rows { get; init; } = 3;
    public int Columns { get; init; } = 2;
    public double DefaultSlideWidth { get; init; } = 255;
    public TextAlign AlignX { get; init; } = TextAlign.Left;
    public VerticalAlign AlignY { get; init; } = VerticalAlign.Top;
    public ImmutableArray<Placement> Placements { get; init; } = [];
}

public sealed record PageSetup
{
    public PageFormat Format { get; init; } = PageFormat.A4;
    /// <summary>Already oriented.</summary>
    public Size Size { get; init; } = new(595.276, 841.89);
    public double MarginTop { get; init; } = 36;
    public double MarginRight { get; init; } = 36;
    public double MarginBottom { get; init; } = 36;
    public double MarginLeft { get; init; } = 36;
    public double GapX { get; init; } = 12;
    public double GapY { get; init; } = 12;
    public string Background { get; init; } = "#FFFFFF";
}

/// <summary>Size and break of one slide on the page; the height follows the slide aspect.</summary>
public sealed record Placement
{
    public required string Slide { get; init; }
    public double? Width { get; init; }
    public BreakKind BreakBefore { get; init; }
}

public sealed record Section
{
    public required string Id { get; init; }
    public string Name { get; init; } = "Section";
    public bool Collapsed { get; init; }
    public BreakKind BreakBefore { get; init; }
    public ImmutableArray<Slide> Slides { get; init; } = [];
}

public sealed record Slide
{
    public required string Id { get; init; }
    public string Title { get; init; } = "";
    public Size Size { get; init; } = SlidePresets.Landscape;
    public RichText? Description { get; init; }
    public RichText? Notes { get; init; }
    public SlideBackground? Background { get; init; }
    public SlideBorder? Border { get; init; }
    public ImmutableArray<VisualObject> Objects { get; init; } = [];
    public Transition? Transition { get; init; }
    public ImmutableArray<AnimationSequence> Timeline { get; init; } = [];
    /// <summary>initial, final or step:N@Tms: the state used by static outputs.</summary>
    public string StaticState { get; init; } = "final";
}

public sealed record SlideBackground
{
    public string? Color { get; init; }
    public string? Image { get; init; }
}

public sealed record SlideBorder
{
    public string? Style { get; init; }
    public Paint Paint { get; init; } = Paint.None;
}

public sealed record Transition
{
    public required string Kind { get; init; }
    public double DurationMs { get; init; }
    public string Easing { get; init; } = "linear";
}

/// <summary>Steps run one after another; the animations of a step run in parallel.</summary>
public sealed record AnimationSequence
{
    public required string Id { get; init; }
    public SequenceTrigger Trigger { get; init; }
    public ImmutableArray<AnimationStep> Steps { get; init; } = [];
}

public sealed record AnimationStep
{
    public ImmutableArray<Animate> Animations { get; init; } = [];
}

public sealed record Animate
{
    public required string Target { get; init; }
    public AnimatedProperty Property { get; init; }
    public double DurationMs { get; init; }
    public double DelayMs { get; init; }
    public string Easing { get; init; } = "linear";
    public ImmutableArray<Keyframe> Keys { get; init; } = [];
}

public readonly record struct Keyframe(double At, double Value);
