using System.Globalization;
using System.Text;
using StoryPoint.Geometry;
using StoryPoint.Model;

namespace StoryPoint.Rendering;

/// <summary>
/// Writes display lists as SVG. Everything that comes from a document is escaped, because the result is inserted into
/// a web page.
/// </summary>
/// <param name="scope">Makes element ids unique when the same slide is drawn more than once in a page.</param>
public sealed class SvgWriter(Func<string, string?> imageUrl, string scope)
{
    private readonly StringBuilder svg = new();
    private int clips;

    public static string FontFamily(string family) => "SP " + family;

    /// <summary>A complete, standalone <c>svg</c> element.</summary>
    public string Document(SlideRender slide)
    {
        svg.Clear();
        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ").Append(N(slide.Size.Width)).Append(' ').Append(N(slide.Size.Height)).Append("\">");
        foreach (var node in slide.Background) Write(node);
        foreach (var node in slide.Objects) Write(node);
        svg.Append("</svg>");
        return svg.ToString();
    }

    /// <summary>The markup of some nodes, to be placed inside an existing <c>svg</c> element.</summary>
    public string Fragment(params IEnumerable<Node> nodes)
    {
        svg.Clear();
        foreach (var node in nodes) Write(node);
        return svg.ToString();
    }

    private void Write(Node node)
    {
        switch (node)
        {
            case GroupNode g: Group(g); break;
            case RectNode r:
                Rect("<rect", r.Frame, r.Radius);
                Style(r.Fill, r.Stroke);
                svg.Append("/>");
                break;
            case HitNode h:
                Rect("<rect", h.Frame, 0);
                svg.Append(" fill=\"transparent\"/>");
                break;
            case EllipseNode e:
                svg.Append("<ellipse");
                Number("cx", e.Frame.CenterX); Number("cy", e.Frame.CenterY); Number("rx", e.Frame.Width / 2); Number("ry", e.Frame.Height / 2);
                Style(e.Fill, e.Stroke);
                svg.Append("/>");
                break;
            case PolygonNode p:
                svg.Append("<polygon points=\"").AppendJoin(' ', p.Points.Select(v => N(v.X) + "," + N(v.Y))).Append('"');
                Style(p.Fill, p.Stroke);
                svg.Append("/>");
                break;
            case LineNode l:
                svg.Append("<line");
                Number("x1", l.From.X); Number("y1", l.From.Y); Number("x2", l.To.X); Number("y2", l.To.Y);
                Style(null, l.Stroke);
                svg.Append("/>");
                break;
            case ImageNode i:
                if (imageUrl(i.ResourceId) is not { } url) break;
                Rect("<image", i.Frame, 0);
                Attribute("href", url);
                svg.Append(" preserveAspectRatio=\"none\"/>");
                break;
            case TextNode t:
                svg.Append("<text");
                Number("x", t.X); Number("y", t.Baseline); Number("font-size", t.Size); Number("textLength", t.Width);
                svg.Append(" lengthAdjust=\"spacingAndGlyphs\" xml:space=\"preserve\" style=\"white-space:pre\"");
                Attribute("font-family", "'" + FontFamily(t.Family) + "'");
                if (t.Bold) svg.Append(" font-weight=\"bold\"");
                if (t.Italic) svg.Append(" font-style=\"italic\"");
                Attribute("fill", t.Color);
                svg.Append('>');
                Escape(t.Text);
                svg.Append("</text>");
                break;
        }
    }

    private void Group(GroupNode g)
    {
        svg.Append("<g");
        if (g.Id is not null) Attribute("data-id", g.Id);
        var transform = new StringBuilder();
        if (g.X != 0 || g.Y != 0) transform.Append("translate(").Append(N(g.X)).Append(' ').Append(N(g.Y)).Append(')');
        if (g.Rotation != 0) transform.Append(" rotate(").Append(N(g.Rotation)).Append(' ').Append(N(g.Pivot.X)).Append(' ').Append(N(g.Pivot.Y)).Append(')');
        // Scale factors are small numbers: they need more digits than coordinates.
        if (g.Scale != 1) transform.Append(" scale(").Append(g.Scale.ToString("0.########", CultureInfo.InvariantCulture)).Append(')');
        if (transform.Length > 0) Attribute("transform", transform.ToString().Trim());
        if (g.Opacity < 1) Number("opacity", g.Opacity);
        svg.Append('>');
        if (g.Clip is { } clip)
        {
            var id = $"{scope}-{g.GetHashCode():x}-{clips++}";
            svg.Append("<clipPath");
            Attribute("id", id);
            svg.Append('>');
            Rect("<rect", clip, g.ClipRadius);
            svg.Append("/></clipPath><g");
            Attribute("clip-path", $"url(#{id})");
            svg.Append('>');
        }
        foreach (var child in g.Children) Write(child);
        if (g.Clip is not null) svg.Append("</g>");
        svg.Append("</g>");
    }

    private void Rect(string element, Rect r, double radius)
    {
        svg.Append(element);
        Number("x", r.X); Number("y", r.Y); Number("width", r.Width); Number("height", r.Height);
        if (radius > 0) Number("rx", radius);
    }

    private void Style(string? fill, Stroke? stroke)
    {
        Attribute("fill", fill ?? "none");
        if (stroke is null) return;
        Attribute("stroke", stroke.Color);
        Number("stroke-width", stroke.Width);
        if (stroke.Dash == DashStyle.Dashed) Attribute("stroke-dasharray", $"{N(stroke.Width * 4)} {N(stroke.Width * 2)}");
        if (stroke.Dash == DashStyle.Dotted) Attribute("stroke-dasharray", $"{N(stroke.Width)} {N(stroke.Width * 1.5)}");
    }

    private void Number(string name, double value) => svg.Append(' ').Append(name).Append("=\"").Append(N(value)).Append('"');

    private void Attribute(string name, string value)
    {
        svg.Append(' ').Append(name).Append("=\"");
        Escape(value);
        svg.Append('"');
    }

    private void Escape(string value)
    {
        foreach (var c in value)
            _ = c switch
            {
                '&' => svg.Append("&amp;"),
                '<' => svg.Append("&lt;"),
                '>' => svg.Append("&gt;"),
                '"' => svg.Append("&quot;"),
                '\'' => svg.Append("&#39;"),
                _ => svg.Append(c),
            };
    }

    private static string N(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);
}
