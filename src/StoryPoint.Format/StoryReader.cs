using System.Collections.Immutable;
using StoryPoint.Model;
using YamlDotNet.RepresentationModel;

namespace StoryPoint.Format;

/// <summary>YAML to document. Remembers where each id was written, so that invariant errors can point there.</summary>
internal sealed class StoryReader
{
    public Dictionary<string, YamlNode> Locations { get; } = new(StringComparer.Ordinal);

    private string Id(MapReader m)
    {
        var node = m.Required("id");
        var id = MapReader.Text(node, "id");
        Locations.TryAdd(id, node);
        return id;
    }

    private static ImmutableArray<T> List<T>(MapReader m, string key, Func<YamlNode, T> read) => [.. m.Items(key).Select(read)];

    private static T Child<T>(MapReader m, string key, Func<MapReader, T> read, T fallback) =>
        m.Optional(key) is { } node ? Complete(node, key, read) : fallback;

    private static T Complete<T>(YamlNode node, string what, Func<MapReader, T> read)
    {
        var reader = new MapReader(node, what);
        var result = read(reader);
        reader.Done();
        return result;
    }

    private static T? OptionalChild<T>(MapReader m, string key, Func<MapReader, T> read) where T : class =>
        m.Optional(key) is { } node ? Complete(node, key, read) : null;

    private static Size ReadSize(MapReader m, string key, Size fallback) =>
        m.Numbers(key, 2) is [var w, var h] ? new(w, h) : fallback;

    public Story Read(YamlMappingNode root) => Complete(root, "The document", m =>
    {
        m.Optional("format");
        m.Optional("formatVersion");
        return new Story
        {
            Id = Id(m),
            Metadata = Child(m, "metadata", x => new Metadata
            {
                Title = x.String("title", "Untitled"),
                DefaultSlideSize = ReadSize(x, "defaultSlideSize", SlidePresets.Landscape),
            }, new Metadata()),
            Resources = List(m, "resources", n => Complete(n, "A resource", x => new Resource
            {
                Id = Id(x),
                Kind = x.OptionalEnum<ResourceKind>("kind") ?? throw x.Fail("A resource needs 'kind'."),
                Path = x.String("path"),
                MediaType = x.String("mediaType"),
                Sha256 = x.String("sha256"),
            })),
            Styles = Child(m, "styles", x => new Styles
            {
                Colors = List(x, "colors", n => Complete(n, "A color", c => new NamedColor(Id(c), c.String("value")))),
                Text = List(x, "text", n => Complete(n, "A text style", s => new TextStyle(Id(s), Props(s)))),
                Shapes = List(x, "shapes", n => Complete(n, "A shape style", s => new ShapeStyle(Id(s), PaintFrom(s)))),
                SlideBorders = List(x, "slideBorders", n => Complete(n, "A border style", s => new ShapeStyle(Id(s), PaintFrom(s)))),
            }, new Styles()),
            Rules = List(m, "rules", n => Complete(n, "A rule", Rule)),
            Scripts = List(m, "scripts", n => Complete(n, "A script", x => new Script
            {
                Id = Id(x),
                Language = x.String("language"),
                Source = x.OptionalString("source"),
                Resource = x.OptionalString("resource"),
            })),
            Presentation = Child(m, "presentation", x => new Presentation
            {
                Background = x.String("background", "#000000"),
                BackgroundImage = x.OptionalString("backgroundImage"),
            }, new Presentation()),
            Layout = Child(m, "layout", Layout, new PageLayout()),
            Sections = List(m, "sections", n => Complete(n, "A section", x => new Section
            {
                Id = Id(x),
                Name = x.String("name", "Section"),
                Collapsed = x.Bool("collapsed", false),
                BreakBefore = x.Enum_("breakBefore", BreakKind.None),
                Slides = List(x, "slides", s => Complete(s, "A slide", Slide)),
            })),
        };
    });

    private static TextProps Props(MapReader m) => new()
    {
        Font = m.OptionalString("font"),
        Size = m.OptionalDouble("size"),
        Bold = m.OptionalBool("bold"),
        Italic = m.OptionalBool("italic"),
        Underline = m.OptionalBool("underline"),
        Color = m.OptionalString("color"),
    };

