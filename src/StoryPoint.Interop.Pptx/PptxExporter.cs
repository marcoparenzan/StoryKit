using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using StoryPoint.Application;
using StoryPoint.Model;
using StoryPoint.Rendering;
using StoryPoint.Text;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>
/// Writes a document as .pptx. All slides of a presentation have one size, so each slide is fitted into it keeping its
/// proportions. Objects stay editable; what PowerPoint cannot hold is listed in the report.
/// </summary>
internal sealed class PptxExporter(Story story, Func<string, ImmutableArray<byte>?> content, PresentationExportOptions options, ICodeHighlighter highlighter)
{
    private const double CodePadding = 10;

    private readonly Report report = new();
    private readonly StyleResolver styles = new(story.Styles);

    /// <summary>The slide being written: its part, its number, its scale and the pictures it already refers to.</summary>
    private sealed class Page(SlidePart part, int number, double scale)
    {
        public SlidePart Part => part;
        public int Number => number;
        /// <summary>Output units per unit of what is being written; smaller inside a copied slide.</summary>
        public double Scale { get; set; } = scale;
        public int NextId { get; set; } = 2;
        public Dictionary<string, string> Pictures { get; } = new(StringComparer.Ordinal);
    }

    public PresentationExport Run()
    {
        var slides = story.Slides.ToList();
        if (slides.Count == 0) throw new ConversionException("The document has no slide to export.");
        var size = new Size(Math.Clamp(options.Size.Width, MinSide, MaxSide), Math.Clamp(options.Size.Height, MinSide, MaxSide));
        if (size != options.Size) report.Add(NoteKind.Adapted, "The slide size was brought within the limits of PowerPoint.");
        var surround = styles.Color(options.Background) ?? "#000000";

        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.Presentation))
        {
            document.PackageProperties.Title = story.Metadata.Title;
            var presentation = document.AddPresentationPart();
            var master = presentation.AddNewPart<SlideMasterPart>("rIdMaster");
            var layout = master.AddNewPart<SlideLayoutPart>("rIdLayout");
            layout.AddPart(master, "rIdMaster");
            var theme = master.AddNewPart<ThemePart>("rIdTheme");
            presentation.AddPart(theme, "rIdTheme");
            Write(theme, ExportTemplates.Theme("StoryPoint"));
            Write(master, ExportTemplates.Master("rIdLayout"));
            Write(layout, ExportTemplates.Layout());

            NotesMasterPart? notesMaster = null;
            if (slides.Any(s => s.Notes is { IsEmpty: false }))
            {
                notesMaster = presentation.AddNewPart<NotesMasterPart>("rIdNotesMaster");
                Write(notesMaster.AddNewPart<ThemePart>("rIdTheme"), ExportTemplates.Theme("StoryPoint notes"));
                Write(notesMaster, ExportTemplates.NotesMaster());
            }

            var ids = new Dictionary<string, uint>();
            var list = new XElement(P + "sldIdLst");
            for (var i = 0; i < slides.Count; i++)
            {
                var relation = "rIdSlide" + (i + 1).ToString(CultureInfo.InvariantCulture);
                var part = presentation.AddNewPart<SlidePart>(relation);
                part.AddPart(layout, "rIdLayout");
                Slide(part, slides[i], i + 1, size, surround, notesMaster);
                ids[slides[i].Id] = (uint)(256 + i);
                list.Add(new XElement(P + "sldId", new XAttribute("id", 256 + i), new XAttribute(R + "id", relation)));
            }

            Write(presentation, new XElement(P + "presentation", ExportTemplates.Namespaces,
                new XElement(P + "sldMasterIdLst",
                    new XElement(P + "sldMasterId", new XAttribute("id", 2147483648u), new XAttribute(R + "id", "rIdMaster"))),
                notesMaster is null ? null : new XElement(P + "notesMasterIdLst",
                    new XElement(P + "notesMasterId", new XAttribute(R + "id", "rIdNotesMaster"))),
                list,
                new XElement(P + "sldSz", new XAttribute("cx", Emu(size.Width)), new XAttribute("cy", Emu(size.Height))),
                new XElement(P + "notesSz", new XAttribute("cx", 6858000), new XAttribute("cy", 9144000)),
                Sections(ids)));
        }
        DocumentNotes(slides);
        return new PresentationExport(stream.ToArray(), slides.Count, report.Notes);
    }

    private static void Write(OpenXmlPart part, XElement root)
    {
        using var stream = part.GetStream(FileMode.Create, FileAccess.Write);
        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(stream);
    }

    private XElement? Sections(Dictionary<string, uint> ids)
    {
        if (story.Sections.Length < 2) return null;
        return new XElement(P + "extLst",
            new XElement(P + "ext", new XAttribute("uri", SectionsExtension),
                new XElement(P14 + "sectionLst", new XAttribute(XNamespace.Xmlns + "p14", P14),
                    story.Sections.Select(section => new XElement(P14 + "section",
                        new XAttribute("name", section.Name),
                        new XAttribute("id", Guid.NewGuid().ToString("B").ToUpperInvariant()),
                        new XElement(P14 + "sldIdLst", section.Slides.Select(s => new XElement(P14 + "sldId", new XAttribute("id", ids[s.Id])))))))));
    }

    /// <summary>What belongs to the document and has no place in the other format.</summary>
    private void DocumentNotes(List<Slide> slides)
    {
        void Lost(bool present, string message) { if (present) report.Add(NoteKind.Lost, message); }
        Lost(!story.Scripts.IsEmpty, "Scripts are not exported.");
        Lost(!story.Rules.IsEmpty, "Layout rules are not exported.");
        Lost(story.Presentation.BackgroundImage is not null, "The picture around the slides during a presentation is not exported.");
        Lost(story.Layout.Placements.Length > 0, "Page composition (positions and breaks of slides on pages) is not exported.");
        if (slides.SelectMany(s => s.Objects.Flatten()).Any(o => o.Style is not null) || story.Styles.Colors.Length > 0)
            report.Add(NoteKind.Adapted, "Shared styles and palette colors became formatting of the single objects.");
        report.Add(NoteKind.Adapted, "Fonts are named, not embedded: another computer may substitute them, and lines may wrap differently.");
    }

    private void Slide(SlidePart part, Slide slide, int number, Size size, string surround, NotesMasterPart? notesMaster)
    {
        var scale = Math.Min(size.Width / slide.Size.Width, size.Height / slide.Size.Height);
        var (dx, dy) = ((size.Width - slide.Size.Width * scale) / 2, (size.Height - slide.Size.Height * scale) / 2);
        var fills = Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5;
        if (Math.Abs(scale - 1) > 0.001 || !fills) report.Add(NoteKind.Adapted, "Slides of another size were scaled to fit, keeping their proportions.", number);

        var page = new Page(part, number, scale);
        var shown = Animation.Timeline.Static(slide);
        var shapes = new List<XElement>();
        var color = styles.Color(slide.Background?.Color) ?? "#FFFFFF";
        var picture = slide.Background?.Image is { } image ? Picture(page, image) : null;
        var area = new Rect(dx, dy, slide.Size.Width * scale, slide.Size.Height * scale);

        XElement background;
        if (fills)
            background = picture is null ? Solid(color, 1) : new XElement(A + "blipFill",
                new XElement(A + "blip", new XAttribute(R + "embed", picture)), new XElement(A + "stretch", new XElement(A + "fillRect")));
        else
        {
            background = Solid(surround, 1);
            shapes.Add(Shape(page, "Slide background", Transform(area, 0), Geometry("rect"), Solid(color, 1), NoLine(), null));
            if (picture is not null) shapes.Add(PictureShape(page, "Slide background picture", null, picture, Transform(area, 0), Geometry("rect"), 1, NoLine()));
        }

        foreach (var o in shown.Objects)
            if (Object(page, o, dx, dy, 1) is { } shape) shapes.Add(shape);

        Write(part, new XElement(P + "sld", ExportTemplates.Namespaces,
            new XElement(P + "cSld", new XAttribute("name", slide.Title),
                new XElement(P + "bg", new XElement(P + "bgPr", background, new XElement(A + "effectLst"))),
                ExportTemplates.Tree(shapes)),
            ExportTemplates.SameColors));

        if (notesMaster is not null && slide.Notes is { IsEmpty: false } notes) Notes(part, notesMaster, notes);

        void Lost(bool present, string message) { if (present) report.Add(NoteKind.Lost, message, number); }
        var objects = slide.Objects.Flatten().ToList();
        Lost(!slide.Timeline.IsEmpty, "Animations are not exported; the slide shows its static state.");
        Lost(slide.Transition is not null, "Transitions are not exported.");
        Lost(slide.Description is { IsEmpty: false }, "Slide descriptions are not exported.");
        Lost(slide.Border is not null, "Slide borders belong to the page view and are not exported.");
        Lost(objects.Any(o => o.Semantics is not null || o.Continuity is not null), "Meaning of objects (roles, tags, relations) is not exported.");
        Lost(objects.OfType<CodeObject>().Any(c => c.Run is not null), "Run actions of code blocks are not exported.");
        Lost(objects.Any(o => o.Hidden), "Hidden objects are not exported.");
        if (objects.Any(o => o is SlideObject && !o.Hidden))
            report.Add(NoteKind.Adapted, "Copied slides became groups of objects; what reaches beyond their edges is not cut.", number);
    }

    private static void Notes(SlidePart slide, NotesMasterPart master, RichText notes)
    {
        var part = slide.AddNewPart<NotesSlidePart>("rIdNotes");
        part.AddPart(master, "rIdNotesMaster");
        part.AddPart(slide, "rIdSlide");
        var paragraphs = notes.Paragraphs.Select(p => new XElement(A + "p",
            p.List is ListKind.Bullet or ListKind.Number
                ? new XElement(A + "pPr", new XAttribute("marL", 228600 * (p.Level + 1)), new XAttribute("indent", -228600), new XAttribute("lvl", p.Level), Bullet(p.List.Value))
                : null,
            p.Runs.SelectMany(r => Lines(r.Text, new XElement(A + "rPr",
                r.Props.Bold == true ? new XAttribute("b", 1) : null,
                r.Props.Italic == true ? new XAttribute("i", 1) : null,
                r.Props.Underline == true ? new XAttribute("u", "sng") : null)))));

        Write(part, new XElement(P + "notes", ExportTemplates.Namespaces,
            new XElement(P + "cSld", ExportTemplates.Tree(new XElement(P + "sp",
                new XElement(P + "nvSpPr",
                    new XElement(P + "cNvPr", new XAttribute("id", 2), new XAttribute("name", "Notes")),
                    new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", 1))),
                    new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "body"), new XAttribute("idx", 1)))),
                new XElement(P + "spPr"),
                new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), paragraphs)))),
            ExportTemplates.SameColors));
    }

    // ───── objects ─────

    /// <param name="dx">Offset of the surface; zero inside a group.</param>
    /// <param name="opacity">Opacity inherited from the groups around the object.</param>
    private XElement? Object(Page page, VisualObject o, double dx, double dy, double opacity)
    {
        if (o.Hidden) return null;
        var s = page.Scale;
        var frame = new Rect(o.Frame.X * s + dx, o.Frame.Y * s + dy, o.Frame.Width * s, o.Frame.Height * s);
        var alpha = opacity * o.Opacity;
        var name = o.Name ?? o.Id;
        var meaning = o.Semantics?.Description;

        switch (o)
        {
            case GroupObject g:
            {
                var children = g.Children.Select(c => Object(page, c, 0, 0, alpha)).OfType<XElement>().ToList();
                return children.Count == 0 ? null : Grouped(page, name, meaning, frame, o.Rotation, children);
            }
            case SlideObject copy:
                return Copy(page, copy, name, meaning, frame, alpha);
            case TextObject t:
                return Shape(page, name, Transform(frame, o.Rotation), Geometry((t.Paint.CornerRadius ?? 0) > 0 ? "roundRect" : "rect", frame, (t.Paint.CornerRadius ?? 0) * s),
                    Fill(t.Paint, alpha), Line(styles.Stroke(t.Paint), s, alpha), Text(t, s, alpha), textBox: true, meaning);
            case ShapeObject shape:
            {
                var paint = styles.Paint(shape, shape.Paint);
                var kind = shape.Geometry switch
                {
                    "rect" or "roundRect" or "ellipse" or "triangle" or "diamond" => shape.Geometry,
                    _ => "rect",
                };
                if (kind != shape.Geometry) report.Add(NoteKind.Adapted, "Unknown shapes became rectangles.", page.Number);
                var radius = kind == "roundRect" ? paint.CornerRadius ?? Math.Min(o.Frame.Width, o.Frame.Height) / 8 : paint.CornerRadius ?? 0;
                if (kind == "rect" && radius > 0) kind = "roundRect";
                return Shape(page, name, Transform(frame, o.Rotation), Geometry(kind, frame, radius * s),
                    Fill(paint, alpha), Line(styles.Stroke(paint), s, alpha), null, textBox: false, meaning);
            }
            case LineObject line:
            {
                var paint = styles.Paint(line, line.Paint);
                var stroke = styles.Stroke(paint) ?? new Stroke(TextDefaults.Color, 1, DashStyle.Solid);
                var transform = Transform(frame, o.Rotation);
                if (line.FlipX) transform.Add(new XAttribute("flipH", 1));
                if (line.FlipY) transform.Add(new XAttribute("flipV", 1));
                var drawn = Line(stroke, s, alpha);
                drawn.Add(Cap("headEnd", line.StartCap), Cap("tailEnd", line.EndCap));
                return new XElement(P + "cxnSp",
                    new XElement(P + "nvCxnSpPr", Name(page, name, meaning), new XElement(P + "cNvCxnSpPr"), new XElement(P + "nvPr")),
                    new XElement(P + "spPr", transform, Geometry("line"), drawn));
            }
            case ImageObject image:
            {
                if (Picture(page, image.Resource) is not { } relation) return null;
                var paint = styles.Paint(image, image.Paint);
                var radius = (paint.CornerRadius ?? 0) * s;
                return PictureShape(page, name, meaning, relation, Transform(frame, o.Rotation),
                    Geometry(radius > 0 ? "roundRect" : "rect", frame, radius), alpha, Line(styles.Stroke(paint), s, alpha));
            }
            case CodeObject code:
                report.Add(NoteKind.Adapted, "Code blocks became text boxes with colored text.", page.Number);
                if (code.Overflow == CodeOverflow.Shrink) report.Add(NoteKind.Adapted, "Code set to shrink to fit keeps its set size.", page.Number);
                return Code(page, code, name, frame, alpha);
            default:
                report.Add(NoteKind.Lost, "An object of an unknown type was left out.", page.Number);
                return null;
        }
    }

    private static XElement Grouped(Page page, string name, string? description, Rect frame, double rotation, IEnumerable<XElement> children)
    {
        var transform = Transform(frame, rotation);
        transform.Add(new XElement(A + "chOff", new XAttribute("x", 0), new XAttribute("y", 0)),
            new XElement(A + "chExt", new XAttribute("cx", Emu(frame.Width)), new XAttribute("cy", Emu(frame.Height))));
        return new XElement(P + "grpSp",
            new XElement(P + "nvGrpSpPr", Name(page, name, description), new XElement(P + "cNvGrpSpPr"), new XElement(P + "nvPr")),
            new XElement(P + "grpSpPr", transform),
            children);
    }

    /// <summary>A copied slide as a group: its background, its objects at its scale, and the border.</summary>
    private XElement? Copy(Page page, SlideObject o, string name, string? description, Rect frame, double alpha)
    {
        var outer = page.Scale;
        var size = o.Content.Size;
        var fit = Math.Min(o.Frame.Width / size.Width, o.Frame.Height / size.Height);
        if (!(fit > 0)) return null;
        var area = new Rect((frame.Width - size.Width * fit * outer) / 2, (frame.Height - size.Height * fit * outer) / 2,
            size.Width * fit * outer, size.Height * fit * outer);
        var paint = styles.Paint(o, o.Paint);
        var radius = (paint.CornerRadius ?? 0) * outer;
        var geometry = radius > 0 ? "roundRect" : "rect";

        var children = new List<XElement>
        {
            Shape(page, name + " background", Transform(area, 0), Geometry(geometry, area, radius),
                Solid(styles.Color(o.Content.Background?.Color) ?? "#FFFFFF", alpha), NoLine(), null),
        };
        if (o.Content.Background?.Image is { } image && Picture(page, image) is { } relation)
            children.Add(PictureShape(page, name + " background picture", null, relation, Transform(area, 0), Geometry(geometry, area, radius), alpha, NoLine()));
        page.Scale = outer * fit;
        children.AddRange(o.Content.Objects.Select(c => Object(page, c, area.X, area.Y, alpha)).OfType<XElement>().ToList());
        page.Scale = outer;
        if (styles.Stroke(paint) is { } stroke)
            children.Add(Shape(page, name + " border", Transform(area, 0), Geometry(geometry, area, radius),
                new XElement(A + "noFill"), Line(stroke, outer, alpha), null));
        return Grouped(page, name, description, frame, o.Rotation, children);
    }

    private static XElement Name(Page page, string name, string? description) =>
        new(P + "cNvPr", new XAttribute("id", page.NextId++), new XAttribute("name", name),
            string.IsNullOrEmpty(description) ? null : new XAttribute("descr", description));

    private static XElement Shape(Page page, string name, XElement transform, XElement geometry, XElement fill, XElement line, XElement? text,
        bool textBox = false, string? description = null) =>
        new(P + "sp",
            new XElement(P + "nvSpPr", Name(page, name, description),
                new XElement(P + "cNvSpPr", textBox ? new XAttribute("txBox", 1) : null), new XElement(P + "nvPr")),
            new XElement(P + "spPr", transform, geometry, fill, line),
            text);

    private static XElement PictureShape(Page page, string name, string? description, string relation, XElement transform, XElement geometry, double alpha, XElement line) =>
        new(P + "pic",
            new XElement(P + "nvPicPr", Name(page, name, description),
                new XElement(P + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", 1))), new XElement(P + "nvPr")),
            new XElement(P + "blipFill",
                new XElement(A + "blip", new XAttribute(R + "embed", relation),
                    alpha < 1 ? new XElement(A + "alphaModFix", new XAttribute("amt", Thousandths(alpha))) : null),
                new XElement(A + "stretch", new XElement(A + "fillRect"))),
            new XElement(P + "spPr", transform, geometry, line));

    /// <summary>Adds a picture of the document to the slide; null when the format cannot hold it.</summary>
    private string? Picture(Page page, string resourceId)
    {
        if (page.Pictures.TryGetValue(resourceId, out var existing)) return existing;
        var resource = story.Resources.FirstOrDefault(r => r.Id == resourceId);
        PartTypeInfo? type = resource?.MediaType switch
        {
            "image/png" => ImagePartType.Png,
            "image/jpeg" => ImagePartType.Jpeg,
            "image/gif" => ImagePartType.Gif,
            _ => null,
        };
        if (type is not { } known || content(resourceId) is not { } bytes)
        {
            report.Add(NoteKind.Lost, $"Pictures of type {resource?.MediaType ?? "unknown"} were left out (PNG, JPEG and GIF are exported).", page.Number);
            return null;
        }
        var relation = "rIdPicture" + (page.Pictures.Count + 1).ToString(CultureInfo.InvariantCulture);
        var part = page.Part.AddImagePart(known, relation);
        using var stream = new MemoryStream([.. bytes]);
        part.FeedData(stream);
        return page.Pictures[resourceId] = relation;
    }

    // ───── drawing properties ─────

    private static XElement Transform(Rect f, double rotation)
    {
        var turn = (rotation % 360 + 360) % 360;
        return new XElement(A + "xfrm",
            turn == 0 ? null : new XAttribute("rot", (long)Math.Round(turn * 60000)),
            new XElement(A + "off", new XAttribute("x", Emu(f.X)), new XAttribute("y", Emu(f.Y))),
            new XElement(A + "ext", new XAttribute("cx", Emu(f.Width)), new XAttribute("cy", Emu(f.Height))));
    }

    private static XElement Geometry(string preset, Rect frame = default, double radius = 0)
    {
        var guides = new XElement(A + "avLst");
        var side = Math.Min(frame.Width, frame.Height);
        if (preset == "roundRect" && side > 0)
            guides.Add(new XElement(A + "gd", new XAttribute("name", "adj"),
                new XAttribute("fmla", "val " + ((long)Math.Round(Math.Clamp(radius / side, 0, 0.5) * 100000)).ToString(CultureInfo.InvariantCulture))));
        return new XElement(A + "prstGeom", new XAttribute("prst", preset), guides);
    }

    private static long Thousandths(double fraction) => (long)Math.Round(Math.Clamp(fraction, 0, 1) * 100000);

    /// <summary>A literal color, #RRGGBB or #RRGGBBAA, with an opacity on top of its own.</summary>
    private static XElement Color(string value, double opacity)
    {
        var own = value.Length == 9 ? Convert.ToByte(value[7..], 16) / 255.0 : 1;
        var alpha = own * opacity;
        return new XElement(A + "srgbClr", new XAttribute("val", value.Substring(1, 6).ToUpperInvariant()),
            alpha < 0.999 ? new XElement(A + "alpha", new XAttribute("val", Thousandths(alpha))) : null);
    }

    private static XElement Solid(string color, double opacity) => new(A + "solidFill", Color(color, opacity));

    private XElement Fill(Paint paint, double alpha) =>
        styles.Color(paint.Fill) is { } color ? Solid(color, alpha) : new XElement(A + "noFill");

    private static XElement NoLine() => new(A + "ln", new XElement(A + "noFill"));

    private static XElement Line(Stroke? stroke, double scale, double alpha) => stroke is not { } s ? NoLine()
        : new XElement(A + "ln", new XAttribute("w", Emu(s.Width * scale)),
            Solid(s.Color, alpha),
            s.Dash == DashStyle.Solid ? null : new XElement(A + "prstDash", new XAttribute("val", s.Dash == DashStyle.Dashed ? "dash" : "sysDot")));

    private static XElement? Cap(string end, string kind) => kind switch
    {
        "arrow" => new XElement(A + end, new XAttribute("type", "triangle")),
        "dot" => new XElement(A + end, new XAttribute("type", "oval")),
        _ => null,
    };

    // ───── text ─────

    private static XElement Body(double inset, string anchor, bool wrap, IEnumerable<XElement> paragraphs) =>
        new(P + "txBody",
            new XElement(A + "bodyPr", new XAttribute("wrap", wrap ? "square" : "none"),
                new XAttribute("lIns", Emu(inset)), new XAttribute("tIns", Emu(inset)), new XAttribute("rIns", Emu(inset)), new XAttribute("bIns", Emu(inset)),
                new XAttribute("anchor", anchor), new XElement(A + "noAutofit")),
            new XElement(A + "lstStyle"),
            paragraphs);

    private static XElement Bullet(ListKind kind) => kind == ListKind.Number
        ? new XElement(A + "buAutoNum", new XAttribute("type", "arabicPeriod"))
        : new XElement(A + "buChar", new XAttribute("char", "•"));

    private static XAttribute FontSize(double units) => new("sz", (long)Math.Round(Math.Clamp(units, 1, 4000) * 100));

    private static XElement RunProperties(XName name, GlyphStyle g, double scale, double alpha, string? highlight = null) =>
        new(name, FontSize(g.Size * scale),
            new XAttribute("b", g.Bold ? 1 : 0), new XAttribute("i", g.Italic ? 1 : 0),
            g.Underline ? new XAttribute("u", "sng") : null,
            Solid(g.Color, alpha),
            highlight is null ? null : new XElement(A + "highlight", Color(highlight, 1)),
            new XElement(A + "latin", new XAttribute("typeface", g.Family)));

    /// <summary>The runs of a text; line breaks inside it become breaks of the paragraph.</summary>
    private static IEnumerable<XElement> Lines(string text, XElement properties)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) yield return new XElement(A + "br", new XElement(properties));
            if (lines[i].Length > 0) yield return new XElement(A + "r", new XElement(properties), new XElement(A + "t", lines[i]));
        }
    }

    private XElement Text(TextObject t, double scale, double alpha)
    {
        var paragraphs = styles.Paragraphs(t).Select(p =>
        {
            var first = p.Runs.Length > 0 ? p.Runs[0].Style : p.EndStyle;
            var step = 1.5 * first.Size * scale;
            var list = p.List != ListKind.None;
            var margin = (p.Level + (list ? 1 : 0)) * step;
            return new XElement(A + "p",
                new XElement(A + "pPr",
                    new XAttribute("marL", Emu(margin)), new XAttribute("indent", list ? -Emu(step) : 0), new XAttribute("lvl", p.Level),
                    new XAttribute("algn", p.Align switch { TextAlign.Center => "ctr", TextAlign.Right => "r", TextAlign.Justify => "just", _ => "l" }),
                    new XElement(A + "lnSpc", new XElement(A + "spcPct", new XAttribute("val", (long)Math.Round(100000 * Math.Clamp(p.LineSpacing, 0.1, 20))))),
                    new XElement(A + "spcBef", new XElement(A + "spcPts", new XAttribute("val", (long)Math.Round(Math.Min(p.SpaceBefore * scale, 1500) * 100)))),
                    new XElement(A + "spcAft", new XElement(A + "spcPts", new XAttribute("val", (long)Math.Round(Math.Min(p.SpaceAfter * scale, 1500) * 100)))),
                    list ? Bullet(p.List) : new XElement(A + "buNone")),
                p.Runs.SelectMany(r => Lines(r.Text, RunProperties(A + "rPr", r.Style, scale, alpha))),
                RunProperties(A + "endParaRPr", p.EndStyle, scale, alpha));
        });
        var anchor = t.VerticalAlign switch { VerticalAlign.Middle => "ctr", VerticalAlign.Bottom => "b", _ => "t" };
        return Body(SlideRenderer.TextPadding * scale, anchor, wrap: true, paragraphs);
    }

    private XElement Code(Page page, CodeObject c, string name, Rect frame, double alpha)
    {
        var source = c.Source
            ?? (c.Resource is not null && content(c.Resource) is { } bytes ? Encoding.UTF8.GetString(bytes.AsSpan()) : "");
        var lines = source.ReplaceLineEndings("\n").TrimEnd('\n').Replace("\t", "    ").Split('\n')
            .Select(l => new string([.. l.Where(ch => !char.IsControl(ch))])).ToArray();
        var dark = c.Theme == "dark";
        var (background, ink, faint, mark) = dark
            ? ("#1E1E1E", "#D4D4D4", "#858585", "#3A3D1F")
            : ("#F5F7F9", "#1B1F24", "#8A94A0", "#FFF3BF");
        var glyphs = styles.Glyphs(styles.TextProps(c, c.Props), TextDefaults.CodeFont, TextDefaults.CodeSize, ink);
        var spans = highlighter.Highlight(lines, c.Language, dark);
        var marked = SlideRenderer.Lines(c.Highlight);
        var digits = c.LineNumbers ? lines.Length.ToString(CultureInfo.InvariantCulture).Length : 0;

        var paragraphs = lines.Select((line, n) =>
        {
            var highlight = marked.Contains(n + 1) ? mark : null;
            XElement Run(string text, string color) => new(A + "r",
                RunProperties(A + "rPr", glyphs with { Color = color }, page.Scale, alpha, highlight), new XElement(A + "t", text));
            var runs = new List<XElement>();
            if (digits > 0) runs.Add(Run((n + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digits) + " ", faint));
            var position = 0;
            foreach (var span in spans[n])
            {
                var start = Math.Clamp(span.Start, position, line.Length);
                var end = Math.Clamp(span.Start + span.Length, start, line.Length);
                if (end == start) continue;
                if (start > position) runs.Add(Run(line[position..start], ink));
                runs.Add(Run(line[start..end], span.Color));
                position = end;
            }
            if (position < line.Length) runs.Add(Run(line[position..], ink));
            return new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "buNone")), runs,
                RunProperties(A + "endParaRPr", glyphs, page.Scale, alpha));
        });

        return Shape(page, name, Transform(frame, c.Rotation), Geometry("roundRect", frame, 6 * page.Scale), Solid(background, alpha), NoLine(),
            Body(CodePadding * page.Scale, "t", c.Overflow == CodeOverflow.Wrap, paragraphs), textBox: true, c.Semantics?.Description);
    }
}
