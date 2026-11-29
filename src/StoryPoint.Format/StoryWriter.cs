using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Format;

/// <summary>Document to YAML. Values equal to the default are left out; <see cref="StoryReader"/> applies the same defaults.</summary>
internal static class StoryWriter
{
    public static Map Write(Story story) => new Map()
        .Add("format", StoryYaml.FormatName)
        .Add("formatVersion", StoryYaml.CurrentVersion)
        .Add("id", story.Id)
        .Add("metadata", new Map()
            .Add("title", story.Metadata.Title)
            .Add("defaultSlideSize", Pair(story.Metadata.DefaultSlideSize)))
        .Add("resources", List(story.Resources, r => new Map()
            .Add("id", r.Id).Add("kind", Name(r.Kind)).Add("path", r.Path).Add("mediaType", r.MediaType).Add("sha256", r.Sha256)))
        .Add("styles", new Map()
            .Add("colors", List(story.Styles.Colors, c => new Map(flow: true).Add("id", c.Id).Add("value", c.Value)))
            .Add("text", List(story.Styles.Text, s => Props(new Map().Add("id", s.Id), s.Props)))
            .Add("shapes", List(story.Styles.Shapes, s => PaintInto(new Map().Add("id", s.Id), s.Paint)))
            .Add("slideBorders", List(story.Styles.SlideBorders, s => PaintInto(new Map().Add("id", s.Id), s.Paint))))
        .Add("rules", List(story.Rules, Rule))
        .Add("scripts", List(story.Scripts, s => new Map()
            .Add("id", s.Id).Add("language", s.Language).Add("source", s.Source).Add("resource", s.Resource)))
        .Add("presentation", new Map()
            .Add("background", story.Presentation.Background)
            .Add("backgroundImage", story.Presentation.BackgroundImage))
        .Add("layout", Layout(story.Layout))
        .Add("sections", List(story.Sections, s => new Map()
            .Add("id", s.Id)
            .Add("name", s.Name)
            .Add("collapsed", s.Collapsed ? true : null)
            .Add("breakBefore", s.BreakBefore == BreakKind.None ? null : Name(s.BreakBefore))
            .Add("slides", List(s.Slides, Slide))));

    private static List<object> List<T>(ImmutableArray<T> items, Func<T, object> write) => [.. items.Select(write)];
    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    private static string? NameOrNull<T>(T? value) where T : struct, Enum => value is { } v ? Name(v) : null;
    private static Inline Pair(Size size) => new([size.Width, size.Height]);
    private static double? Unless(double value, double fallback) => value == fallback ? null : value;

    private static Map Props(Map map, TextProps p) => map
        .Add("font", p.Font).Add("size", p.Size).Add("bold", p.Bold).Add("italic", p.Italic)
        .Add("underline", p.Underline).Add("color", p.Color);

    private static Map PaintInto(Map map, Paint p) => map
        .Add("fill", p.Fill).Add("stroke", p.Stroke).Add("strokeWidth", p.StrokeWidth)
        .Add("dash", NameOrNull(p.Dash)).Add("cornerRadius", p.CornerRadius);

    private static Map Rule(Rule r) => new Map()
        .Add("id", r.Id)
        .Add("scope", Name(r.Scope))
        .Add("target", r.Target)
        .Add("enabled", r.Enabled ? null : false)
        .Add("prompt", r.Prompt)
        .Add("script", r.Script)
        .Add("whenSlideHasRole", r.WhenSlideHasRole)
        .Add("apply", List(r.Apply, a => new Map()
            .Add("role", a.Role).Add("x", a.X).Add("y", a.Y).Add("width", a.Width).Add("height", a.Height).Add("style", a.Style)));

    private static Map Layout(PageLayout layout)
    {
        var page = layout.Page;
        return new Map()
            .Add("page", new Map()
                .Add("format", page.Format == PageFormat.Custom ? "custom" : page.Format.ToString())
                .Add("size", Pair(page.Size))
                .Add("margins", new Inline([page.MarginTop, page.MarginRight, page.MarginBottom, page.MarginLeft]))
                .Add("gap", new Inline([page.GapX, page.GapY]))
                .Add("background", page.Background))
            .Add("mode", Name(layout.Mode))
            .Add("rows", layout.Rows)
            .Add("columns", layout.Columns)
            .Add("defaultSlideWidth", layout.DefaultSlideWidth)
            .Add("alignX", Name(layout.AlignX))
            .Add("alignY", Name(layout.AlignY))
            .Add("placements", List(layout.Placements, p => new Map()
                .Add("slide", p.Slide).Add("width", p.Width)
                .Add("breakBefore", p.BreakBefore == BreakKind.None ? null : Name(p.BreakBefore))));
    }

    private static Map? Rich(RichText? text) => text is null ? null : new Map().AddPresentList("paragraphs", Paragraphs(text));

    private static List<object> Paragraphs(RichText text) => List(text.Paragraphs, p => new Map()
        .Add("align", NameOrNull(p.Align))
        .Add("list", NameOrNull(p.List))
        .Add("level", p.Level == 0 ? null : p.Level)
        .Add("lineSpacing", p.LineSpacing)
        .Add("spaceBefore", p.SpaceBefore)
        .Add("spaceAfter", p.SpaceAfter)
        .Add("runs", List(p.Runs, r => Props(new Map().Add("text", r.Text), r.Props))));

