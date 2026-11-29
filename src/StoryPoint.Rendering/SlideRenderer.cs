using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using StoryPoint.Geometry;
using StoryPoint.Model;
using StoryPoint.Text;

namespace StoryPoint.Rendering;

/// <summary>
/// Turns a slide into a display list. Editing decorations (handles, guides, warnings) are not part of it, so they can
/// never appear in a presentation or an export.
/// </summary>
public sealed class SlideRenderer(FontLibrary fonts, ICodeHighlighter highlighter)
{
    /// <summary>Space between the edge of a text box and its text.</summary>
    public const double TextPadding = 4;
    private const double CodePadding = 10;

    private readonly TextLayoutEngine text = new(fonts);

    /// <summary>Rendered objects are reused while the object, the styles and the resources are the same values.</summary>
    private readonly ConditionalWeakTable<VisualObject, Cached> cache = new();
    private sealed record Cached(Styles Styles, ImmutableArray<Resource> Resources, GroupNode Node);

    /// <param name="content">Gives the bytes of a resource, for code stored in a file.</param>
    public SlideRender Render(Story story, Slide slide, Func<string, ImmutableArray<byte>?> content)
    {
        var styles = new StyleResolver(story.Styles);
        var area = new Rect(0, 0, slide.Size.Width, slide.Size.Height);
        var background = ImmutableArray.CreateBuilder<Node>();
        background.Add(new RectNode(area, styles.Color(slide.Background?.Color) ?? "#FFFFFF", null));
        if (slide.Background?.Image is { } image) background.Add(new ImageNode(area, image));
        return new SlideRender(slide.Size, background.ToImmutable(), [.. slide.Objects.Where(o => !o.Hidden).Select(o => Render(story, styles, o, content))]);
    }

    private GroupNode Render(Story story, StyleResolver styles, VisualObject o, Func<string, ImmutableArray<byte>?> content)
    {
        if (cache.TryGetValue(o, out var cached) && ReferenceEquals(cached.Styles, story.Styles) && cached.Resources == story.Resources)
            return cached.Node;

        var local = new Rect(0, 0, o.Frame.Width, o.Frame.Height);
        var children = o switch
        {
            TextObject t => Text(styles, t, local),
            ShapeObject s => [new HitNode(local), Shape(styles, s, local)],
            LineObject l => Line(styles, l, local),
            ImageObject i => Image(styles, i, local),
            CodeObject c => Code(styles, c, local, content),
            GroupObject g => [.. g.Children.Where(child => !child.Hidden).Select(child => Render(story, styles, child, content))],
            SlideObject s => Copy(story, styles, s, local, content),
            _ => [],
        };
        var node = new GroupNode(children)
        {
            Id = o.Id, X = o.Frame.X, Y = o.Frame.Y, Rotation = o.Rotation, Opacity = o.Opacity,
            Pivot = new Vec(o.Frame.Width / 2, o.Frame.Height / 2),
        };
        cache.AddOrUpdate(o, new Cached(story.Styles, story.Resources, node));
        return node;
    }

    /// <summary>A copied slide uses no styles of the document it is copied into.</summary>
    private static readonly Styles NoStyles = new();

