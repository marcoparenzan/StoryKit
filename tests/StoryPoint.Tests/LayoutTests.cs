using System.Collections.Immutable;
using System.Globalization;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Layout;
using StoryPoint.Model;

namespace StoryPoint.Tests;

/// <summary>
/// Golden layouts on a 200 × 300 page with margins of 10 and gaps of 10, so the content area is 180 × 280.
/// Each page is written as "slide@x,y width×height" of the outer frame.
/// </summary>
public class LayoutTests
{
    private static Slide Wide(string id, double w = 200, double h = 100) => new() { Id = id, Title = id, Size = new(w, h) };

    private static Story Story(LayoutMode mode, params Section[] sections) => DocumentSession.NewStory() with
    {
        Sections = [.. sections],
        Layout = new PageLayout
        {
            Page = new PageSetup { Format = PageFormat.Custom, Size = new(200, 300), MarginTop = 10, MarginRight = 10, MarginBottom = 10, MarginLeft = 10, GapX = 10, GapY = 10 },
            Mode = mode, Rows = 2, Columns = 2, DefaultSlideWidth = 80,
        },
    };

    private static Section Section(string id, params Slide[] slides) => new() { Id = id, Slides = [.. slides] };

    private static string[] Describe(LayoutResult result) =>
    [
        .. result.Pages.Select(p => string.Join(" ", p.Slides.Select(s => string.Create(CultureInfo.InvariantCulture,
            $"{s.SlideId}@{s.Outer.X:0.##},{s.Outer.Y:0.##} {s.Outer.Width:0.##}×{s.Outer.Height:0.##}")))),
    ];

    private static Story Placed(Story story, string slide, double? width = null, BreakKind before = BreakKind.None) => story with
    {
        Layout = story.Layout with { Placements = story.Layout.Placements.Add(new Placement { Slide = slide, Width = width, BreakBefore = before }) },
    };

    [Fact]
    public void Flow_fills_rows_then_pages_in_order()
    {
        var story = Story(LayoutMode.Flow, Section("s", [.. Enumerable.Range(1, 13).Select(i => Wide("a" + i))]));

        var pages = Describe(PageLayoutEngine.Layout(story));

        // 80 × 40 slides: two per row, rows at 10, 60, 110, 160, 210 (the sixth would end at 300 > 290).
        Assert.Equal("a1@10,10 80×40 a2@100,10 80×40 a3@10,60 80×40 a4@100,60 80×40 a5@10,110 80×40 a6@100,110 80×40 "
            + "a7@10,160 80×40 a8@100,160 80×40 a9@10,210 80×40 a10@100,210 80×40", pages[0]);
        Assert.Equal("a11@10,10 80×40 a12@100,10 80×40 a13@10,60 80×40", pages[1]);
        Assert.Equal(2, pages.Length);
    }

    [Fact]
    public void Individual_widths_and_aspects_share_rows()
    {
        var story = Story(LayoutMode.Flow, Section("s", Wide("wide"), Wide("tall", 100, 300), Wide("square", 100, 100)));
        story = Placed(Placed(Placed(story, "wide", 100), "tall", 40), "square", 60);

        var pages = Describe(PageLayoutEngine.Layout(story));

        // wide + tall fit (100 + 10 + 40); square starts a new row below the tallest.
        Assert.Equal(["wide@10,10 100×50 tall@120,10 40×120 square@10,140 60×60"], pages);
    }

    [Theory]
    [InlineData(TextAlign.Left, VerticalAlign.Top, "a@10,10 80×40 b@100,10 40×80")]
    [InlineData(TextAlign.Center, VerticalAlign.Middle, "a@35,30 80×40 b@125,10 40×80")]
    [InlineData(TextAlign.Right, VerticalAlign.Bottom, "a@60,50 80×40 b@150,10 40×80")]
    [InlineData(TextAlign.Justify, VerticalAlign.Top, "a@10,10 80×40 b@150,10 40×80")]
    public void Rows_are_aligned(TextAlign x, VerticalAlign y, string expected)
    {
        var story = Placed(Story(LayoutMode.Flow, Section("s", Wide("a"), Wide("b", 100, 200))), "b", 40);
        story = story with { Layout = story.Layout with { AlignX = x, AlignY = y } };

        Assert.Equal([expected], Describe(PageLayoutEngine.Layout(story)));
    }

    [Fact]
    public void Breaks_start_rows_and_pages_without_blank_pages()
    {
        var story = Story(LayoutMode.Flow, Section("s", Wide("a"), Wide("b"), Wide("c"), Wide("d")));
        story = Placed(Placed(Placed(story, "a", before: BreakKind.Page), "b", before: BreakKind.Row), "d", before: BreakKind.Page);

        Assert.Equal(["a@10,10 80×40 b@10,60 80×40 c@100,60 80×40", "d@10,10 80×40"], Describe(PageLayoutEngine.Layout(story)));
    }

    [Fact]
    public void A_section_break_applies_to_its_first_slide_and_the_stronger_break_wins()
    {
        var story = Story(LayoutMode.Flow,
            Section("s1", Wide("a")),
            Section("empty") with { BreakBefore = BreakKind.Page },
            Section("s2", Wide("b"), Wide("c")) with { BreakBefore = BreakKind.Row },
            Section("s3", Wide("d")) with { BreakBefore = BreakKind.Row });
        story = Placed(story, "d", before: BreakKind.Page);

        Assert.Equal(["a@10,10 80×40 b@10,60 80×40 c@100,60 80×40", "d@10,10 80×40"], Describe(PageLayoutEngine.Layout(story)));
    }

