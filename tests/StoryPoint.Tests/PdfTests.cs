using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Export.Pdf;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;
using UglyToad.PdfPig;

namespace StoryPoint.Tests;

public class PdfTests(RenderingFixture fixture) : IClassFixture<RenderingFixture>
{
    private PdfResult Export(DocumentSession session)
    {
        using var exporter = new PdfExporter(new PageRenderer(fixture.Renderer), fixture.Fonts);
        return exporter.Export(session.Story, session.Content);
    }

    private static void Run(DocumentSession session, params ICommand[] commands)
    {
        var outcome = session.Execute(CommandBatch.Of("test", commands));
        Assert.True(outcome.Success, outcome.Error);
    }

    private static string Words(UglyToad.PdfPig.Content.Page page) => string.Concat(page.Letters.Select(l => l.Value)).Replace(" ", "");

    [Fact]
    public void The_sample_exports_with_the_pages_and_size_of_the_layout()
    {
        var session = DocumentSession.Open(TestData.SampleFolder);
        var layout = PageLayoutEngine.Layout(session.Story);

        var result = Export(session);

        using var pdf = PdfDocument.Open(result.Bytes);
        Assert.Equal(layout.Pages.Length, pdf.NumberOfPages);
        Assert.Equal(2, result.Pages);
        Assert.All(pdf.GetPages(), p =>
        {
            Assert.Equal(595.276, p.Width, 0.5);
            Assert.Equal(841.89, p.Height, 0.5);
        });
        Assert.Contains("Addingprices", Words(pdf.GetPage(1)));
        Assert.Contains("WriteLine", Words(pdf.GetPage(1)));
        Assert.Contains("Prices", Words(pdf.GetPage(2)));
        Assert.Single(pdf.GetPage(2).GetImages());
        Assert.Equal("Format sample", pdf.Information.Title);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Descriptions_and_notes_are_not_in_the_file()
    {
        var session = DocumentSession.Open(TestData.SampleFolder);

        var bytes = Export(session).Bytes;

        using var pdf = PdfDocument.Open(bytes);
        var text = string.Concat(pdf.GetPages().Select(Words));
        Assert.DoesNotContain("calmslide", text);
        Assert.DoesNotContain("Remember", text);
        var raw = System.Text.Encoding.Latin1.GetString(bytes);
        Assert.DoesNotContain("calm slide", raw);
        Assert.DoesNotContain("on request", raw);
    }

    [Fact]
    public void Text_lands_where_the_page_view_puts_it()
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        Run(session, new AddObjects(slide,
        [
            new TextObject
            {
                Id = "t", Frame = new(100, 200, 700, 100), Props = new TextProps { Size = 40 },
                Body = RichText.Plain("Waffle office"),
            },
        ]), new ChangePlacements([slide]) { SetWidth = true, Width = 480 });
        var placed = PageLayoutEngine.Layout(session.Story).Pages[0].Slides[0];
        var line = fixture.Renderer.LayoutText(session.Story.Styles, (TextObject)session.Story.FindObject("t")!.Value.Object).Lines[0];

        using var pdf = PdfDocument.Open(Export(session).Bytes);

        var page = pdf.GetPage(1);
        var first = page.Letters[0];
        var expectedX = placed.Content.X + (100 + SlideRenderer.TextPadding + line.Fragments[0].X) * placed.Scale;
        var expectedBaseline = placed.Content.Y + (200 + SlideRenderer.TextPadding + line.Baseline) * placed.Scale;
        Assert.Equal(expectedX, first.StartBaseLine.X, 0.05);
        // PDF coordinates grow upwards.
        Assert.Equal(expectedBaseline, page.Height - first.StartBaseLine.Y, 0.05);
        var last = page.Letters[^1];
        Assert.Equal(expectedX + line.Fragments[0].Width * placed.Scale, last.EndBaseLine.X, 1.0);
        Assert.Equal(40 * placed.Scale, first.PointSize, 0.5);
    }

