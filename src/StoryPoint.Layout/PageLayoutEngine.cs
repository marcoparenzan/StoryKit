using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Layout;

/// <summary>
/// Where one slide goes on a page, in points. <see cref="Content"/> is the slide surface; <see cref="Outer"/> adds
/// the border around it. <see cref="Scale"/> converts slide units into points.
/// </summary>
public sealed record PlacedSlide(string SlideId, Rect Outer, Rect Content, double Scale, Paint Border, bool Overflows);

public sealed record LayoutPage(ImmutableArray<PlacedSlide> Slides);

/// <param name="SlideId">The slide concerned, when there is one.</param>
public sealed record LayoutWarning(string? SlideId, string Message);

public sealed record LayoutResult(Size PageSize, Rect ContentArea, ImmutableArray<LayoutPage> Pages, ImmutableArray<LayoutWarning> Warnings);

/// <summary>
/// Composes slides on pages. A pure function of the document, used both by the page view and by the PDF export. It never
/// reorders slides and never changes their internal coordinates.
/// </summary>
public static class PageLayoutEngine
{
    private const double Tolerance = 0.01;

    private sealed record Item(Slide Slide, double Width, double Height, double Scale, Paint Border, double BorderWidth, BreakKind Break)
    {
        public double OuterWidth => Width + 2 * BorderWidth;
        public double OuterHeight => Height + 2 * BorderWidth;
    }

    /// <summary>The border a slide has on the page: its shared style with the local values on top.</summary>
    public static Paint BorderOf(Styles styles, Slide slide) =>
        slide.Border is not { } border
            ? Paint.None
            : (styles.SlideBorders.FirstOrDefault(s => s.Id == border.Style)?.Paint ?? Paint.None).With(border.Paint);

    /// <summary>The width the border takes on each side; zero when no border is drawn.</summary>
    public static double BorderWidth(Paint border) =>
        border.Stroke is null or "#00000000" ? 0 : Math.Max(border.StrokeWidth ?? 1, 0);

    public static LayoutResult Layout(Story story)
    {
        var layout = story.Layout;
        var page = layout.Page;
        var area = new Rect(page.MarginLeft, page.MarginTop,
            page.Size.Width - page.MarginLeft - page.MarginRight, page.Size.Height - page.MarginTop - page.MarginBottom);
        var warnings = ImmutableArray.CreateBuilder<LayoutWarning>();
        if (area.Width <= 0 || area.Height <= 0)
        {
            warnings.Add(new LayoutWarning(null, "The margins leave no room on the page."));
            return new LayoutResult(page.Size, area, [], warnings.ToImmutable());
        }

        var pages = layout.Mode == LayoutMode.Grid ? Grid(story, area, warnings) : Flow(story, area, warnings);
        return new LayoutResult(page.Size, area, pages, warnings.ToImmutable());
    }

    /// <summary>Slides in reading order with the break wanted before each: its own or its section's, whichever is stronger.</summary>
    private static IEnumerable<(Slide Slide, Placement? Placement, BreakKind Break)> Sequence(Story story)
    {
        var placements = story.Layout.Placements.ToDictionary(p => p.Slide);
        foreach (var section in story.Sections)
            for (var i = 0; i < section.Slides.Length; i++)
            {
                var slide = section.Slides[i];
                var placement = placements.GetValueOrDefault(slide.Id);
                var own = placement?.BreakBefore ?? BreakKind.None;
                var fromSection = i == 0 ? section.BreakBefore : BreakKind.None;
                yield return (slide, placement, own > fromSection ? own : fromSection);
            }
    }

    // ───── flow ─────

    private static ImmutableArray<LayoutPage> Flow(Story story, Rect area, ImmutableArray<LayoutWarning>.Builder warnings)
    {
        var layout = story.Layout;
        var (gapX, gapY) = (layout.Page.GapX, layout.Page.GapY);
        var pages = new List<LayoutPage>();
        var onPage = new List<PlacedSlide>();
        var row = new List<Item>();
        double used = 0, rowWidth = 0;

        void ClosePage()
        {
            if (onPage.Count > 0) pages.Add(new LayoutPage([.. onPage]));
            onPage.Clear();
            used = 0;
        }

        void CloseRow()
        {
            if (row.Count == 0) return;
            var height = row.Max(i => i.OuterHeight);
            if (onPage.Count > 0 && used + gapY + height > area.Height + Tolerance) ClosePage();
            var y = area.Y + used + (onPage.Count > 0 ? gapY : 0);
            var free = Math.Max(area.Width - rowWidth, 0);
            var x = area.X + layout.AlignX switch { TextAlign.Center => free / 2, TextAlign.Right => free, _ => 0 };
            var extra = layout.AlignX == TextAlign.Justify && row.Count > 1 ? free / (row.Count - 1) : 0;
            foreach (var item in row)
            {
                var slack = height - item.OuterHeight;
                var top = y + layout.AlignY switch { VerticalAlign.Middle => slack / 2, VerticalAlign.Bottom => slack, _ => 0 };
                var overflows = item.OuterWidth > area.Width + Tolerance || item.OuterHeight > area.Height + Tolerance;
                onPage.Add(Place(item, x, top, overflows));
                if (overflows) warnings.Add(Overflow(item.Slide));
                x += item.OuterWidth + gapX + extra;
            }
            used = y - area.Y + height;
            row.Clear();
            rowWidth = 0;
        }

        foreach (var (slide, placement, wanted) in Sequence(story))
        {
            var border = BorderOf(story.Styles, slide);
            var width = placement?.Width ?? layout.DefaultSlideWidth;
            var scale = width / slide.Size.Width;
            var item = new Item(slide, width, slide.Size.Height * scale, scale, border, BorderWidth(border), wanted);

            if (wanted == BreakKind.Page)
            {
                CloseRow();
                ClosePage();
            }
            else if (wanted == BreakKind.Row || (row.Count > 0 && rowWidth + gapX + item.OuterWidth > area.Width + Tolerance))
                CloseRow();

            rowWidth += (row.Count > 0 ? gapX : 0) + item.OuterWidth;
            row.Add(item);
        }
        CloseRow();
        ClosePage();
        return [.. pages];
    }

