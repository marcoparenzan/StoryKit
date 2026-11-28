using System.Collections.Immutable;
using StoryPoint.Geometry;
using StoryPoint.Model;

namespace StoryPoint.Rendering;

/// <summary>The display list: what to draw, independent of the output. Coordinates are those of the parent group.</summary>
public abstract record Node;

public sealed record Stroke(string Color, double Width, DashStyle Dash);

/// <param name="Id">The object this group draws, for hit testing; null for decorations.</param>
public sealed record GroupNode(ImmutableArray<Node> Children) : Node
{
    public string? Id { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Rotation { get; init; }
    /// <summary>Centre of the rotation, relative to (X, Y).</summary>
    public Vec Pivot { get; init; }
    public double Opacity { get; init; } = 1;
    public double Scale { get; init; } = 1;
    /// <summary>Children are cut to this rectangle (relative to X, Y).</summary>
    public Rect? Clip { get; init; }
    public double ClipRadius { get; init; }
}

public sealed record RectNode(Rect Frame, string? Fill, Stroke? Stroke, double Radius = 0) : Node;
public sealed record EllipseNode(Rect Frame, string? Fill, Stroke? Stroke) : Node;
public sealed record PolygonNode(ImmutableArray<Vec> Points, string? Fill, Stroke? Stroke) : Node;
public sealed record LineNode(Vec From, Vec To, Stroke Stroke) : Node;
public sealed record ImageNode(Rect Frame, string ResourceId) : Node;
/// <summary>An invisible area that makes an object clickable.</summary>
public sealed record HitNode(Rect Frame) : Node;
public sealed record TextNode(string Text, double X, double Baseline, double Width, string Family, double Size, bool Bold, bool Italic, string Color) : Node;

public sealed record SlideRender(Size Size, ImmutableArray<Node> Background, ImmutableArray<GroupNode> Objects);

/// <summary>A coloured stretch of a line of code.</summary>
public readonly record struct CodeSpan(int Start, int Length, string Color);

public interface ICodeHighlighter
{
    /// <summary>One list of spans per line; characters not covered use the text color.</summary>
    IReadOnlyList<IReadOnlyList<CodeSpan>> Highlight(IReadOnlyList<string> lines, string language, bool dark);
}

public sealed class PlainHighlighter : ICodeHighlighter
{
    public IReadOnlyList<IReadOnlyList<CodeSpan>> Highlight(IReadOnlyList<string> lines, string language, bool dark) =>
        [.. lines.Select(_ => (IReadOnlyList<CodeSpan>)[])];
}
