using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Export.Pdf;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;
using System.Xml.Linq;
using StoryPoint.UI;

namespace StoryPoint.Tests;

public class ViewTests(RenderingFixture fixture) : IClassFixture<RenderingFixture>
{
    private static EditorController ThreeSlides()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        editor.AddSlide();
        editor.AddSlide();
        return editor;
    }

    private static PointerInfo At(double x, double y, string? id = null, string? handle = null, bool alt = true) =>
        new(x, y, id, id, handle, false, false, alt, 1);

    private static PlacedSlide Placed(EditorController editor, string id) =>
        editor.Composed.Pages.SelectMany(p => p.Slides).Single(s => s.SlideId == id);

    [Fact]
    public void A_presentation_starts_where_asked_and_stays_inside_the_document()
    {
        var editor = ThreeSlides();
        var ids = editor.Session.Story.Slides.Select(s => s.Id).ToArray();
        editor.SelectSlide(ids[1]);
        var version = editor.Session.Version;

        Assert.True(editor.StartPresentation(fromStart: false));
        Assert.Equal(ids[1], editor.PresentedSlide!.Id);
        editor.Key(new KeyInfo("ArrowRight", false, false));
        editor.Key(new KeyInfo(" ", false, false));
        Assert.Equal(ids[2], editor.PresentedSlide!.Id);
        editor.Key(new KeyInfo("Home", false, false));
        editor.ShowPrevious();
        Assert.Equal(ids[0], editor.PresentedSlide!.Id);
        editor.Key(new KeyInfo("End", false, false));
        editor.Key(new KeyInfo("Escape", false, false));

        Assert.False(editor.IsPresenting);
        Assert.Equal(ids[2], editor.Slide.Id);
        Assert.Equal(version, editor.Session.Version);

        editor.StartPresentation(fromStart: true);
        Assert.Equal(0, editor.Presenting);
    }

    [Fact]
    public void Editing_keys_do_nothing_while_presenting_and_ending_returns_to_the_same_view()
    {
        var editor = ThreeSlides();
        editor.ShowSections();
        editor.StartPresentation(fromStart: true);

        editor.Key(new KeyInfo("Delete", false, false));
        editor.Key(new KeyInfo("z", true, false));
        editor.EndPresentation();

        Assert.Equal(3, editor.SlideCount);
        Assert.Equal(EditorMode.Sections, editor.Mode);
        Assert.Equal([editor.Session.Story.Slides.First().Id], editor.SlideSelection);
    }

    [Fact]
    public void There_is_nothing_to_present_without_slides()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        editor.DeleteSlide();

        Assert.False(editor.StartPresentation(true));
        Assert.True(editor.MessageIsError);
    }

    [Fact]
    public void A_layout_preview_does_not_change_the_document()
    {
        var editor = ThreeSlides();
        editor.ShowPages();
        var version = editor.Session.Version;

        editor.PreviewLayout(l => l with { DefaultSlideWidth = 500 });

        Assert.Equal(500, editor.Composed.Pages[0].Slides[0].Content.Width);
        Assert.Equal(version, editor.Session.Version);

        editor.ChangeLayout(l => l with { DefaultSlideWidth = 400 });
        Assert.Equal(400, editor.Composed.Pages[0].Slides[0].Content.Width);
        Assert.Equal(version + 1, editor.Session.Version);
    }

    [Fact]
    public void Dragging_the_handle_resizes_a_slide_on_the_page_and_reflows_the_rest()
    {
        var editor = ThreeSlides();
        editor.ShowPages();
        var ids = editor.Session.Story.Slides.Select(s => s.Id).ToArray();
        var slide = editor.Session.Story.FindSlide(ids[0])!;
        var before = Placed(editor, ids[0]);
        var secondBefore = Placed(editor, ids[1]).Outer;

        editor.PointerDown(At(before.Outer.Right, before.Outer.Bottom, ids[0], "resize"));
        editor.PointerMove(At(before.Outer.Right + 100, before.Outer.Bottom, ids[0], "resize"));
        Assert.Empty(editor.Session.Story.Layout.Placements);
        editor.PointerUp(At(before.Outer.Right + 100, before.Outer.Bottom, ids[0], "resize"));

        var after = Placed(editor, ids[0]);
        Assert.Equal(before.Content.Width + 100, after.Content.Width, 2);
        Assert.Equal(before.Content.Width / before.Content.Height, after.Content.Width / after.Content.Height, 3);
        Assert.NotEqual(secondBefore, Placed(editor, ids[1]).Outer);
        Assert.Same(slide, editor.Session.Story.FindSlide(ids[0]));
        editor.Undo();
        Assert.Empty(editor.Session.Story.Layout.Placements);
    }

    [Fact]
    public void Resizing_snaps_to_the_full_width_without_overflowing()
    {
        var editor = ThreeSlides();
        editor.ShowPages();
        var id = editor.Session.Story.Slides.First().Id;
        editor.ClickSlide(id, false, false);
        editor.SetBorder(new SlideBorder { Paint = new Paint { Stroke = "#000000", StrokeWidth = 3 } });
        var before = Placed(editor, id);
        var full = editor.Composed.ContentArea.Width - 6;
        var dx = full - before.Content.Width - 4;

        editor.PointerDown(At(0, 0, id, "resize", alt: false));
        editor.PointerUp(At(dx, 0, id, "resize", alt: false));

        Assert.Equal(full, Placed(editor, id).Content.Width, 2);
        Assert.Empty(editor.Composed.Warnings);
    }

    [Fact]
    public void Width_break_and_border_apply_to_the_selected_slides()
    {
        var editor = ThreeSlides();
        editor.ShowPages();
        var ids = editor.Session.Story.Slides.Select(s => s.Id).ToArray();
        editor.ClickSlide(ids[1], false, false);
        editor.ClickSlide(ids[2], true, false);

        editor.SetPageWidth(100);
        editor.SetPageBreak(BreakKind.Page);
        editor.SetBorder(new SlideBorder { Style = "panel" });

        Assert.Equal(3, editor.Composed.Pages.Length);
        Assert.All(ids.Skip(1), id => Assert.Equal(100, Placed(editor, id).Content.Width));
        Assert.All(ids.Skip(1), id => Assert.Equal(103, Placed(editor, id).Outer.Width));
        editor.SetPageWidth(null);
        editor.SetPageBreak(BreakKind.None);
        Assert.Empty(editor.Session.Story.Layout.Placements);
    }

    [Fact]
    public void Double_click_on_a_page_opens_the_slide()
    {
        var editor = ThreeSlides();
        var id = editor.Session.Story.Slides.Last().Id;
        editor.ShowPages();

        editor.DoubleClick(At(0, 0, id));

        Assert.Equal((EditorMode.Slide, id), (editor.Mode, editor.Slide.Id));
    }

    [Fact]
    public void Export_reports_its_result_or_why_it_failed()
    {
        using var exporter = new PdfExporter(new PageRenderer(fixture.Renderer), fixture.Fonts);
        var editor = ThreeSlides();

        var result = editor.ExportPdf(exporter);
        Assert.Equal(1, result!.Pages);
        Assert.Contains("Exported 1", editor.Message);

        editor.ShowSections();
        editor.SelectAllSlides();
        editor.DeleteSelectedSlides();
        Assert.Null(editor.ExportPdf(exporter));
        Assert.True(editor.MessageIsError);
    }

    [Fact]
    public void The_presentation_background_is_a_stored_setting()
    {
        var editor = ThreeSlides();
        editor.SetPresentation(new Presentation { Background = "#102030" });
        var png = File.ReadAllBytes(Path.Combine(TestData.SampleFolder, "resources", "images", "pixel.png"));

        editor.SetPresentationImage(png, "wall.png");

        Assert.Equal("#102030", editor.Session.Story.Presentation.Background);
        Assert.NotNull(editor.Session.Content(editor.Session.Story.Presentation.BackgroundImage!));
        editor.SetPresentationImage([1, 2], "no.png");
        Assert.True(editor.MessageIsError);
    }

    [Fact]
    public void The_page_drawing_contains_each_placed_slide_once_and_no_notes()
    {
        var session = DocumentSession.Open(TestData.SampleFolder);
        var layout = PageLayoutEngine.Layout(session.Story);
        var renderer = new PageRenderer(fixture.Renderer);

        var svg = string.Concat(layout.Pages.Select((page, i) =>
        {
            var render = renderer.Render(session.Story, layout, page, session.Content);
            return new SvgWriter(_ => "x", "p" + i).Fragment([.. render.Background, .. render.Slides]);
        }));
        var document = System.Xml.Linq.XDocument.Parse("<svg>" + svg + "</svg>");

        var ids = document.Descendants().SelectMany(e => e.Attributes("data-id")).Select(a => a.Value).ToList();
        Assert.Single(ids, "sl-code");
        Assert.Single(ids, "sl-tall");
        Assert.DoesNotContain("Remember", svg);
    }
}