    /// <summary>The copy drawn like any slide, fitted into the frame, with the border of the object around it.</summary>
    private ImmutableArray<Node> Copy(Story story, StyleResolver styles, SlideObject o, Rect r, Func<string, ImmutableArray<byte>?> content)
    {
        var size = o.Content.Size;
        var scale = Math.Min(r.Width / size.Width, r.Height / size.Height);
        if (!(scale > 0)) return [new HitNode(r)];
        var surface = new Rect((r.Width - size.Width * scale) / 2, (r.Height - size.Height * scale) / 2, size.Width * scale, size.Height * scale);
        var paint = styles.Paint(o, o.Paint);
        var radius = paint.CornerRadius ?? 0;

        var drawn = Render(story with { Styles = NoStyles }, o.Content, content);
        var nodes = ImmutableArray.CreateBuilder<Node>();
        nodes.Add(new HitNode(r));
        // Nothing of the copy goes beyond its surface, and none of its parts can be picked on its own.
        nodes.Add(new GroupNode([new GroupNode([.. drawn.Background, .. drawn.Objects.Select(Anonymous)]) { Scale = scale }])
        {
            X = surface.X, Y = surface.Y, Clip = new Rect(0, 0, surface.Width, surface.Height), ClipRadius = radius,
        });
        if (styles.Stroke(paint) is { } stroke) nodes.Add(new RectNode(surface, null, stroke, radius));
        return nodes.ToImmutable();
    }

    private static GroupNode Anonymous(GroupNode group) => group with
    {
        Id = null, Children = [.. group.Children.Select(child => child is GroupNode inner ? Anonymous(inner) : child)],
    };

    /// <summary>The laid-out text of a box, in box coordinates without the padding.</summary>
    public LaidText LayoutText(Styles styles, TextObject t) => text.Layout(
        new StyleResolver(styles).Paragraphs(t),
        Math.Max(t.Frame.Width - 2 * TextPadding, 1), Math.Max(t.Frame.Height - 2 * TextPadding, 0), t.VerticalAlign);

    private ImmutableArray<Node> Text(StyleResolver styles, TextObject t, Rect local)
    {
        var nodes = ImmutableArray.CreateBuilder<Node>();
        nodes.Add(new HitNode(local));
        // A text style is not a shape style, so only the local paint draws a box behind the text.
        var paint = t.Paint;
        if (paint.Fill is not null || paint.Stroke is not null)
            nodes.Add(new RectNode(local, styles.Color(paint.Fill), styles.Stroke(paint), paint.CornerRadius ?? 0));
        var laid = text.Layout(styles.Paragraphs(t), Math.Max(local.Width - 2 * TextPadding, 1), Math.Max(local.Height - 2 * TextPadding, 0), t.VerticalAlign);
        foreach (var line in laid.Lines)
            foreach (var f in line.Fragments)
                Add(nodes, f, TextPadding, TextPadding + line.Baseline);
        return nodes.ToImmutable();
    }

    private static void Add(ImmutableArray<Node>.Builder nodes, Fragment f, double left, double baseline)
    {
        nodes.Add(new TextNode(f.Text, left + f.X, baseline, f.Width, f.Face.Family, f.Style.Size, f.Face.Bold, f.Face.Italic, f.Style.Color));
        if (f.Style.Underline)
        {
            var thickness = f.Style.Size / 16;
            nodes.Add(new RectNode(new Rect(left + f.X, baseline + thickness * 1.5, f.Width, thickness), f.Style.Color, null));
        }
    }

    private static Node Shape(StyleResolver styles, ShapeObject s, Rect r)
    {
        var paint = styles.Paint(s, s.Paint);
        var (fill, stroke) = (styles.Color(paint.Fill), styles.Stroke(paint));
        return s.Geometry switch
        {
            "ellipse" => new EllipseNode(r, fill, stroke),
            "triangle" => new PolygonNode([new(r.CenterX, r.Y), new(r.Right, r.Bottom), new(r.X, r.Bottom)], fill, stroke),
            "diamond" => new PolygonNode([new(r.CenterX, r.Y), new(r.Right, r.CenterY), new(r.CenterX, r.Bottom), new(r.X, r.CenterY)], fill, stroke),
            "roundRect" => new RectNode(r, fill, stroke, paint.CornerRadius ?? Math.Min(r.Width, r.Height) / 8),
            _ => new RectNode(r, fill, stroke, paint.CornerRadius ?? 0),
        };
    }

