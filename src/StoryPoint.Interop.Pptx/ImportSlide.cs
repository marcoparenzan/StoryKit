using System.Collections.Immutable;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using StoryPoint.Application;
using StoryPoint.Model;
using StoryPoint.Rendering;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>Converts the shapes of one slide, looking up in its layout and master what they inherit.</summary>
internal sealed class ImportSlide(PptxImporter importer, Sheet slide, Sheet? layout, Sheet? master, ImportTheme theme, XElement? defaultText, int number)
{
    private const int MaxDepth = 32;

    /// <summary>The coordinates of the content of a group: where they start and how large their unit is.</summary>
    private readonly record struct Space(double OriginX, double OriginY, double ScaleX, double ScaleY)
    {
        public static Space Slide => new(0, 0, 1, 1);

        public Rect Map(long x, long y, long width, long height) => new(
            Round((x - OriginX) * ScaleX / EmuPerUnit), Round((y - OriginY) * ScaleY / EmuPerUnit),
            Round(Math.Max(width * ScaleX / EmuPerUnit, 0)), Round(Math.Max(height * ScaleY / EmuPerUnit, 0)));

        private static double Round(double value) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, -1e7, 1e7), 3) : 0;
    }

    private readonly record struct Fill(string? Color, XElement? Picture);
    private readonly record struct Border(string? Color, double Width, DashStyle Dash, XElement? Head, XElement? Tail);

    private void Note(NoteKind kind, string message) => importer.Report.Add(kind, message, number);

    private static XElement? Tree(Sheet? sheet) => sheet?.Xml.Element(P + "cSld")?.Element(P + "spTree");

    public Slide Convert(string id, Size size)
    {
        var objects = new List<VisualObject>();
        // What the master and the layout draw is part of how the slide looks.
        if (Read.Bool(slide.Xml, "showMasterSp", true))
        {
            var sheets = Read.Bool(layout?.Xml, "showMasterSp", true) ? new[] { master, layout } : [layout];
            foreach (var sheet in sheets.OfType<Sheet>())
                if (Tree(sheet) is { } inherited)
                    foreach (var shape in Read.Shapes(inherited).Where(s => Placeholder(s) is null))
                    {
                        var added = Object(sheet, shape, Space.Slide, 0).ToList();
                        if (added.Count > 0) Note(NoteKind.Adapted, "Decorations of the slide master and layouts were copied into the slides.");
                        objects.AddRange(added);
                    }
        }
        var tree = Tree(slide);
        if (tree is not null)
            foreach (var shape in Read.Shapes(tree))
                objects.AddRange(Object(slide, shape, Space.Slide, 0));

        var title = tree?.Descendants(P + "sp")
            .FirstOrDefault(s => (string?)Placeholder(s)?.Attribute("type") is "title" or "ctrTitle")?.Element(P + "txBody");
        var words = title is null ? null : Read.Name(string.Join(" ", title.Descendants(A + "t").Select(t => t.Value)));
        var (color, picture) = Background();

        return new Slide
        {
            Id = id,
            Title = words ?? $"Slide {number}",
            Size = size,
            Background = picture is null && color is null or "#FFFFFF" ? null : new SlideBackground { Color = color, Image = picture },
            Notes = Notes(),
            Objects = [.. objects],
        };
    }

    private RichText? Notes()
    {
        if (slide.Part is not SlidePart { NotesSlidePart: { } part }) return null;
        var body = Tree(new Sheet(part, importer.Xml(part)))?.Descendants(P + "sp")
            .FirstOrDefault(s => (string?)Placeholder(s)?.Attribute("type") == "body")?.Element(P + "txBody");
        if (body is null) return null;
        var text = ImportText.Notes(body);
        return text.IsEmpty ? null : text;
    }

    private (string? Color, string? Picture) Background()
    {
        foreach (var sheet in new[] { slide, layout, master }.OfType<Sheet>())
        {
            if (sheet.Xml.Element(P + "cSld")?.Element(P + "bg") is not { } background) continue;
            if (background.Element(P + "bgRef") is { } reference) return (theme.Color(reference), null);
            if (background.Element(P + "bgPr") is not { } properties) continue;
            var fill = FillOf([properties], null);
            return fill.Picture is { } blip ? (null, importer.Picture(sheet.Part, blip, number)) : (fill.Color, null);
        }
        return (theme.Named("bg1"), null);
    }

    // ───── inheritance ─────

    private static XElement? NonVisual(XElement shape) => shape.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("nv", StringComparison.Ordinal));
    private static XElement? Placeholder(XElement shape) => NonVisual(shape)?.Element(P + "nvPr")?.Element(P + "ph");

    private static string Family(string? type) => type switch
    {
        "title" or "ctrTitle" => "title",
        null or "body" or "subTitle" or "obj" => "body",
        _ => type,
    };

    /// <summary>The placeholder of a layout (matched by number first) or of a master (matched by kind).</summary>
    private static XElement? Matching(Sheet? sheet, XElement placeholder, bool byNumber)
    {
        var candidates = Tree(sheet)?.Descendants(P + "sp").Where(s => Placeholder(s) is not null).ToList();
        if (candidates is null) return null;
        var number = (string?)placeholder.Attribute("idx");
        var family = Family((string?)placeholder.Attribute("type"));
        if (byNumber && number is not null && candidates.FirstOrDefault(s => (string?)Placeholder(s)!.Attribute("idx") == number) is { } same) return same;
        return candidates.FirstOrDefault(s => Family((string?)Placeholder(s)!.Attribute("type")) == family);
    }

    private static XElement? First(IEnumerable<XElement?> items) => items.FirstOrDefault(i => i is not null);

    // ───── fills and lines ─────

    /// <param name="properties">The property elements that apply, the strongest first.</param>
    private Fill FillOf(IEnumerable<XElement?> properties, XElement? style)
    {
        var reference = style?.Element(A + "fillRef");
        var fromStyle = theme.Color(reference);
        foreach (var element in properties.OfType<XElement>().SelectMany(p => p.Elements().Where(e => e.Name.Namespace == A || e.Name.Namespace == P)))
            switch (element.Name.LocalName)
            {
                case "solidFill": return new Fill(theme.Color(element, fromStyle), null);
                case "noFill": return default;
                case "gradFill":
                    Note(NoteKind.Adapted, "Gradients became a single color.");
                    return new Fill(theme.Color(element.Descendants(A + "gs").FirstOrDefault(), fromStyle), null);
                case "pattFill":
                    Note(NoteKind.Adapted, "Patterns became a single color.");
                    return new Fill(theme.Color(element.Element(A + "fgClr"), fromStyle), null);
                case "blipFill": return new Fill(null, element.Element(A + "blip"));
            }
        return Read.Long(reference, "idx") > 0 ? new Fill(fromStyle, null) : default;
    }

    private Border LineOf(IEnumerable<XElement?> properties, XElement? style)
    {
        var lines = properties.Select(p => p?.Element(A + "ln")).OfType<XElement>().ToList();
        var reference = style?.Element(A + "lnRef");
        var index = Read.Long(reference, "idx") ?? 0;
        var width = lines.Select(l => Read.Long(l, "w")).FirstOrDefault(w => w is not null) is { } emu ? emu / EmuPerUnit
            : index > 0 ? theme.LineWidth(index) : 0.75;
        var dash = (string?)First(lines.Select(l => l.Element(A + "prstDash")))?.Attribute("val") switch
        {
            null or "solid" => DashStyle.Solid,
            "dot" or "sysDot" => DashStyle.Dotted,
            _ => DashStyle.Dashed,
        };
        var fill = First(lines.Select(l => l.Elements().FirstOrDefault(e => e.Name.LocalName is "solidFill" or "noFill" or "gradFill" or "pattFill")));
        var color = fill?.Name.LocalName switch
        {
            "solidFill" => theme.Color(fill, theme.Color(reference)),
            "gradFill" => theme.Color(fill.Descendants(A + "gs").FirstOrDefault()),
            "pattFill" => theme.Color(fill.Element(A + "fgClr")),
            "noFill" => null,
            _ => index > 0 ? theme.Color(reference) : null,
        };
        return new Border(color, Math.Round(Math.Clamp(width, 0, 500), 3), dash,
            First(lines.Select(l => l.Element(A + "headEnd"))), First(lines.Select(l => l.Element(A + "tailEnd"))));
    }

    private void Effects(IEnumerable<XElement?> properties)
    {
        if (properties.OfType<XElement>().Any(p => p.Element(A + "effectLst")?.HasElements == true || p.Element(A + "effectDag") is not null
                || p.Element(A + "scene3d") is not null || p.Element(A + "sp3d") is not null))
            Note(NoteKind.Lost, "Shadows, 3-D and other effects were removed.");
    }

    private static Paint Paint(Fill fill, Border border, double? radius = null) => new()
    {
        Fill = fill.Color,
        Stroke = border.Color,
        StrokeWidth = border.Color is null ? null : border.Width,
        Dash = border.Color is null || border.Dash == DashStyle.Solid ? null : border.Dash,
        CornerRadius = radius,
    };

    // ───── objects ─────

    private IEnumerable<VisualObject> Object(Sheet source, XElement shape, Space space, int depth)
    {
        if (shape.Name.Namespace != P) return [];
        var kind = shape.Name.LocalName;
        if (kind is "nvGrpSpPr" or "grpSpPr" or "extLst") return [];
        var description = NonVisual(shape)?.Element(P + "cNvPr");
        if (Read.Bool(description, "hidden"))
        {
            Note(NoteKind.Ignored, "Hidden objects were left out.");
            return [];
        }
        var common = new Common(Read.Name((string?)description?.Attribute("name")), Read.Name((string?)description?.Attribute("descr"), 4000));
        VisualObject? result = null;
        switch (kind)
        {
            case "sp": result = Shape(source, shape, space, common); break;
            case "cxnSp": result = Connector(shape, space, common); break;
            case "pic": result = Picture(source, shape, space, common); break;
            case "grpSp":
                if (depth >= MaxDepth) Note(NoteKind.Lost, "Groups nested too deeply were left out.");
                else return Group(source, shape, space, common, depth);
                break;
            case "graphicFrame": result = Frame(source, shape, space, common, depth); break;
            default: Note(NoteKind.Lost, "Content of an unsupported kind (such as ink) was left out."); break;
        }
        if (result is null) return [];
        importer.Count();
        return [result];
    }

    private readonly record struct Common(string? Name, string? Description)
    {
        public Semantics? Meaning(string? role = null) =>
            role is null && Description is null ? null : new Semantics { Role = role, Description = Description };
    }

    private static (Rect Frame, double Rotation, bool FlipH, bool FlipV)? Position(XElement? transform, Space space)
    {
        var (offset, extent) = (transform?.Element(A + "off"), transform?.Element(A + "ext"));
        if (offset is null || extent is null) return null;
        var frame = space.Map(Read.Long(offset, "x") ?? 0, Read.Long(offset, "y") ?? 0, Read.Long(extent, "cx") ?? 0, Read.Long(extent, "cy") ?? 0);
        var rotation = Math.Round((Read.Long(transform, "rot") ?? 0) / 60000.0 % 360, 3);
        return (frame, rotation, Read.Bool(transform, "flipH"), Read.Bool(transform, "flipV"));
    }

    private IEnumerable<VisualObject> Group(Sheet source, XElement group, Space space, Common common, int depth)
    {
        var transform = group.Element(P + "grpSpPr")?.Element(A + "xfrm");
        if (Position(transform, space) is not { } position)
            return [.. Read.Shapes(group).SelectMany(c => Object(source, c, space, depth + 1))];
        var (from, extent, size) = (transform!.Element(A + "chOff"), transform.Element(A + "ext"), transform.Element(A + "chExt"));
        double Ratio(string name) => Read.Long(size, name) is > 0 and var inner ? (Read.Long(extent, name) ?? inner) / (double)inner : 1;
        var inside = new Space(Read.Long(from, "x") ?? 0, Read.Long(from, "y") ?? 0, space.ScaleX * Ratio("cx"), space.ScaleY * Ratio("cy"));
        if (position.FlipH || position.FlipV) Note(NoteKind.Lost, "Mirrored groups are not mirrored.");
        var children = Read.Shapes(group).SelectMany(c => Object(source, c, inside, depth + 1)).ToImmutableArray();
        if (children.IsEmpty) return [];
        importer.Count();
        return
        [
            new GroupObject
            {
                Id = Ids.New("obj"), Name = common.Name, Frame = position.Frame, Rotation = position.Rotation,
                Semantics = common.Meaning(), Children = children,
            },
        ];
    }

    private VisualObject? Connector(XElement shape, Space space, Common common)
    {
        var properties = shape.Element(P + "spPr");
        if (Position(properties?.Element(A + "xfrm"), space) is not { } position) return null;
        var border = LineOf([properties], shape.Element(P + "style"));
        return Line(position, border, common);
    }

    private VisualObject? Line((Rect Frame, double Rotation, bool FlipH, bool FlipV) position, Border border, Common common)
    {
        if (border.Color is null) return null;
        string Cap(XElement? end)
        {
            switch ((string?)end?.Attribute("type"))
            {
                case null or "none": return "none";
                case "oval": return "dot";
                case "diamond":
                    Note(NoteKind.Adapted, "Diamond line ends became dots.");
                    return "dot";
                default: return "arrow";
            }
        }
        return new LineObject
        {
            Id = Ids.New("obj"), Name = common.Name, Frame = position.Frame, Rotation = position.Rotation,
            FlipX = position.FlipH, FlipY = position.FlipV, StartCap = Cap(border.Head), EndCap = Cap(border.Tail),
            Semantics = common.Meaning(), Paint = Paint(default, border),
        };
    }

    private string Geometry(string? preset)
    {
        switch (preset)
        {
            case null or "rect" or "flowChartProcess": return "rect";
            case "roundRect" or "flowChartAlternateProcess": return "roundRect";
            case "ellipse" or "flowChartConnector": return "ellipse";
            case "triangle": return "triangle";
            case "diamond" or "flowChartDecision": return "diamond";
            default:
                Note(NoteKind.Adapted, $"Shapes of kind '{Read.Name(preset, 40)}' became rectangles.");
                return "rect";
        }
    }

    private static double Radius(XElement? geometry, Rect frame)
    {
        var formula = (string?)geometry?.Element(A + "avLst")?.Elements(A + "gd").FirstOrDefault(g => (string?)g.Attribute("name") == "adj")?.Attribute("fmla");
        var amount = formula is not null && formula.StartsWith("val ", StringComparison.Ordinal) && long.TryParse(formula[4..], out var v) ? v : 16667;
        return Math.Round(Math.Clamp(amount / 100000.0, 0, 0.5) * Math.Min(frame.Width, frame.Height), 3);
    }

    private VisualObject? Shape(Sheet source, XElement shape, Space space, Common common)
    {
        var placeholder = Placeholder(shape);
        var type = placeholder is null ? null : (string?)placeholder.Attribute("type") ?? "obj";
        var onLayout = placeholder is null ? null : Matching(layout, placeholder, byNumber: true);
        var onMaster = placeholder is null ? null : Matching(master, placeholder, byNumber: false);
        XElement?[] chain = [shape, onLayout, onMaster];

        var properties = chain.Select(s => s?.Element(P + "spPr")).ToList();
        if (Position(First(properties.Select(p => p?.Element(A + "xfrm"))), space) is not { } position)
        {
            if (shape.Descendants(A + "t").Any(t => t.Value.Length > 0)) Note(NoteKind.Lost, "Text without a position was left out.");
            return null;
        }
        var style = shape.Element(P + "style");
        var geometry = First(properties.Select(p => p?.Elements().FirstOrDefault(e => e.Name == A + "prstGeom" || e.Name == A + "custGeom")));
        var preset = geometry?.Name == A + "custGeom" ? "freeform" : (string?)geometry?.Attribute("prst");
        var fill = FillOf(properties, style);
        Effects(properties);
        var border = LineOf(properties, style);
        if (preset is "line" or "straightConnector1") return Line(position, border, common);

        var (frame, rotation) = (position.Frame, position.Rotation);
        var body = shape.Element(P + "txBody");
        var hasText = body?.Descendants(A + "t").Any(t => !string.IsNullOrWhiteSpace(t.Value)) == true;

        if (fill.Picture is { } blip && !hasText)
        {
            if (importer.Picture(source.Part, blip, number) is not { } resource) return null;
            Note(NoteKind.Adapted, "Shapes filled with a picture became pictures.");
            return new ImageObject
            {
                Id = Ids.New("obj"), Name = common.Name, Frame = frame, Rotation = rotation, Resource = resource,
                Semantics = common.Meaning(), Paint = Paint(default, border, preset == "roundRect" ? Radius(geometry, frame) : null),
            };
        }
        if (fill.Picture is not null) Note(NoteKind.Lost, "Pictures behind text were left out.");

        var painted = fill.Color is not null || border.Color is not null;
        if (!hasText)
        {
            // An empty box shows nothing; an empty placeholder is only an invitation to type.
            if (!painted) return null;
            var kind = Geometry(preset);
            return new ShapeObject
            {
                Id = Ids.New("obj"), Name = common.Name, Frame = frame, Rotation = rotation, Geometry = kind, Semantics = common.Meaning(),
                Paint = Paint(fill, border, kind == "roundRect" ? Radius(geometry, frame) : null),
            };
        }

        var bodies = chain.Select(s => s?.Element(P + "txBody")?.Element(A + "bodyPr")).OfType<XElement>().ToList();
        string? Setting(string name) => bodies.Select(b => (string?)b.Attribute(name)).FirstOrDefault(v => v is not null);
        double Inset(string name, long standard) =>
            (bodies.Select(b => Read.Long(b, name)).FirstOrDefault(v => v is not null) ?? standard) / EmuPerUnit * space.ScaleX;
        var fit = bodies.Select(b => b.Element(A + "normAutofit")).FirstOrDefault(f => f is not null);
        var scale = (Read.Long(fit, "fontScale") ?? 100000) / 100000.0;
        if (scale < 1) Note(NoteKind.Adapted, "Text shrunk to fit was given the reduced size.");
        if (Setting("vert") is { } vertical && vertical != "horz") Note(NoteKind.Lost, "Vertical text became horizontal.");
        if (Setting("numCol") is { } columns && columns != "1") Note(NoteKind.Lost, "Text columns became one column.");

        var rich = new ImportText(theme, importer.Report, number, importer.Fonts).Body(body!, ListStyles(chain, type, style), Math.Clamp(scale, 0.1, 1));
        var align = Setting("anchor") switch { "ctr" => VerticalAlign.Middle, "b" => VerticalAlign.Bottom, _ => VerticalAlign.Top };
        var role = type switch { "title" or "ctrTitle" => "title", "subTitle" => "subtitle", "body" => "body", _ => null };
        var rectangular = preset is null or "rect" or "roundRect";

        // Our boxes keep a fixed margin around the text; the frame is moved so that the text stays where it was.
        const double Margin = SlideRenderer.TextPadding;
        Rect Inside(Rect f)
        {
            var (left, top, right, bottom) = (Inset("lIns", 91440), Inset("tIns", 45720), Inset("rIns", 91440), Inset("bIns", 45720));
            return new Rect(Math.Round(f.X + left - Margin, 3), Math.Round(f.Y + top - Margin, 3),
                Math.Round(Math.Max(f.Width - left - right + 2 * Margin, 1), 3), Math.Round(Math.Max(f.Height - top - bottom + 2 * Margin, 1), 3));
        }

        if (!painted || rectangular)
            return new TextObject
            {
                Id = Ids.New("obj"), Name = common.Name, Rotation = rotation, Body = rich, VerticalAlign = align, Semantics = common.Meaning(role),
                Frame = painted ? frame : Inside(frame),
                Paint = painted ? Paint(fill, border, preset == "roundRect" ? Radius(geometry, frame) : null) : Model.Paint.None,
            };

        var outline = Geometry(preset);
        var local = new Rect(0, 0, frame.Width, frame.Height);
        importer.Count();
        importer.Count();
        return new GroupObject
        {
            Id = Ids.New("obj"), Name = common.Name, Frame = frame, Rotation = rotation, Semantics = common.Meaning(),
            Children =
            [
                new ShapeObject { Id = Ids.New("obj"), Frame = local, Geometry = outline, Paint = Paint(fill, border) },
                new TextObject
                {
                    Id = Ids.New("obj"), Frame = Inside(local), Body = rich, VerticalAlign = align,
                    Semantics = role is null ? null : new Semantics { Role = role },
                },
            ],
        };
    }

    /// <summary>The list styles that apply to the text of a shape, the weakest first.</summary>
    private List<XElement> ListStyles(XElement?[] chain, string? type, XElement? style)
    {
        var styles = new List<XElement?> { defaultText };
        if (type is not null)
        {
            var family = Family(type) switch { "title" => "titleStyle", "body" => "bodyStyle", _ => "otherStyle" };
            styles.Add(master?.Xml.Element(P + "txStyles")?.Element(P + family));
        }
        styles.Add(ImportText.FromFontReference(style?.Element(A + "fontRef")));
        styles.AddRange(chain.Reverse().Select(s => s?.Element(P + "txBody")?.Element(A + "lstStyle")));
        return [.. styles.OfType<XElement>()];
    }

    private VisualObject? Picture(Sheet source, XElement picture, Space space, Common common)
    {
        var properties = picture.Element(P + "spPr");
        Effects([properties]);
        var placeholder = Placeholder(picture);
        var transform = properties?.Element(A + "xfrm")
            ?? (placeholder is null ? null : Matching(layout, placeholder, true)?.Element(P + "spPr")?.Element(A + "xfrm")
                ?? Matching(master, placeholder, false)?.Element(P + "spPr")?.Element(A + "xfrm"));
        if (picture.Descendants(A + "videoFile").Any() || picture.Descendants(A + "audioFile").Any())
            Note(NoteKind.Lost, "Audio and video were left out; their picture remains.");
        var fill = picture.Element(P + "blipFill");
        if (Position(transform, space) is not { } position || fill?.Element(A + "blip") is not { } blip) return null;
        if (importer.Picture(source.Part, blip, number) is not { } resource) return null;
        if (fill.Element(A + "srcRect")?.Attributes().Any(a => a.Value != "0") == true) Note(NoteKind.Lost, "Cropping of pictures was removed.");
        if (position.FlipH || position.FlipV) Note(NoteKind.Lost, "Mirrored pictures are not mirrored.");
        var geometry = properties?.Element(A + "prstGeom");
        var opacity = Read.Long(blip.Element(A + "alphaModFix"), "amt") is { } amount ? Math.Clamp(amount / 100000.0, 0, 1) : 1;
        return new ImageObject
        {
            Id = Ids.New("obj"), Name = common.Name, Frame = position.Frame, Rotation = position.Rotation, Opacity = opacity, Resource = resource,
            Semantics = common.Meaning(),
            Paint = Paint(default, LineOf([properties], picture.Element(P + "style")),
                (string?)geometry?.Attribute("prst") == "roundRect" ? Radius(geometry, position.Frame) : null),
        };
    }

    private VisualObject? Frame(Sheet source, XElement frame, Space space, Common common, int depth)
    {
        var data = frame.Element(A + "graphic")?.Element(A + "graphicData");
        if (data?.Element(A + "tbl") is { } table) return Table(table, frame.Element(P + "xfrm"), space, common);
        var uri = (string?)data?.Attribute("uri") ?? "";
        Note(NoteKind.Lost, uri.EndsWith("/chart", StringComparison.Ordinal) ? "Charts were left out."
            : uri.EndsWith("/diagram", StringComparison.Ordinal) ? "SmartArt diagrams were left out."
            : uri.EndsWith("/ole", StringComparison.Ordinal) ? "Embedded objects were left out."
            : "Graphic objects of an unsupported kind were left out.");
        return null;
    }

    private VisualObject? Table(XElement table, XElement? transform, Space space, Common common)
    {
        var offset = transform?.Element(A + "off");
        if (offset is null) return null;
        var columns = (table.Element(A + "tblGrid")?.Elements(A + "gridCol") ?? []).Take(200)
            .Select(c => Math.Max(Read.Long(c, "w") ?? 0, 0) * space.ScaleX / EmuPerUnit).ToList();
        var rows = table.Elements(A + "tr").Take(500).ToList();
        var heights = rows.Select(r => Math.Max(Read.Long(r, "h") ?? 0, 0) * space.ScaleY / EmuPerUnit).ToList();
        var styles = new[] { defaultText }.OfType<XElement>().ToList();
        var text = new ImportText(theme, importer.Report, number, importer.Fonts);
        var cells = new List<VisualObject>();
        double y = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            double x = 0;
            var column = 0;
            foreach (var cell in rows[r].Elements(A + "tc").Take(columns.Count))
            {
                if (column >= columns.Count) break;
                // Cells covered by a merged cell have no area of their own.
                if (!Read.Bool(cell, "hMerge") && !Read.Bool(cell, "vMerge"))
                {
                    var across = (int)Math.Clamp(Read.Long(cell, "gridSpan") ?? 1, 1, columns.Count - column);
                    var down = (int)Math.Clamp(Read.Long(cell, "rowSpan") ?? 1, 1, rows.Count - r);
                    var fill = FillOf([cell.Element(A + "tcPr")], null);
                    importer.Count();
                    cells.Add(new TextObject
                    {
                        Id = Ids.New("obj"),
                        Frame = new Rect(Math.Round(x, 3), Math.Round(y, 3),
                            Math.Round(columns.Skip(column).Take(across).Sum(), 3), Math.Round(heights.Skip(r).Take(down).Sum(), 3)),
                        Body = cell.Element(A + "txBody") is { } body ? text.Body(body, styles, 1) : RichText.Empty,
                        Paint = new Paint { Fill = fill.Color, Stroke = "#808080", StrokeWidth = 0.75 },
                    });
                }
                x += columns[column];
                column++;
            }
            y += heights[r];
        }
        if (cells.Count == 0) return null;
        Note(NoteKind.Adapted, "Tables became groups of text boxes; their table style is lost.");
        var origin = space.Map(Read.Long(offset, "x") ?? 0, Read.Long(offset, "y") ?? 0, 0, 0);
        return new GroupObject
        {
            Id = Ids.New("obj"), Name = common.Name, Semantics = common.Meaning(), Children = [.. cells],
            Frame = new Rect(origin.X, origin.Y, Math.Round(columns.Sum(), 3), Math.Round(heights.Sum(), 3)),
        };
    }
}