    private static Paint PaintFrom(MapReader m) => new()
    {
        Fill = m.OptionalString("fill"),
        Stroke = m.OptionalString("stroke"),
        StrokeWidth = m.OptionalDouble("strokeWidth"),
        Dash = m.OptionalEnum<DashStyle>("dash"),
        CornerRadius = m.OptionalDouble("cornerRadius"),
    };

    private Rule Rule(MapReader m) => new()
    {
        Id = Id(m),
        Scope = m.Enum_("scope", RuleScope.Document),
        Target = m.OptionalString("target"),
        Enabled = m.Bool("enabled", true),
        Prompt = m.OptionalString("prompt"),
        Script = m.OptionalString("script"),
        WhenSlideHasRole = m.OptionalString("whenSlideHasRole"),
        Apply = List(m, "apply", n => Complete(n, "A rule action", a => new RulePlacement
        {
            Role = a.String("role"),
            X = a.OptionalDouble("x"),
            Y = a.OptionalDouble("y"),
            Width = a.OptionalDouble("width"),
            Height = a.OptionalDouble("height"),
            Style = a.OptionalString("style"),
        })),
    };

    private static PageLayout Layout(MapReader m)
    {
        var defaults = new PageLayout();
        return new PageLayout
        {
            Page = Child(m, "page", p =>
            {
                var d = defaults.Page;
                var margins = p.Numbers("margins", 4) ?? [d.MarginTop, d.MarginRight, d.MarginBottom, d.MarginLeft];
                var gap = p.Numbers("gap", 2) ?? [d.GapX, d.GapY];
                return new PageSetup
                {
                    Format = p.Enum_("format", d.Format),
                    Size = ReadSize(p, "size", d.Size),
                    MarginTop = margins[0], MarginRight = margins[1], MarginBottom = margins[2], MarginLeft = margins[3],
                    GapX = gap[0], GapY = gap[1],
                    Background = p.String("background", d.Background),
                };
            }, defaults.Page),
            Mode = m.Enum_("mode", defaults.Mode),
            Rows = m.Int("rows", defaults.Rows),
            Columns = m.Int("columns", defaults.Columns),
            DefaultSlideWidth = m.Double("defaultSlideWidth", defaults.DefaultSlideWidth),
            AlignX = m.Enum_("alignX", defaults.AlignX),
            AlignY = m.Enum_("alignY", defaults.AlignY),
            Placements = List(m, "placements", n => Complete(n, "A placement", x => new Placement
            {
                Slide = x.String("slide"),
                Width = x.OptionalDouble("width"),
                BreakBefore = x.Enum_("breakBefore", BreakKind.None),
            })),
        };
    }

    private static ImmutableArray<Paragraph> Paragraphs(MapReader m) => List(m, "paragraphs", n => Complete(n, "A paragraph", p => new Paragraph
    {
        Align = p.OptionalEnum<TextAlign>("align"),
        List = p.OptionalEnum<ListKind>("list"),
        Level = p.Int("level", 0),
        LineSpacing = p.OptionalDouble("lineSpacing"),
        SpaceBefore = p.OptionalDouble("spaceBefore"),
        SpaceAfter = p.OptionalDouble("spaceAfter"),
        Runs = List(p, "runs", r => Complete(r, "A run", x => new Run { Text = x.String("text"), Props = Props(x) })),
    }));

    private static RichText? Rich(MapReader m, string key) => OptionalChild(m, key, x => new RichText { Paragraphs = Paragraphs(x) });