    private static ImmutableArray<Node> Line(StyleResolver styles, LineObject l, Rect r)
    {
        var paint = styles.Paint(l, l.Paint);
        var stroke = styles.Stroke(paint) ?? new Stroke(TextDefaults.Color, 1, DashStyle.Solid);
        var from = new Vec(l.FlipX ? r.Right : r.X, l.FlipY ? r.Bottom : r.Y);
        var to = new Vec(l.FlipX ? r.X : r.Right, l.FlipY ? r.Y : r.Bottom);
        var nodes = ImmutableArray.CreateBuilder<Node>();
        // A wide invisible band makes thin lines easy to click.
        nodes.Add(new LineNode(from, to, new Stroke("transparent", Math.Max(stroke.Width, 14), DashStyle.Solid)));

        var length = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
        var direction = length > 0 ? new Vec((to.X - from.X) / length, (to.Y - from.Y) / length) : new Vec(1, 0);
        var head = Math.Min(stroke.Width * 4, length / 2);
        var (start, end) = (from, to);
        var caps = new List<Node>();

        void Cap(string kind, Vec tip, Vec back)
        {
            var side = new Vec(-back.Y, back.X);
            var basePoint = tip + new Vec(back.X * head, back.Y * head);
            if (kind == "arrow")
                caps.Add(new PolygonNode(
                    [tip, basePoint + new Vec(side.X * head / 2, side.Y * head / 2), basePoint - new Vec(side.X * head / 2, side.Y * head / 2)],
                    stroke.Color, null));
            else if (kind == "dot")
                caps.Add(new EllipseNode(new Rect(tip.X - head / 2, tip.Y - head / 2, head, head), stroke.Color, null));
        }

        var inward = new Vec(-direction.X, -direction.Y);
        if (l.EndCap == "arrow") end = to + new Vec(inward.X * head * 0.9, inward.Y * head * 0.9);
        if (l.StartCap == "arrow") start = from + new Vec(direction.X * head * 0.9, direction.Y * head * 0.9);
        Cap(l.EndCap, to, inward);
        Cap(l.StartCap, from, direction);
        nodes.Add(new LineNode(start, end, stroke));
        nodes.AddRange(caps);
        return nodes.ToImmutable();
    }

    private static ImmutableArray<Node> Image(StyleResolver styles, ImageObject i, Rect r)
    {
        var paint = styles.Paint(i, i.Paint);
        var radius = paint.CornerRadius ?? 0;
        var image = new ImageNode(r, i.Resource);
        var nodes = ImmutableArray.CreateBuilder<Node>();
        nodes.Add(new HitNode(r));
        nodes.Add(radius > 0 ? new GroupNode([image]) { Clip = r, ClipRadius = radius } : image);
        if (styles.Stroke(paint) is { } stroke) nodes.Add(new RectNode(r, null, stroke, radius));
        return nodes.ToImmutable();
    }

