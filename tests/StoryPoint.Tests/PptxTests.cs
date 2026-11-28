using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Highlighting;
using StoryPoint.Interop.Pptx;
using StoryPoint.Model;
using StoryPoint.UI;

namespace StoryPoint.Tests;

public class PptxTests
{
    private static readonly PptxConverter Converter = new(new TextMateHighlighter());
    private static readonly PresentationExportOptions Wide = new(SlidePresets.Landscape, "#202020");

    private static DocumentSession Sample() => DocumentSession.Open(TestData.SampleFolder);

    private static PresentationExport Export(DocumentSession session, PresentationExportOptions? options = null) =>
        Converter.Export(session.Story, session.Content, options ?? Wide);

    private static List<string> Problems(byte[] bytes)
    {
        using var document = PresentationDocument.Open(new MemoryStream(bytes), false);
        return [.. new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(document, TestContext.Current.CancellationToken)
            .Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}")];
    }

    private static IEnumerable<VisualObject> Objects(Story story) => story.Slides.SelectMany(s => s.Objects.Flatten());

    /// <summary>A document using every kind of object and property the exporter handles.</summary>
    private static DocumentSession Rich()
    {
        var session = Sample();
        var list = new RichText
        {
            Paragraphs =
            [
                new Paragraph { List = ListKind.Number, Align = TextAlign.Right, LineSpacing = 1.5, SpaceBefore = 4, SpaceAfter = 6,
                    Runs = [new Run { Text = "first\nstill first", Props = new TextProps { Bold = true, Italic = true, Underline = true } }] },
                new Paragraph { List = ListKind.Bullet, Level = 2, Runs = [new Run { Text = "second <&\" 😀" }] },
                new Paragraph(),
            ],
        };
        var png = File.ReadAllBytes(Path.Combine(TestData.SampleFolder, "resources", "images", "pixel.png"));
        var svg = session.Import("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8, "drawing.svg", ResourceKind.Image, "image/svg+xml");
        var picture = session.Story.Resources.First(r => r.Kind == ResourceKind.Image);
        var outcome = session.Execute(new CommandBatch("rich",
        [
            new AddResource(svg),
            new AddSlide(new Slide
            {
                Id = "sl-rich", Title = "Everything", Size = new Size(720, 720),
                Background = new SlideBackground { Color = "#112233", Image = picture.Id },
                Objects =
                [
                    new TextObject { Id = "r-text", Name = "List", Frame = new Rect(10, 10, 300, 200), Body = list, Rotation = -30, Opacity = 0.5,
                        VerticalAlign = VerticalAlign.Bottom, Paint = new Paint { Fill = "#ABCDEF80", Stroke = "#000000", StrokeWidth = 2, Dash = DashStyle.Dotted, CornerRadius = 8 } },
                    new ShapeObject { Id = "r-tri", Frame = new Rect(320, 10, 100, 80), Geometry = "triangle", Paint = new Paint { Fill = "#FF0000" } },
                    new ShapeObject { Id = "r-odd", Frame = new Rect(430, 10, 100, 80), Geometry = "star", Paint = new Paint { Stroke = "#00FF00", Dash = DashStyle.Dashed } },
                    new LineObject { Id = "r-line", Frame = new Rect(10, 300, 200, 100), FlipX = true, StartCap = "dot", EndCap = "arrow" },
                    new ImageObject { Id = "r-image", Frame = new Rect(300, 300, 100, 100), Resource = picture.Id, Opacity = 0.7,
                        Paint = new Paint { Stroke = "#FFFFFF", CornerRadius = 10 } },
                    new ImageObject { Id = "r-svg", Frame = new Rect(500, 300, 50, 50), Resource = svg.Id },
                    new GroupObject { Id = "r-group", Frame = new Rect(100, 500, 200, 100), Rotation = 15, Children =
                        [new ShapeObject { Id = "r-child", Frame = new Rect(20, 30, 50, 40), Geometry = "diamond", Paint = new Paint { Fill = "#0000FF" } }] },
                    new CodeObject { Id = "r-code", Frame = new Rect(350, 450, 340, 200), Language = "python", Source = "def f(x):\n\treturn x  # <ok>\n", Theme = "dark",
                        LineNumbers = true, Highlight = "2" },
                ],
            }),
        ]));
        Assert.True(outcome.Success, outcome.Error);
        return session;
    }

    [Fact]
    public void The_exported_file_is_valid_Open_XML()
    {
        var result = Export(Rich());

        Assert.Empty(Problems(result.Bytes));
        Assert.Equal(3, result.Slides);
    }

    [Theory]
    [InlineData(720, 720)]
    [InlineData(10, 100_000)]
    public void Any_common_size_gives_a_valid_file(double width, double height)
    {
        var result = Export(Rich(), new PresentationExportOptions(new Size(width, height), "palette:accent"));

        Assert.Empty(Problems(result.Bytes));
    }

    [Fact]
    public void A_document_without_notes_pictures_or_sections_is_valid_too()
    {
        var session = DocumentSession.New();

        var result = Export(session);

        Assert.Empty(Problems(result.Bytes));
    }

    [Fact]
    public void The_report_says_what_is_lost_and_where()
    {
        var notes = Export(Rich()).Notes;

        ConversionNote Note(string start) => Assert.Single(notes, n => n.Message.StartsWith(start, StringComparison.Ordinal));
        Assert.Equal([1], Note("Animations are not exported").Slides);
        Assert.Equal([2], Note("Transitions are not exported").Slides);
        Assert.Equal([1], Note("Run actions").Slides);
        Assert.Equal([3], Note("Pictures of type image/svg+xml").Slides);
        Assert.Equal([3], Note("Unknown shapes").Slides);
        Assert.Equal(NoteKind.Lost, Note("Scripts are not exported").Kind);
        Assert.Equal(NoteKind.Adapted, Note("Slides of another size").Kind);
        Assert.DoesNotContain(1, Note("Slides of another size").Slides);
    }

    [Fact]
    public void Exporting_leaves_the_document_untouched()
    {
        var session = Rich();
        var (story, version) = (session.Story, session.Version);

        Export(session);

        Assert.Same(story, session.Story);
        Assert.Equal(version, session.Version);
    }

    [Fact]
    public void What_goes_out_comes_back_editable()
    {
        var source = Rich();
        var exported = Export(source);

        var imported = Converter.Import(exported.Bytes, "round.pptx");

        var story = imported.Package.Story;
        Assert.Equal("Format sample", story.Metadata.Title);
        Assert.Equal(SlidePresets.Landscape, story.Metadata.DefaultSlideSize);
        Assert.Equal(["Introduction", "Panels"], story.Sections.Select(s => s.Name));
        var slides = story.Slides.ToList();
        Assert.Equal(3, slides.Count);
        Assert.All(slides, s => Assert.Equal(SlidePresets.Landscape, s.Size));
        Assert.Contains("Remember: run the example only on request.", slides[0].Notes!.PlainText);
        Assert.True(slides[0].Notes!.Paragraphs[0].Runs[0].Props.Bold);

        var title = Objects(story).OfType<TextObject>().First(t => t.Body.PlainText == "Adding prices");
        Assert.Equal(40, title.Body.Paragraphs[0].Runs[0].Props.Size);
        Assert.Equal("#0B6E99", title.Body.Paragraphs[0].Runs[^1].Props.Color);
        // The frame comes back where it was: the margins around the text cancel out.
        Assert.Equal(48, title.Frame.X, 1);
        Assert.Equal(864, title.Frame.Width, 1);

        var third = slides[2];
        var list = third.Objects.OfType<TextObject>().Single(t => t.Name == "List");
        Assert.Equal(330, list.Rotation, 2);
        Assert.Equal(VerticalAlign.Bottom, list.VerticalAlign);
        var first = list.Body.Paragraphs[0];
        Assert.Equal((ListKind.Number, TextAlign.Right, 1.5), (first.List!.Value, first.Align!.Value, first.LineSpacing!.Value));
        Assert.Equal("first\nstill first", first.PlainText);
        Assert.True(first.Runs[0].Props is { Bold: true, Italic: true, Underline: true });
        Assert.Equal((ListKind.Bullet, 2, "second <&\" 😀"), (list.Body.Paragraphs[1].List!.Value, list.Body.Paragraphs[1].Level, list.Body.Paragraphs[1].PlainText));
        // Slides of another shape are fitted: 720 x 720 on 960 x 540 shrinks by a quarter and is centred.
        Assert.Equal(210 + 7.5, list.Frame.X, 1);
        Assert.Equal(225, list.Frame.Width, 1);
        var line = third.Objects.OfType<LineObject>().Single();
        Assert.Equal((true, false, "dot", "arrow"), (line.FlipX, line.FlipY, line.StartCap, line.EndCap));
        var picture = third.Objects.OfType<ImageObject>().Last();
        Assert.Equal(0.7, picture.Opacity, 3);
        Assert.Contains(story.Resources, r => r.Id == picture.Resource && imported.Package.Files.ContainsKey(r.Path));
        var group = third.Objects.OfType<GroupObject>().Single();
        Assert.Equal(15, group.Rotation, 2);
        Assert.Equal(new Rect(15, 22.5, 37.5, 30), Assert.IsType<ShapeObject>(group.Children.Single()).Frame);
        var code = third.Objects.OfType<TextObject>().Single(t => t.Body.PlainText.Contains("def f(x):"));
        Assert.Equal("#1E1E1E", code.Paint.Fill);
        Assert.Contains(imported.Notes, n => n.Message.StartsWith("Highlighting", StringComparison.Ordinal));

        Assert.Empty(StoryValidator.Validate(story));
        var folder = TestData.NewTemporaryFolder();
        var session = DocumentSession.Recover(imported.Package, null, Format.PackageKind.Zip, null);
        session.Save(Path.Combine(folder, "round.storypoint"), Format.PackageKind.Zip);
        Assert.Equal(story.Slides.Count(), DocumentSession.Open(Path.Combine(folder, "round.storypoint")).Story.Slides.Count());
    }

    // ───── files made by other programs ─────

    private const string Namespaces =
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
        "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"";

    private static string Tree(string shapes) =>
        $"<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>{shapes}</p:spTree>";

    private static string Frame(long x, long y, long width, long height, string extra = "") =>
        $"<a:xfrm{extra}><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{width}\" cy=\"{height}\"/></a:xfrm>";

    private static string Placeholder(string kind, string spPr, string text) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Placeholder\"/><p:cNvSpPr/><p:nvPr><p:ph {kind}/></p:nvPr></p:nvSpPr><p:spPr>{spPr}</p:spPr>{text}</p:sp>";

    private static void Replace(OpenXmlPart part, string xml)
    {
        using var stream = part.GetStream(FileMode.Create, FileAccess.Write);
        stream.Write(Encoding.UTF8.GetBytes(xml));
    }

    /// <summary>A presentation of one slide whose master, layout and slide are given as XML.</summary>
    private static byte[] Presentation(string slide, string layoutShapes = "", string masterShapes = "", string masterStyles = "")
    {
        var blank = Export(DocumentSession.New()).Bytes;
        var stream = new MemoryStream();
        stream.Write(blank);
        using (var document = PresentationDocument.Open(stream, true))
        {
            var part = document.PresentationPart!.SlideParts.Single();
            var layout = part.SlideLayoutPart!;
            var master = layout.SlideMasterPart!;
            Replace(part, $"<p:sld {Namespaces}>{slide}</p:sld>");
            Replace(layout, $"<p:sldLayout {Namespaces}><p:cSld>{Tree(layoutShapes)}</p:cSld></p:sldLayout>");
            Replace(master, $"<p:sldMaster {Namespaces}><p:cSld><p:bg><p:bgPr><a:solidFill><a:schemeClr val=\"bg2\"/></a:solidFill></p:bgPr></p:bg>{Tree(masterShapes)}</p:cSld>"
                + "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\"/>"
                + $"<p:txStyles>{masterStyles}</p:txStyles></p:sldMaster>");
        }
        return stream.ToArray();
    }

    [Fact]
    public void Placeholders_take_position_and_style_from_layout_and_master()
    {
        var master = Placeholder("type=\"title\"", Frame(127000, 127000, 12065000, 1270000), "<p:txBody><a:bodyPr anchor=\"b\"/><a:lstStyle/><a:p/></p:txBody>")
            + Placeholder("type=\"body\" idx=\"1\"", Frame(127000, 1524000, 5080000, 2540000), "<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody>");
        var layout = Placeholder("type=\"title\"", "", "<p:txBody><a:bodyPr/><a:lstStyle><a:lvl1pPr algn=\"ctr\"/></a:lstStyle><a:p/></p:txBody>")
            + Placeholder("idx=\"1\"", Frame(254000, 1651000, 5080000, 2540000), "<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody>");
        const string Styles =
            "<p:titleStyle><a:lvl1pPr><a:defRPr sz=\"4400\" b=\"1\"><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill><a:latin typeface=\"+mj-lt\"/></a:defRPr></a:lvl1pPr></p:titleStyle>"
            + "<p:bodyStyle><a:lvl1pPr marL=\"228600\"><a:buChar char=\"•\"/><a:defRPr sz=\"2800\"/></a:lvl1pPr>"
            + "<a:lvl2pPr><a:buChar char=\"–\"/><a:defRPr sz=\"2400\"><a:solidFill><a:schemeClr val=\"tx1\"><a:lumMod val=\"50000\"/><a:lumOff val=\"50000\"/></a:schemeClr></a:solidFill></a:defRPr></a:lvl2pPr></p:bodyStyle>";
        var slide = "<p:cSld>" + Tree(
            Placeholder("type=\"title\"", "", "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Inherited</a:t></a:r></a:p></p:txBody>")
            + Placeholder("idx=\"1\"", "", "<p:txBody><a:bodyPr><a:normAutofit fontScale=\"50000\"/></a:bodyPr><a:lstStyle/>"
                + "<a:p><a:r><a:t>one</a:t></a:r></a:p><a:p><a:pPr lvl=\"1\"/><a:r><a:rPr sz=\"2000\" u=\"sng\"/><a:t>two</a:t></a:r></a:p></p:txBody>")
            + Placeholder("type=\"body\" idx=\"7\"", Frame(0, 0, 100, 100), "<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody>")) + "</p:cSld>";

        var result = Converter.Import(Presentation(slide, layout, master, Styles), "inherit.pptx");

        var imported = result.Package.Story.Slides.Single();
        Assert.Equal("Inherited", imported.Title);
        // The empty placeholder shows nothing and is not imported.
        Assert.Equal(2, imported.Objects.Length);
        var title = (TextObject)imported.Objects[0];
        var run = title.Body.Paragraphs[0].Runs[0].Props;
        Assert.Equal((44d, true, "#0B6E99", "Calibri"), (run.Size!.Value, run.Bold!.Value, run.Color, run.Font));
        Assert.Equal(TextAlign.Center, title.Body.Paragraphs[0].Align);
        Assert.Equal(VerticalAlign.Bottom, title.VerticalAlign);
        Assert.Equal("title", title.Semantics!.Role);
        // 10 units from the master, moved by the difference between its margins and ours.
        Assert.Equal(new Rect(13.2, 9.6, 943.6, 100.8), title.Frame);

        var body = (TextObject)imported.Objects[1];
        Assert.Equal(23.2, body.Frame.X, 3);
        Assert.Equal((ListKind.Bullet, 14d), (body.Body.Paragraphs[0].List!.Value, body.Body.Paragraphs[0].Runs[0].Props.Size!.Value));
        var second = body.Body.Paragraphs[1];
        Assert.Equal((1, 10d, "#808080", true), (second.Level, second.Runs[0].Props.Size!.Value, second.Runs[0].Props.Color, second.Runs[0].Props.Underline!.Value));
        // The background of the master, through the color map.
        Assert.Equal("#EEF2F5", imported.Background!.Color);
    }

    [Fact]
    public void Groups_tables_decorations_and_unsupported_content_are_converted_or_reported()
    {
        const string Decoration = "<p:sp><p:nvSpPr><p:cNvPr id=\"9\" name=\"Stripe\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>"
            + "<p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"12192000\" cy=\"127000\"/></a:xfrm><a:prstGeom prst=\"rect\"/><a:solidFill><a:srgbClr val=\"FF8800\"/></a:solidFill></p:spPr></p:sp>";
        string Box(string geometry, string extra, long x = 0, long y = 0) =>
            $"<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"b\" {extra}/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr>{Frame(x, y, 254000, 254000)}"
            + $"<a:prstGeom prst=\"{geometry}\"/><a:solidFill><a:srgbClr val=\"00AA00\"/></a:solidFill></p:spPr>"
            + "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>in</a:t></a:r></a:p></p:txBody></p:sp>";
        var group = "<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"4\" name=\"g\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm>"
            + "<a:off x=\"1270000\" y=\"1270000\"/><a:ext cx=\"2540000\" cy=\"1270000\"/><a:chOff x=\"100000\" y=\"100000\"/><a:chExt cx=\"1270000\" cy=\"1270000\"/>"
            + $"</a:xfrm></p:grpSpPr>{Box("ellipse", "", 100000, 100000)}</p:grpSp>";
        string Cell(string text, string extra = "") => $"<a:tc{extra}><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>{text}</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc>";
        string Graphic(string uri, string content) => "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"5\" name=\"t\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>"
            + "<p:xfrm><a:off x=\"0\" y=\"2540000\"/><a:ext cx=\"2540000\" cy=\"508000\"/></p:xfrm>"
            + $"<a:graphic><a:graphicData uri=\"{uri}\">{content}</a:graphicData></a:graphic></p:graphicFrame>";
        var table = Graphic("http://schemas.openxmlformats.org/drawingml/2006/table",
            "<a:tbl><a:tblGrid><a:gridCol w=\"1270000\"/><a:gridCol w=\"1270000\"/></a:tblGrid>"
            + $"<a:tr h=\"254000\">{Cell("wide", " gridSpan=\"2\"")}{Cell("", " hMerge=\"1\"")}</a:tr><a:tr h=\"254000\">{Cell("a")}{Cell("b")}</a:tr></a:tbl>");
        var chart = Graphic("http://schemas.openxmlformats.org/drawingml/2006/chart", "");
        var linked = "<p:pic><p:nvPicPr><p:cNvPr id=\"6\" name=\"far\"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:link=\"rIdFar\"/></p:blipFill>"
            + $"<p:spPr>{Frame(0, 0, 100, 100)}</p:spPr></p:pic>";
        var alternative = $"<mc:AlternateContent><mc:Choice Requires=\"x\"><p:contentPart/></mc:Choice><mc:Fallback>{Box("star5", "", 5080000, 0)}</mc:Fallback></mc:AlternateContent>";
        const string Shadowed = "<p:sp><p:nvSpPr><p:cNvPr id=\"8\" name=\"s\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>"
            + "<p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"127000\" cy=\"127000\"/></a:xfrm><a:effectLst><a:outerShdw/></a:effectLst></p:spPr>"
            + "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:buAutoNum type=\"romanUcPeriod\"/></a:pPr><a:r><a:t>i</a:t></a:r></a:p></p:txBody></p:sp>";
        var slide = "<p:cSld>" + Tree(group + table + chart + linked + alternative + Box("rect", "hidden=\"1\"") + Shadowed)
            + "</p:cSld><p:transition><p:fade/></p:transition>";