    private Slide Slide(MapReader m) => new()
    {
        Id = Id(m),
        Title = m.String("title", ""),
        Size = ReadSize(m, "size", SlidePresets.Landscape),
        StaticState = m.String("staticState", "final"),
        Description = Rich(m, "description"),
        Notes = Rich(m, "notes"),
        Background = OptionalChild(m, "background", x => new SlideBackground { Color = x.OptionalString("color"), Image = x.OptionalString("image") }),
        Border = OptionalChild(m, "border", x => new SlideBorder { Style = x.OptionalString("style"), Paint = PaintFrom(x) }),
        Objects = List(m, "objects", n => Complete(n, "An object", Object)),
        Transition = OptionalChild(m, "transition", x => new Transition
        {
            Kind = x.String("kind"),
            DurationMs = x.Double("durationMs"),
            Easing = x.String("easing", "linear"),
        }),
        Timeline = List(m, "timeline", n => Complete(n, "A sequence", q => new AnimationSequence
        {
            Id = Id(q),
            Trigger = q.Enum_("trigger", SequenceTrigger.Enter),
            Steps = List(q, "steps", s => Complete(s, "A step", step => new AnimationStep
            {
                Animations = List(step, "animations", a => Complete(a, "An animation", x => new Animate
                {
                    Target = x.String("target"),
                    Property = x.OptionalEnum<AnimatedProperty>("property") ?? throw x.Fail("An animation needs 'property'."),
                    DurationMs = x.Double("durationMs"),
                    DelayMs = x.Double("delayMs", 0),
                    Easing = x.String("easing", "linear"),
                    Keys = List(x, "keys", k => k is YamlSequenceNode { Children.Count: 2 } pair
                        ? new Keyframe(MapReader.Number(pair.Children[0], "at"), MapReader.Number(pair.Children[1], "value"))
                        : throw MapReader.Error(k, "A keyframe is a list of position and value.")),
                })),
            })),
        })),
    };

    private VisualObject Object(MapReader m)
    {
        var type = m.String("type");
        var id = Id(m);
        var name = m.OptionalString("name");
        var frame = m.Numbers("frame", 4) is [var x, var y, var w, var h] ? new Rect(x, y, w, h) : throw m.Fail("An object needs 'frame'.");

        VisualObject result = type switch
        {
            "text" => new TextObject
            {
                Id = id, Frame = frame,
                VerticalAlign = m.Enum_("verticalAlign", VerticalAlign.Top),
                Props = Child(m, "format", Props, TextProps.None),
                Paint = Child(m, "paint", PaintFrom, Paint.None),
                Body = new RichText { Paragraphs = Paragraphs(m) },
            },
            "image" => new ImageObject { Id = id, Frame = frame, Resource = m.String("resource"), Paint = Child(m, "paint", PaintFrom, Paint.None) },
            "shape" => new ShapeObject { Id = id, Frame = frame, Geometry = m.String("geometry", "rect"), Paint = Child(m, "paint", PaintFrom, Paint.None) },
            "line" => new LineObject
            {
                Id = id, Frame = frame,
                FlipX = m.Bool("flipX", false), FlipY = m.Bool("flipY", false),
                StartCap = m.String("startCap", "none"), EndCap = m.String("endCap", "none"),
                Paint = Child(m, "paint", PaintFrom, Paint.None),
            },
            "group" => new GroupObject { Id = id, Frame = frame, Children = List(m, "children", n => Complete(n, "An object", Object)) },
            "code" => new CodeObject
            {
                Id = id, Frame = frame,
                Language = m.String("language"),
                Source = m.OptionalString("source"),
                Resource = m.OptionalString("resource"),
                Theme = m.String("theme", "light"),
                LineNumbers = m.Bool("lineNumbers", false),
                Highlight = m.OptionalString("highlight"),
                Overflow = m.Enum_("overflow", CodeOverflow.Clip),
                Props = Child(m, "format", Props, TextProps.None),
                Run = OptionalChild(m, "run", r => new RunAction { Script = r.OptionalString("script"), Output = r.OptionalString("output") }),
            },
            "slide" => new SlideObject
            {
                Id = id, Frame = frame,
                Source = OptionalChild(m, "source", s => new SlideSource(s.String("document"), s.String("slide"))),
                Paint = Child(m, "paint", PaintFrom, Paint.None),
                Content = Complete(m.Required("content"), "A copied slide", Slide),
            },
            _ => throw MapReader.Error(m.Required("type"), $"'{type}' is not a known object type."),
        };

        return result with
        {
            Name = name,
            Rotation = m.Double("rotation", 0),
            Opacity = m.Double("opacity", 1),
            Continuity = m.OptionalString("continuity"),
            Style = m.OptionalString("style"),
            Hidden = m.Bool("hidden", false),
            Semantics = OptionalChild(m, "semantics", s => new Semantics
            {
                Role = s.OptionalString("role"),
                Level = s.OptionalInt("level"),
                Description = s.OptionalString("description"),
                Tags = List(s, "tags", t => MapReader.Text(t, "tag")),
                Relations = List(s, "relations", r => Complete(r, "A relation", x => new Relation(x.String("type"), x.String("target")))),
            }),
        };
    }
}