    private ImmutableArray<Node> Code(StyleResolver styles, CodeObject c, Rect r, Func<string, ImmutableArray<byte>?> content)
    {
        var source = c.Source
            ?? (c.Resource is not null && content(c.Resource) is { } bytes ? Encoding.UTF8.GetString(bytes.AsSpan()) : "");
        var lines = source.ReplaceLineEndings("\n").TrimEnd('\n').Replace("\t", "    ").Split('\n');
        var dark = c.Theme == "dark";
        var (background, ink, faint, mark) = dark
            ? ("#1E1E1E", "#D4D4D4", "#858585", "#3A3D1F")
            : ("#F5F7F9", "#1B1F24", "#8A94A0", "#FFF3BF");

        var props = styles.TextProps(c, c.Props);
        var glyphs = styles.Glyphs(props, TextDefaults.CodeFont, TextDefaults.CodeSize, ink);
        var face = fonts.Face(glyphs.Family, glyphs.Bold, glyphs.Italic);
        var size = glyphs.Size;
        var digits = c.LineNumbers ? lines.Length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length : 0;
        double LineHeight() => (face.Ascent + face.Descent + face.LineGap) * size * 1.1;
        double Gutter() => digits == 0 ? 0 : face.Measure(new string('0', digits + 1), size);

        if (c.Overflow == CodeOverflow.Shrink)
        {
            var widest = lines.Max(line => face.Measure(line, 1));
            var byWidth = (r.Width - 2 * CodePadding) / (widest + (digits == 0 ? 0 : face.Measure(new string('0', digits + 1), 1)));
            var byHeight = (r.Height - 2 * CodePadding) / (lines.Length * LineHeight() / size);
            size = Math.Max(Math.Min(size, Math.Min(byWidth, byHeight)), 1);
        }

        var marked = Lines(c.Highlight);
        var spans = highlighter.Highlight(lines, c.Language, dark);
        var nodes = ImmutableArray.CreateBuilder<Node>();
        var body = ImmutableArray.CreateBuilder<Node>();
        nodes.Add(new HitNode(r));
        nodes.Add(new RectNode(r, background, null, 6));

        var left = CodePadding + Gutter();
        var charWidth = face.Measure("0", size);
        var columns = c.Overflow == CodeOverflow.Wrap ? Math.Max((int)((r.Width - left - CodePadding) / charWidth), 1) : int.MaxValue;
        var y = CodePadding;
        for (var n = 0; n < lines.Length && y < r.Height; n++)
        {
            var line = lines[n];
            var offset = 0;
            do
            {
                var length = Math.Min(columns, line.Length - offset);
                if (length > 0 && offset + length < line.Length && char.IsHighSurrogate(line[offset + length - 1])) length = Math.Max(length - 1, 1);
                var baseline = y + (LineHeight() - (face.Ascent + face.Descent) * size) / 2 + face.Ascent * size;
                if (marked.Contains(n + 1)) body.Add(new RectNode(new Rect(0, y, r.Width, LineHeight()), mark, null));
                if (digits > 0 && offset == 0)
                {
                    var number = (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits);
                    body.Add(new TextNode(number, CodePadding, baseline, face.Measure(number, size), face.Family, size, false, false, faint));
                }
                var x = left;
                foreach (var (start, count, color) in Segments(spans[n], offset, offset + length, ink))
                {
                    var part = line.Substring(start, count);
                    var width = face.Measure(part, size);
                    if (!string.IsNullOrWhiteSpace(part))
                        body.Add(new TextNode(part, x, baseline, width, face.Family, size, face.Bold, face.Italic, color));
                    x += width;
                }
                offset += length;
                y += LineHeight();
            }
            while (offset < line.Length && y < r.Height);
        }
        nodes.Add(new GroupNode(body.ToImmutable()) { Clip = r, ClipRadius = 6 });
        return nodes.ToImmutable();
    }

    /// <summary>The pieces of [from, to) with their color, filling the gaps between highlighted spans.</summary>
    private static IEnumerable<(int Start, int Count, string Color)> Segments(IReadOnlyList<CodeSpan> spans, int from, int to, string ink)
    {
        var position = from;
        foreach (var span in spans)
        {
            var start = Math.Max(span.Start, position);
            var end = Math.Min(span.Start + span.Length, to);
            if (end <= start) continue;
            if (start > position) yield return (position, start - position, ink);
            yield return (start, end - start, span.Color);
            position = end;
        }
        if (position < to) yield return (position, to - position, ink);
    }

    /// <summary>The line numbers in a list such as "2,5-7".</summary>
    public static IReadOnlySet<int> Lines(string? highlight)
    {
        var result = new HashSet<int>();
        foreach (var part in highlight?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [])
        {
            var bounds = part.Split('-');
            if (!int.TryParse(bounds[0], out var first) || !int.TryParse(bounds[^1], out var last)) continue;
            for (var n = first; n <= Math.Min(last, first + 10_000); n++) result.Add(n);
        }
        return result;
    }
}