        var result = Converter.Import(Presentation(slide, masterShapes: Decoration), "content.pptx");

        var objects = result.Package.Story.Slides.Single().Objects;
        Assert.Equal("Stripe", objects[0].Name);
        var grouped = Assert.IsType<GroupObject>(objects[1]);
        Assert.Equal(new Rect(100, 100, 200, 100), grouped.Frame);
        // An ellipse with text becomes the ellipse and its text, inside a group; widths follow the scale of the outer group.
        var inner = Assert.IsType<GroupObject>(grouped.Children.Single());
        Assert.Equal(new Rect(0, 0, 40, 20), inner.Frame);
        Assert.Equal("ellipse", Assert.IsType<ShapeObject>(inner.Children[0]).Geometry);
        var cells = Assert.IsType<GroupObject>(objects[2]).Children.Cast<TextObject>().ToList();
        Assert.Equal(["wide", "a", "b"], cells.Select(c => c.Body.PlainText));
        Assert.Equal(new Rect(0, 0, 200, 20), cells[0].Frame);
        Assert.Equal(new Rect(100, 20, 100, 20), cells[2].Frame);
        Assert.IsType<GroupObject>(objects[3]);
        Assert.Equal(ListKind.Number, Assert.IsType<TextObject>(objects[4]).Body.Paragraphs[0].List);
        Assert.Equal(5, objects.Length);

