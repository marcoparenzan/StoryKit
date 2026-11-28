using System.Collections.Immutable;
using StoryPoint.Model;
using StoryPoint.Text;

namespace StoryPoint.Rendering;

/// <summary>Effective formatting: defaults, then the shared style, then the local values.</summary>
public sealed class StyleResolver(Styles styles)
{
    public string? Color(string? value)
    {
        if (value is null || !value.StartsWith(Colors.PalettePrefix, StringComparison.Ordinal)) return value;
        var id = value[Colors.PalettePrefix.Length..];
        return styles.Colors.FirstOrDefault(c => c.Id == id)?.Value;
    }

    public Paint Paint(VisualObject o, Paint local) => (styles.ShapeStyle(o.Style)?.Paint ?? Model.Paint.None).With(local);

    public Stroke? Stroke(Paint paint)
    {
        var color = Color(paint.Stroke);
        var width = paint.StrokeWidth ?? 1;
        return color is null || width <= 0 ? null : new Stroke(color, width, paint.Dash ?? DashStyle.Solid);
    }

    public TextProps TextProps(VisualObject o, TextProps local) => (styles.TextStyle(o.Style)?.Props ?? Model.TextProps.None).With(local);

    public GlyphStyle Glyphs(TextProps p, string font, double size, string color) => new(
        p.Font ?? font, p.Size ?? size, p.Bold ?? false, p.Italic ?? false, p.Underline ?? false, Color(p.Color) ?? color);

    public GlyphStyle Glyphs(TextObject o, TextProps run) =>
        Glyphs(TextProps(o, o.Props).With(run), TextDefaults.Font, TextDefaults.Size, TextDefaults.Color);

    public ImmutableArray<StyledParagraph> Paragraphs(TextObject o) =>
    [
        .. o.Body.Paragraphs.Select(p => new StyledParagraph(
            [.. p.Runs.Select(r => new StyledRun(r.Text, Glyphs(o, r.Props)))],
            Glyphs(o, p.Runs.Length > 0 ? p.Runs[^1].Props : Model.TextProps.None))
        {
            Align = p.Align ?? TextAlign.Left,
            List = p.List ?? ListKind.None,
            Level = p.Level,
            LineSpacing = p.LineSpacing ?? 1,
            SpaceBefore = p.SpaceBefore ?? 0,
            SpaceAfter = p.SpaceAfter ?? 0,
        }),
    ];
}
