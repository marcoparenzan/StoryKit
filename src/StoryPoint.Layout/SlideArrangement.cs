using System.Collections.Immutable;
using System.Globalization;
using StoryPoint.Model;

namespace StoryPoint.Layout;

public enum ArrangeMode
{
    /// <summary>Equal cells; each item is as large as its cell allows.</summary>
    Grid,
    /// <summary>Items of the same width in rows, as wide as they can be while all fit.</summary>
    Flow,
}

/// <summary>
/// Computes where things of given proportions go on one surface, in order and keeping their proportions. It uses the
/// same engine as the page view, so that both compose in the same way.
/// </summary>
public static class SlideArrangement
{
    private const string Prefix = "item";

    /// <param name="columns">Columns of the grid; zero chooses the number that shows the items largest.</param>
    /// <returns>One frame per item; empty when the margins and spaces leave no room.</returns>
    public static ImmutableArray<Rect> Arrange(Size surface, IReadOnlyList<Size> items, ArrangeMode mode, int columns, double margin, double gap)
    {
        if (items.Count == 0) return [];
        var width = surface.Width - 2 * margin;
        var height = surface.Height - 2 * margin;
        if (!(width > 0 && height > 0) || margin < 0 || gap < 0) return [];

        var story = new Story
        {
            Id = "arrangement",
            Layout = new PageLayout
            {
                Page = new PageSetup
                {
                    Format = PageFormat.Custom, Size = surface,
                    MarginTop = margin, MarginRight = margin, MarginBottom = margin, MarginLeft = margin, GapX = gap, GapY = gap,
                },
                AlignX = TextAlign.Center,
                AlignY = VerticalAlign.Middle,
            },
            Sections =
            [
                new Section
                {
                    Id = "section",
                    Slides = [.. items.Select((size, i) => new Slide { Id = Prefix + i.ToString(CultureInfo.InvariantCulture), Size = size })],
                },
            ],
        };

        if (mode == ArrangeMode.Grid)
        {
            var wanted = columns > 0 ? Math.Min(columns, items.Count) : BestColumns(items, width, height, gap);
            var rows = (items.Count + wanted - 1) / wanted;
            return Frames(PageLayoutEngine.Layout(story with { Layout = story.Layout with { Mode = LayoutMode.Grid, Rows = rows, Columns = wanted } }), items.Count);
        }

        // The widest common width that keeps everything on the surface: more width never needs less room.
        var (low, high) = (0.0, width);
        var best = ImmutableArray<Rect>.Empty;
        for (var step = 0; step < 40; step++)
        {
            var middle = step == 0 ? high : (low + high) / 2;
            var result = PageLayoutEngine.Layout(story with { Layout = story.Layout with { Mode = LayoutMode.Flow, DefaultSlideWidth = middle } });
            if (result.Pages.Length == 1 && result.Warnings.IsEmpty)
            {
                (low, best) = (middle, Frames(result, items.Count));
                if (step == 0) break;
            }
            else high = middle;
        }
        return best;
    }

    /// <summary>
    /// The first place, from the top and then from the left, where a thing of a size fits inside the margins without
    /// touching what is already there; null when there is none.
    /// </summary>
    public static Rect? FreeSpot(Size surface, IReadOnlyList<Rect> taken, Size item, double margin, double gap)
    {
        const double tolerance = 0.01;
        // Where it can start: at the margin, or just after something already placed.
        var columns = taken.Select(r => r.Right + gap).Append(margin).Distinct().Order().ToList();
        var rows = taken.Select(r => r.Bottom + gap).Append(margin).Distinct().Order().ToList();
        foreach (var y in rows.Where(y => y >= margin - tolerance && y + item.Height <= surface.Height - margin + tolerance))
            foreach (var x in columns.Where(x => x >= margin - tolerance && x + item.Width <= surface.Width - margin + tolerance))
                if (taken.All(r => x >= r.Right + gap - tolerance || x + item.Width <= r.X - gap + tolerance
                        || y >= r.Bottom + gap - tolerance || y + item.Height <= r.Y - gap + tolerance))
                    return new Rect(Math.Round(x, 3), Math.Round(y, 3), item.Width, item.Height);
        return null;
    }

    /// <summary>
    /// The number of columns whose areas have the largest product: it favours showing all items large over showing one
    /// of them very large and another very small.
    /// </summary>
    private static int BestColumns(IReadOnlyList<Size> items, double width, double height, double gap)
    {
        var (best, score) = (1, double.NegativeInfinity);
        for (var columns = 1; columns <= items.Count; columns++)
        {
            var rows = (items.Count + columns - 1) / columns;
            var cellWidth = (width - (columns - 1) * gap) / columns;
            var cellHeight = (height - (rows - 1) * gap) / rows;
            if (cellWidth <= 0 || cellHeight <= 0) continue;
            var covered = items.Sum(size =>
            {
                var scale = Math.Min(cellWidth / size.Width, cellHeight / size.Height);
                return Math.Log(size.Width * size.Height * scale * scale);
            });
            if (covered > score + 1e-9) (best, score) = (columns, covered);
        }
        return best;
    }

    private static ImmutableArray<Rect> Frames(LayoutResult result, int count)
    {
        var placed = result.Pages.SelectMany(p => p.Slides).ToDictionary(s => s.SlideId, s => s.Content);
        if (placed.Count != count) return [];
        return [.. Enumerable.Range(0, count).Select(i => Round(placed[Prefix + i.ToString(CultureInfo.InvariantCulture)]))];

        static Rect Round(Rect f) => new(Math.Round(f.X, 3), Math.Round(f.Y, 3), Math.Round(f.Width, 3), Math.Round(f.Height, 3));
    }
}