        var messages = string.Join("\n", result.Notes.Select(n => n.Message));
        foreach (var expected in new[] { "Charts", "linked from outside", "Hidden objects", "Transitions", "became rectangles", "Tables became", "Decorations",
                     "Substituted: Calibri", "effects were removed", "Numbering styles" })
            Assert.Contains(expected, messages);
    }

    [Theory]
    [InlineData("not a zip at all")]
    [InlineData("")]
    public void A_file_that_is_not_a_presentation_is_refused(string content) =>
        Assert.Throws<ConversionException>(() => Converter.Import(Encoding.UTF8.GetBytes(content), "x.pptx"));

    [Fact]
    public void An_archive_without_a_presentation_is_refused()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry("hello.txt").Open())) writer.Write("hello");

        Assert.Throws<ConversionException>(() => Converter.Import(stream.ToArray(), "x.pptx"));
    }

    [Fact]
    public void External_entities_are_not_read()
    {
        var stream = new MemoryStream();
        stream.Write(Export(DocumentSession.New()).Bytes);
        using (var document = PresentationDocument.Open(stream, true))
            Replace(document.PresentationPart!.SlideParts.Single(),
                $"<?xml version=\"1.0\"?><!DOCTYPE p:sld [<!ENTITY x SYSTEM \"file:///C:/Windows/win.ini\">]><p:sld {Namespaces}><p:cSld name=\"&x;\">{Tree("")}</p:cSld></p:sld>");

        var error = Assert.Throws<ConversionException>(() => Converter.Import(stream.ToArray(), "x.pptx"));
        Assert.Contains("DTD", error.Message);
    }

    [Fact]
    public void Absurd_values_and_deep_nesting_are_contained()
    {
        var deep = new StringBuilder();
        for (var i = 0; i < 200; i++) deep.Append("<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"2\" name=\"g\"/></p:nvGrpSpPr><p:grpSpPr/>");
        for (var i = 0; i < 200; i++) deep.Append("</p:grpSp>");
        var absurd = "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"x\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm rot=\"999999999999999999\">"
            + "<a:off x=\"-99999999999999\" y=\"abc\"/><a:ext cx=\"-5\" cy=\"99999999999999\"/></a:xfrm><a:solidFill><a:srgbClr val=\"zz\"/></a:solidFill>"
            + "<a:ln w=\"-9999\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln></p:spPr>"
            + "<p:txBody><a:bodyPr lIns=\"999999999\"/><a:p><a:pPr lvl=\"99\"><a:lnSpc><a:spcPct val=\"-4\"/></a:lnSpc></a:pPr><a:r><a:rPr sz=\"-100\"/><a:t>x&#x9;y</a:t></a:r></a:p></p:txBody></p:sp>";

        var result = Converter.Import(Presentation("<p:cSld>" + Tree(deep + absurd) + "</p:cSld>"), "odd.pptx");

        Assert.Empty(StoryValidator.Validate(result.Package.Story));
        Assert.Contains(result.Notes, n => n.Message.Contains("nested too deeply"));
    }

    // ───── in the editor ─────

    private static EditorController Editor() => new(new Workspace(TestData.NewTemporaryFolder()), converter: Converter);

    [Fact]
    public void Importing_creates_a_new_unsaved_document_and_leaves_the_open_one_on_disk()
    {
        var editor = Editor();
        TestData.OpenSample(editor);
        var stored = File.ReadAllText(Path.Combine(editor.Workspace.Root, "sample", "story.yaml"));
        var bytes = editor.ExportPresentation(Wide)!;
        Assert.False(editor.Session.IsDirty);
        Assert.Contains(editor.ConversionNotes, n => n.Message.StartsWith("Scripts"));

        Assert.True(editor.ImportPresentation(bytes, "copy.pptx"));

        Assert.Null(editor.DocumentName);
        Assert.True(editor.Session.IsDirty);
        Assert.Null(editor.Session.UndoLabel);
        Assert.Equal(2, editor.SlideCount);
        // The report is now the one of the import: the only thing lost on the way back is the highlighted line of code.
        Assert.Equal("Highlighting of text was removed.", Assert.Single(editor.ConversionNotes).Message);
        Assert.Equal(stored, File.ReadAllText(Path.Combine(editor.Workspace.Root, "sample", "story.yaml")));
    }

    [Fact]
    public void A_failed_conversion_changes_nothing_and_says_why()
    {
        var editor = Editor();
        var story = editor.Session.Story;

        Assert.False(editor.ImportPresentation([1, 2, 3], "bad.pptx"));
        Assert.True(editor.MessageIsError);
        Assert.Same(story, editor.Session.Story);

        editor.DeleteSlide();
        Assert.Null(editor.ExportPresentation(Wide));
        Assert.Contains("no slide", editor.Message);

        var without = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        Assert.False(without.CanConvert);
        Assert.False(without.ImportPresentation([], "x.pptx"));
    }
}
