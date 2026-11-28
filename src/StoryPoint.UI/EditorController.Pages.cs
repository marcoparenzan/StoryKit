using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;

namespace StoryPoint.UI;

/// <summary>The page view: composition of slides on pages, and export.</summary>
public sealed partial class EditorController
{
    private const double MinimumPageWidth = 10;

    private sealed record PageGesture(string SlideId, double StartX, double StartY, Size Start, double FullWidth)
    {
        public bool Started { get; set; }
        public double Width { get; set; }
    }

    private PageGesture? pageGesture;
    private (Story Story, LayoutResult Result)? composed;

    /// <summary>The pages of the document being shown, including a change being previewed.</summary>
    public LayoutResult Composed
    {
        get
        {
            if (composed is not { } cache || !ReferenceEquals(cache.Story, View)) composed = cache = (View, PageLayoutEngine.Layout(View));
            return cache.Result;
        }
    }

    /// <summary>Screen pixels per point in the page view.</summary>
    public double PageZoom { get; private set; } = 1;

    public void SetPageZoom(double zoom)
    {
        PageZoom = Math.Clamp(zoom, 0.2, 4);
        Notify();
    }

    public void ShowPages()
    {
        if (Mode == EditorMode.Pages) return;
        var current = HasSlide ? Slide.Id : null;
        Reset();
        Mode = EditorMode.Pages;
        slideSelection.Clear();
        if (current is not null) slideSelection.Add(current);
        slideAnchor = current;
        Notify();
    }

    // ───── settings ─────

    /// <summary>Shows what a setting would do, without changing the document.</summary>
    public void PreviewLayout(Func<PageLayout, PageLayout> change)
    {
        preview = new SetPageLayout(change(Session.Story.Layout)).Apply(Session.Story);
        Notify();
    }

    public bool ChangeLayout(Func<PageLayout, PageLayout> change)
    {
        preview = null;
        return Execute("Page layout", new SetPageLayout(change(Session.Story.Layout)));
    }

    public bool ChangePage(Func<PageSetup, PageSetup> change) => ChangeLayout(l => l with { Page = change(l.Page) });

    /// <summary>Width on the page of the selected slides, in points; null goes back to the default.</summary>
    public void SetPageWidth(double? width)
    {
        if (!ChosenSlides.IsEmpty)
            Execute("Width on the page", new ChangePlacements(ChosenSlides)
            {
                SetWidth = true, Width = width is { } w ? Math.Max(w, MinimumPageWidth) : null,
            });
    }

    public void SetPageBreak(BreakKind kind)
    {
        if (!ChosenSlides.IsEmpty) Execute("Break on the page", new ChangePlacements(ChosenSlides) { BreakBefore = kind });
    }

    public bool SetBorder(SlideBorder? border) =>
        !ChosenSlides.IsEmpty && Execute("Slide border", new SetSlideBorder(ChosenSlides, border));

    // ───── pointer and keys ─────

    private void PagePointerDown(PointerInfo p)
    {
        (Message, MessageIsError) = (null, false);
        if (p.TopId is null || Session.Story.FindSlide(p.TopId) is null)
        {
            slideSelection.Clear();
            Notify();
            return;
        }
        if (p.Handle == "resize")
        {
            if (Composed.Pages.SelectMany(x => x.Slides).FirstOrDefault(s => s.SlideId == p.TopId) is not { } placed) return;
            if (!slideSelection.Contains(p.TopId)) ClickSlide(p.TopId, false, false);
            var thickness = (placed.Outer.Width - placed.Content.Width) / 2;
            pageGesture = new PageGesture(p.TopId, p.X, p.Y, new Size(placed.Content.Width, placed.Content.Height),
                Composed.ContentArea.Width - 2 * thickness);
            Notify();
        }
        else ClickSlide(p.TopId, p.Ctrl, p.Shift);
    }

    private void PagePointerMove(PointerInfo p)
    {
        if (pageGesture is not { } g) return;
        var (dx, dy) = (p.X - g.StartX, p.Y - g.StartY);
        if (!g.Started && Math.Max(Math.Abs(dx), Math.Abs(dy)) * p.Scale < DragPixels) return;
        g.Started = true;
        // The proportions are fixed, so the direction dragged further decides the size.
        var factor = Math.Abs(dx / g.Start.Width) >= Math.Abs(dy / g.Start.Height) ? 1 + dx / g.Start.Width : 1 + dy / g.Start.Height;
        var width = Math.Max(g.Start.Width * factor, MinimumPageWidth);
        // The full width is taken exactly; other widths are rounded to a thousandth of a point.
        var snapped = !p.Alt && Math.Abs(width - g.FullWidth) * p.Scale <= SnapPixels;
        g.Width = snapped ? g.FullWidth : Math.Round(width, 3);
        preview = new ChangePlacements([g.SlideId]) { SetWidth = true, Width = g.Width }.Apply(Session.Story);
        Notify();
    }

    private void PagePointerUp(PointerInfo p)
    {
        if (pageGesture is not { } g) return;
        PagePointerMove(p);
        (pageGesture, preview) = (null, null);
        if (g.Started) Execute("Resize on the page", new ChangePlacements([g.SlideId]) { SetWidth = true, Width = g.Width });
        else Notify();
    }

    private bool PagesKey(KeyInfo key)
    {
        switch (key.Key.Length == 1 ? key.Key.ToLowerInvariant() : key.Key, key.Ctrl)
        {
            case ("Escape", _): pageGesture = null; preview = null; slideSelection.Clear(); Notify(); return true;
            case ("z", true) when key.Shift: Redo(); return true;
            case ("z", true): Undo(); return true;
            case ("y", true): Redo(); return true;
            case ("a", true): SelectAllSlides(); return true;
            default: return false;
        }
    }

    // ───── export ─────

    /// <summary>Writes the stored document as a PDF; null when it cannot be done, with the reason in the message.</summary>
    public PdfResult? ExportPdf(IPdfExporter exporter)
    {
        PdfResult? result = null;
        try
        {
            result = exporter.Export(Session.Story, Session.Content);
        }
        catch (InvalidOperationException e)
        {
            Report(e.Message, error: true);
            return null;
        }
        var summary = $"Exported {result.Pages} page(s).";
        Report(result.Warnings.Count == 0 ? summary : $"{summary} {string.Join(" ", result.Warnings)}", result.Warnings.Count > 0);
        return result;
    }
}