    [Fact]
    public void An_oversized_slide_is_placed_alone_and_reported_without_shrinking()
    {
        var story = Placed(Story(LayoutMode.Flow, Section("s", Wide("a"), Wide("big"), Wide("b"))), "big", 250);

        var result = PageLayoutEngine.Layout(story);

        Assert.Equal(["a@10,10 80×40 big@10,60 250×125 b@10,195 80×40"], Describe(result));
        Assert.Equal("big", Assert.Single(result.Warnings).SlideId);
        Assert.True(result.Pages[0].Slides[1].Overflows);
        Assert.Equal(["a", "big", "b"], result.Pages.SelectMany(p => p.Slides).Select(s => s.SlideId));
    }

    [Fact]
    public void The_border_is_outside_the_slide_and_takes_room()
    {
        var story = Story(LayoutMode.Flow, Section("s",
            Wide("a") with { Border = new SlideBorder { Paint = new Paint { Stroke = "#000000", StrokeWidth = 6 } } },
            Wide("b") with { Border = new SlideBorder { Style = "panel" } },
            Wide("none") with { Border = new SlideBorder { Paint = new Paint { StrokeWidth = 20 } } }));

        var slides = PageLayoutEngine.Layout(story).Pages.SelectMany(p => p.Slides).ToArray();

        Assert.Equal(new Rect(10, 10, 92, 52), slides[0].Outer);
        Assert.Equal(new Rect(16, 16, 80, 40), slides[0].Content);
        Assert.Equal(0.4, slides[0].Scale, 6);
        Assert.Equal(83, slides[1].Outer.Width);
        // A width without a color draws nothing.
        Assert.Equal(80, slides[2].Outer.Width);
    }

    [Fact]
    public void Grid_fits_and_centres_slides_in_equal_cells()
    {
        var story = Story(LayoutMode.Grid, Section("s", Wide("a"), Wide("b", 100, 100), Wide("c", 100, 400), Wide("d"), Wide("e")));
        // Individual widths are ignored in a grid and stay in the document.
        story = Placed(story, "a", 500);

        var pages = Describe(PageLayoutEngine.Layout(story));

        // Cells are 85 × 135.
        Assert.Equal("a@10,56.25 85×42.5 b@105,35 85×85 c@35.63,155 33.75×135 d@105,201.25 85×42.5", pages[0]);
        Assert.Equal("e@10,56.25 85×42.5", pages[1]);
    }

    [Fact]
    public void Grid_breaks_move_to_the_next_row_or_page()
    {
        var story = Story(LayoutMode.Grid, Section("s", Wide("a"), Wide("b"), Wide("c"), Wide("d")));
        story = Placed(Placed(Placed(story, "a", before: BreakKind.Row), "b", before: BreakKind.Row), "d", before: BreakKind.Page);

        var result = PageLayoutEngine.Layout(story);

        Assert.Equal(["a b c", "d"], result.Pages.Select(p => string.Join(" ", p.Slides.Select(s => s.SlideId))));
        Assert.Equal(201.25, result.Pages[0].Slides[2].Outer.Y);
        Assert.Equal(105, result.Pages[0].Slides[2].Outer.X, 6);
    }

    [Theory]
    [InlineData(LayoutMode.Flow)]
    [InlineData(LayoutMode.Grid)]
    public void Impossible_spacing_is_reported_and_an_empty_document_has_no_page(LayoutMode mode)
    {
        var story = Story(mode, Section("s", Wide("a")));
        var margins = story with { Layout = story.Layout with { Page = story.Layout.Page with { MarginLeft = 150, MarginRight = 150 } } };

        var result = PageLayoutEngine.Layout(margins);

        Assert.Empty(result.Pages);
        Assert.NotEmpty(result.Warnings);
        Assert.Empty(PageLayoutEngine.Layout(Story(mode, Section("s"))).Pages);
    }

    [Fact]
    public void Page_composition_never_changes_the_slides()
    {
        var story = Story(LayoutMode.Flow, Section("s", Wide("a")));
        var session = DocumentSession.NewStory();
        var changed = new ChangePlacements(["a"]) { SetWidth = true, Width = 150, BreakBefore = BreakKind.Row }.Apply(story);

        Assert.Same(story.Sections[0].Slides[0], changed.Sections[0].Slides[0]);
        Assert.Equal(150, PageLayoutEngine.Layout(changed).Pages[0].Slides[0].Content.Width);
        // Back to the defaults, the placement disappears.
        var reset = new ChangePlacements(["a"]) { SetWidth = true, BreakBefore = BreakKind.None }.Apply(changed);
        Assert.Empty(reset.Layout.Placements);
        Assert.NotNull(session);
    }

    [Fact]
    public void Standard_formats_keep_the_orientation()
    {
        var landscape = PageSizes.WithOrientation(new PageSetup(), landscape: true);

        var a5 = PageSizes.WithFormat(landscape, PageFormat.A5);

        Assert.Equal(new Size(595.276, 419.528), a5.Size);
        Assert.Equal(a5.Size, PageSizes.WithFormat(a5, PageFormat.Custom).Size);
    }
}