    // ───── grid ─────

    private static ImmutableArray<LayoutPage> Grid(Story story, Rect area, ImmutableArray<LayoutWarning>.Builder warnings)
    {
        var layout = story.Layout;
        var (rows, columns) = (layout.Rows, layout.Columns);
        var cellWidth = (area.Width - (columns - 1) * layout.Page.GapX) / columns;
        var cellHeight = (area.Height - (rows - 1) * layout.Page.GapY) / rows;
        if (cellWidth <= 0 || cellHeight <= 0)
        {
            warnings.Add(new LayoutWarning(null, "The spacing leaves no room for the grid cells."));
            return [];
        }

        var pages = new List<LayoutPage>();
        var onPage = new List<PlacedSlide>();
        var cell = 0;

        void ClosePage()
        {
            if (onPage.Count > 0) pages.Add(new LayoutPage([.. onPage]));
            onPage.Clear();
            cell = 0;
        }

        foreach (var (slide, _, wanted) in Sequence(story))
        {
            if (wanted == BreakKind.Page && cell > 0) ClosePage();
            else if (wanted == BreakKind.Row && cell % columns != 0) cell += columns - cell % columns;
            if (cell >= rows * columns) ClosePage();

            var border = BorderOf(story.Styles, slide);
            var thickness = BorderWidth(border);
            var scale = Math.Min((cellWidth - 2 * thickness) / slide.Size.Width, (cellHeight - 2 * thickness) / slide.Size.Height);
            var fits = scale > 0;
            if (!fits)
            {
                scale = Math.Min(cellWidth / slide.Size.Width, cellHeight / slide.Size.Height);
                warnings.Add(new LayoutWarning(slide.Id, $"The border of '{slide.Title}' does not leave room for the slide."));
                (border, thickness) = (Paint.None, 0);
            }
            var item = new Item(slide, slide.Size.Width * scale, slide.Size.Height * scale, scale, border, thickness, wanted);
            var left = area.X + cell % columns * (cellWidth + layout.Page.GapX) + (cellWidth - item.OuterWidth) / 2;
            var top = area.Y + cell / columns * (cellHeight + layout.Page.GapY) + (cellHeight - item.OuterHeight) / 2;
            onPage.Add(Place(item, left, top, !fits));
            cell++;
        }
        ClosePage();
        return [.. pages];
    }

    private static PlacedSlide Place(Item item, double x, double y, bool overflows) => new(
        item.Slide.Id,
        new Rect(x, y, item.OuterWidth, item.OuterHeight),
        new Rect(x + item.BorderWidth, y + item.BorderWidth, item.Width, item.Height),
        item.Scale, item.Border, overflows);

    private static LayoutWarning Overflow(Slide slide) => new(slide.Id, $"'{slide.Title}' does not fit inside the margins.");
}

/// <summary>Standard page sizes in points, portrait.</summary>
public static class PageSizes
{
    public const double PointsPerMillimetre = 72 / 25.4;

    public static Size Of(PageFormat format) => format switch
    {
        PageFormat.A3 => new(841.89, 1190.551),
        PageFormat.A5 => new(419.528, 595.276),
        _ => new(595.276, 841.89),
    };

    /// <summary>The setup with another format, keeping the orientation. A custom format keeps the size.</summary>
    public static PageSetup WithFormat(PageSetup page, PageFormat format)
    {
        if (format == PageFormat.Custom) return page with { Format = format };
        var size = Of(format);
        var landscape = page.Size.Width > page.Size.Height;
        return page with { Format = format, Size = landscape ? new Size(size.Height, size.Width) : size };
    }

    public static PageSetup WithOrientation(PageSetup page, bool landscape) =>
        (page.Size.Width > page.Size.Height) == landscape ? page : page with { Size = new Size(page.Size.Height, page.Size.Width) };
}
