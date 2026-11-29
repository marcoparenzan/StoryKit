using StoryPoint.Layout;
using StoryPoint.Model;

namespace StoryPoint.AI;

/// <summary>Compact descriptions of the document for the model. Long texts are cut.</summary>
internal static class Views
{
    private static string? Cut(string? text, int length) =>
        text is null || text.Length <= length ? text : text[..length] + "…";

    private static double R(double value) => Math.Round(value, 2);
    private static double Mm(double points) => Math.Round(points / PageSizes.PointsPerMillimetre, 1);
    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    public static object Overview(Story story) => new
    {
        title = story.Metadata.Title,
        defaultSlideSize = new[] { story.Metadata.DefaultSlideSize.Width, story.Metadata.DefaultSlideSize.Height },
        sections = story.Sections.Select(s => new
        {
            id = s.Id,
            name = s.Name,
            breakBefore = Name(s.BreakBefore),
            slides = s.Slides.Select(x => new
            {
                id = x.Id,
                title = x.Title,
                size = new[] { R(x.Size.Width), R(x.Size.Height) },
                objects = x.Objects.Length,
                hasDescription = x.Description is { IsEmpty: false } ? true : (bool?)null,
                hasNotes = x.Notes is { IsEmpty: false } ? true : (bool?)null,
            }),
        }),
    };

    public static object Slide(Story story, Slide slide) => new
    {
        id = slide.Id,
        title = slide.Title,
        size = new[] { R(slide.Size.Width), R(slide.Size.Height) },
        background = slide.Background?.Color,
        description = Cut(slide.Description?.PlainText, 4000),
        notes = Cut(slide.Notes?.PlainText, 4000),
        border = slide.Border is { } b ? new { style = b.Style, b.Paint.Stroke, b.Paint.StrokeWidth } : null,
        staticState = slide.StaticState,
        transition = slide.Transition is { } tr ? new { tr.Kind, tr.DurationMs } : null,
        animations = slide.Timeline.Length == 0 ? null : slide.Timeline.Select(q => new
        {
            id = q.Id,
            trigger = Name(q.Trigger),
            steps = q.Steps.Select(s => s.Animations.Select(a => new
            {
                target = a.Target, property = Name(a.Property), a.DurationMs, a.DelayMs, a.Easing,
                keys = a.Keys.Select(k => new[] { k.At, k.Value }),
            })),
        }),
        objectsBackToFront = slide.Objects.Select(Object),
    };

    public static object Object(VisualObject o) => new
    {
        id = o.Id,
        type = Rules.ObjectQuery.TypeOf(o),
        name = o.Name,
        continuity = o.Continuity,
        runnable = o is CodeObject { Run: not null } ? true : (bool?)null,
        frame = new[] { R(o.Frame.X), R(o.Frame.Y), R(o.Frame.Width), R(o.Frame.Height) },
        rotation = o.Rotation == 0 ? null : (double?)R(o.Rotation),
        opacity = o.Opacity == 1 ? null : (double?)R(o.Opacity),
        style = o.Style,
        role = o.Semantics?.Role,
        meaning = Cut(o.Semantics?.Description, 300),
        tags = o.Semantics is { Tags.IsEmpty: false } t ? t.Tags : (object?)null,
        relations = o.Semantics is { Relations.IsEmpty: false } r ? r.Relations.Select(x => new { x.Type, x.Target }) : null,
        text = o is TextObject text ? Cut(text.Body.PlainText, 1500) : null,
        format = o switch
        {
            TextObject x => Format(x.Props.With(x.Body.Paragraphs.FirstOrDefault()?.Runs.FirstOrDefault()?.Props ?? TextProps.None)),
            CodeObject c => Format(c.Props),
            _ => null,
        },
        align = o is TextObject a ? a.Body.Paragraphs.FirstOrDefault()?.Align?.ToString().ToLowerInvariant() : null,
        language = (o as CodeObject)?.Language,
        code = o is CodeObject code ? Cut(code.Source ?? "(kept in a file of the document)", 3000) : null,
        geometry = (o as ShapeObject)?.Geometry,
        paint = o switch
        {
            ShapeObject s => Paint(s.Paint), LineObject l => Paint(l.Paint), TextObject x => Paint(x.Paint),
            SlideObject s => Paint(s.Paint), _ => null,
        },
        children = o is GroupObject group ? group.Children.Select(Object) : null,
        hidden = o.Hidden ? true : (bool?)null,
        copiedSlide = o is SlideObject copy
            ? new
            {
                title = copy.Content.Title,
                size = new[] { R(copy.Content.Size.Width), R(copy.Content.Size.Height) },
                description = Cut(copy.Content.Description?.PlainText, 1500),
                words = Cut(Rules.ObjectQuery.ContentOf(copy), 1500),
                // The name of the file only: where the person keeps documents is not the model's business.
                from = copy.Source is { } source ? Path.GetFileName(source.Document) : null,
            }
            : null,
    };

    private static object? Format(TextProps p) =>
        p == TextProps.None ? null : new { p.Font, p.Size, p.Bold, p.Italic, p.Color };

    private static object? Paint(Paint p) =>
        p == Model.Paint.None ? null : new { p.Fill, p.Stroke, p.StrokeWidth };

    public static object Styles(Story story, IEnumerable<string> fonts) => new
    {
        fonts,
        palette = story.Styles.Colors.Select(c => new { reference = Colors.PalettePrefix + c.Id, c.Value }),
        textStyles = story.Styles.Text.Select(s => new { s.Id, s.Props.Font, s.Props.Size, s.Props.Bold, s.Props.Italic, s.Props.Color }),
        shapeStyles = story.Styles.Shapes.Select(s => new { s.Id, s.Paint.Fill, s.Paint.Stroke, s.Paint.StrokeWidth }),
        slideBorderStyles = story.Styles.SlideBorders.Select(s => new { s.Id, s.Paint.Stroke, s.Paint.StrokeWidth }),
        scripts = story.Scripts.Select(s => new { s.Id, s.Language, source = Cut(s.Source ?? "(kept in a file of the document)", 3000) }),
        rules = story.Rules.Select(r => new
        {
            r.Id, scope = Name(r.Scope), r.Target, r.Enabled, instruction = r.Prompt, r.WhenSlideHasRole,
            placements = r.Apply.Select(a => new { a.Role, a.X, a.Y, a.Width, a.Height, a.Style }),
        }),
    };

    public static object Page(Story story)
    {
        var layout = story.Layout;
        var page = layout.Page;
        var composed = PageLayoutEngine.Layout(story);
        return new
        {
            format = page.Format.ToString(),
            widthMm = Mm(page.Size.Width),
            heightMm = Mm(page.Size.Height),
            marginsMm = new { top = Mm(page.MarginTop), right = Mm(page.MarginRight), bottom = Mm(page.MarginBottom), left = Mm(page.MarginLeft) },
            gapMm = new { x = Mm(page.GapX), y = Mm(page.GapY) },
            mode = Name(layout.Mode),
            rows = layout.Mode == LayoutMode.Grid ? layout.Rows : (int?)null,
            columns = layout.Mode == LayoutMode.Grid ? layout.Columns : (int?)null,
            defaultSlideWidthMm = Mm(layout.DefaultSlideWidth),
            placements = layout.Placements.Select(p => new { slideId = p.Slide, widthMm = p.Width is { } w ? Mm(w) : (double?)null, breakBefore = Name(p.BreakBefore) }),
            pages = composed.Pages.Select(p => p.Slides.Select(s => s.SlideId)),
            warnings = composed.Warnings.Select(w => w.Message),
        };
    }
}