    [Fact]
    public void Every_kind_of_object_and_effect_can_be_written()
    {
        var session = DocumentSession.Open(TestData.SampleFolder);
        Run(session,
            new SetFrames([new FrameChange("obj-badge", new Rect(480, 423, 432, 63), 15)]),
            new SetAppearance(["obj-badge"]) { Opacity = 0.5 },
            new AddObjects("sl-tall",
            [
                new ShapeObject { Id = "e", Frame = new(0, 0, 50, 50), Geometry = "ellipse", Paint = new Paint { Fill = "#FF000080", Stroke = "palette:ink", Dash = DashStyle.Dashed } },
                new ShapeObject { Id = "tri", Frame = new(60, 0, 50, 50), Geometry = "triangle", Paint = new Paint { Fill = "#00FF00" } },
                new ShapeObject { Id = "r", Frame = new(120, 0, 50, 50), Geometry = "roundRect", Paint = new Paint { Fill = "#00000000", Stroke = "#0000FF", Dash = DashStyle.Dotted } },
                new ImageObject { Id = "round", Frame = new(180, 0, 50, 50), Resource = "res-pixel", Paint = new Paint { CornerRadius = 10, Stroke = "#000000" } },
                new CodeObject { Id = "dark", Frame = new(0, 60, 300, 80), Language = "python", Source = "print('è 漢')", Theme = "dark", Overflow = CodeOverflow.Shrink },
            ]));

        var result = Export(session);

        using var pdf = PdfDocument.Open(result.Bytes);
        Assert.Equal(2, pdf.NumberOfPages);
        Assert.Contains("print(", Words(pdf.GetPage(2)));
        Assert.Empty(result.Warnings);
    }

    private static byte[] SamplePng() => File.ReadAllBytes(Path.Combine(TestData.SampleFolder, "resources", "images", "pixel.png"));

    public static TheoryData<string> DamagedImages() => ["garbage", "bad pixel data", "cut short", "enormous", "empty"];

    /// <summary>A damaged image once ended the whole process while being drawn.</summary>
    [Theory]
    [MemberData(nameof(DamagedImages))]
    public void An_image_that_cannot_be_read_is_reported_and_the_rest_is_exported(string damage)
    {
        var bytes = SamplePng();
        switch (damage)
        {
            case "garbage": bytes = [1, 2, 3, 4]; break;
            // The header stays valid; the compressed pixels do not.
            case "bad pixel data":
                var at = bytes.AsSpan().IndexOf("IDAT"u8) + 4;
                bytes.AsSpan(at, 6).Fill(0xAB);
                break;
            case "cut short": bytes = bytes[..45]; break;
            case "enormous":
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), 60_000);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), 60_000);
                break;
            default: bytes = []; break;
        }
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        var broken = session.Import(bytes, "broken.png", ResourceKind.Image, "image/png");
        Run(session, new AddResource(broken), new AddObjects(slide, [new ImageObject { Id = "i", Frame = new(0, 0, 10, 10), Resource = broken.Id }]));

        var result = Export(session);

        Assert.Contains("broken", Assert.Single(result.Warnings));
        Assert.Equal(1, result.Pages);
    }

    [Fact]
    public void The_sample_image_is_a_valid_picture()
    {
        using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(SamplePng()));
        using var pixels = new SkiaSharp.SKBitmap(codec.Info);

        Assert.Equal(SkiaSharp.SKCodecResult.Success, codec.GetPixels(pixels.Info, pixels.GetPixels()));
    }

    [Fact]
    public void Layout_warnings_reach_the_export_and_a_document_without_slides_is_refused()
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        Run(session, new ChangePlacements([slide]) { SetWidth = true, Width = 2000 });
        Assert.Contains("does not fit", Assert.Single(Export(session).Warnings));

        Run(session, new DeleteSlides([slide]));
        Assert.Throws<InvalidOperationException>(() => Export(session));
    }
}