    private static Map Slide(Slide s) => new Map()
        .Add("id", s.Id)
        .Add("title", s.Title)
        .Add("size", Pair(s.Size))
        .Add("staticState", s.StaticState == "final" ? null : s.StaticState)
        .AddPresent("description", Rich(s.Description))
        .AddPresent("notes", Rich(s.Notes))
        // Present but empty mappings are meaningful, so they are written explicitly.
        .AddPresent("background", s.Background is { } b ? new Map().Add("color", b.Color).Add("image", b.Image) : null)
        .AddPresent("border", s.Border is { } border ? PaintInto(new Map().Add("style", border.Style), border.Paint) : null)
        .Add("objects", List(s.Objects, Object))
        .Add("transition", s.Transition is { } t
            ? new Map().Add("kind", t.Kind).Add("durationMs", t.DurationMs).Add("easing", t.Easing)
            : null)
        .Add("timeline", List(s.Timeline, q => new Map()
            .Add("id", q.Id)
            .Add("trigger", Name(q.Trigger))
            .Add("steps", List(q.Steps, step => new Map().AddPresentList("animations", List(step.Animations, a => new Map()
                .Add("target", a.Target)
                .Add("property", Name(a.Property))
                .Add("durationMs", a.DurationMs)
                .Add("delayMs", Unless(a.DelayMs, 0))
                .Add("easing", a.Easing)
                .Add("keys", List(a.Keys, k => new Inline([k.At, k.Value])))))))));

    private static Map Object(VisualObject o)
    {
        var map = new Map()
            .Add("type", o switch
            {
                TextObject => "text", ImageObject => "image", ShapeObject => "shape", LineObject => "line",
                GroupObject => "group", CodeObject => "code", SlideObject => "slide",
                _ => throw new InvalidOperationException($"Unknown object {o.GetType().Name}."),
            })
            .Add("id", o.Id)
            .Add("name", o.Name)
            .Add("frame", new Inline([o.Frame.X, o.Frame.Y, o.Frame.Width, o.Frame.Height]))
            .Add("rotation", Unless(o.Rotation, 0))
            .Add("opacity", Unless(o.Opacity, 1))
            .Add("continuity", o.Continuity)
            .Add("style", o.Style)
            .Add("hidden", o.Hidden ? true : null)
            .AddPresent("semantics", o.Semantics is { } s
                ? new Map()
                    .Add("role", s.Role).Add("level", s.Level).Add("description", s.Description)
                    .Add("tags", List(s.Tags, tag => tag))
                    .Add("relations", List(s.Relations, r => new Map(flow: true).Add("type", r.Type).Add("target", r.Target)))
                : null);
        return o switch
        {
            TextObject t => map
                .Add("verticalAlign", t.VerticalAlign == VerticalAlign.Top ? null : Name(t.VerticalAlign))
                .Add("format", Props(new Map(), t.Props))
                .Add("paint", PaintInto(new Map(), t.Paint))
                .AddPresentList("paragraphs", Paragraphs(t.Body)),
            ImageObject i => map.Add("resource", i.Resource).Add("paint", PaintInto(new Map(), i.Paint)),
            ShapeObject shape => map.Add("geometry", shape.Geometry).Add("paint", PaintInto(new Map(), shape.Paint)),
            LineObject l => map
                .Add("flipX", l.FlipX ? true : null).Add("flipY", l.FlipY ? true : null)
                .Add("startCap", l.StartCap == "none" ? null : l.StartCap).Add("endCap", l.EndCap == "none" ? null : l.EndCap)
                .Add("paint", PaintInto(new Map(), l.Paint)),
            GroupObject g => map.Add("children", List(g.Children, Object)),
            CodeObject c => map
                .Add("language", c.Language).Add("source", c.Source).Add("resource", c.Resource)
                .Add("theme", c.Theme == "light" ? null : c.Theme)
                .Add("lineNumbers", c.LineNumbers ? true : null)
                .Add("highlight", c.Highlight)
                .Add("overflow", c.Overflow == CodeOverflow.Clip ? null : Name(c.Overflow))
                .Add("format", Props(new Map(), c.Props))
                .AddPresent("run", c.Run is { } run ? new Map().Add("script", run.Script).Add("output", run.Output) : null),
            SlideObject copy => map
                .AddPresent("source", copy.Source is { } from ? new Map().Add("document", from.Document).Add("slide", from.Slide) : null)
                .Add("paint", PaintInto(new Map(), copy.Paint))
                .Add("content", Slide(copy.Content)),
            _ => map,
        };
    }
}

internal static class MapExtensions
{
    /// <summary>Writes the mapping even when it is empty.</summary>
    public static Map AddPresent(this Map map, string key, Map? value)
    {
        if (value is not null) map.Entries.Add((key, value));
        return map;
    }

    /// <summary>Writes the list even when it is empty.</summary>
    public static Map AddPresentList(this Map map, string key, List<object> value)
    {
        map.Entries.Add((key, value));
        return map;
    }
}
