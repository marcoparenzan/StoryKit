using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>Page, mode, grid and flow settings. Placements of single slides are kept as they are.</summary>
public sealed record SetPageLayout(PageLayout Layout) : ICommand
{
    public Story Apply(Story story)
    {
        var next = Layout with { Placements = story.Layout.Placements };
        return next == story.Layout ? story : story with { Layout = next };
    }
}

/// <summary>Sets or removes the page width and the break of slides. A placement with nothing to say is removed.</summary>
public sealed record ChangePlacements(ImmutableArray<string> SlideIds) : ICommand
{
    /// <summary>Set to change the width; <see cref="Width"/> null means the default width.</summary>
    public bool SetWidth { get; init; }
    public double? Width { get; init; }
    public BreakKind? BreakBefore { get; init; }

    public Story Apply(Story story)
    {
        if (Width is <= 0) throw new CommandException("A slide needs a positive width on the page.");
        var placements = story.Layout.Placements;
        foreach (var id in SlideIds)
        {
            Require.Slide(story, id);
            var current = placements.FirstOrDefault(p => p.Slide == id);
            var next = current ?? new Placement { Slide = id };
            if (SetWidth) next = next with { Width = Width };
            if (BreakBefore is { } kind) next = next with { BreakBefore = kind };
            if (next.Width is null && next.BreakBefore == BreakKind.None)
            {
                if (current is not null) placements = placements.Remove(current);
            }
            else if (current is null) placements = placements.Add(next);
            else if (next != current) placements = placements.Replace(current, next);
        }
        return placements == story.Layout.Placements ? story : story with { Layout = story.Layout with { Placements = placements } };
    }
}

/// <summary>The border slides have on the page; null removes it.</summary>
public sealed record SetSlideBorder(ImmutableArray<string> SlideIds, SlideBorder? Border) : ICommand
{
    public Story Apply(Story story)
    {
        foreach (var id in SlideIds)
        {
            var slide = Require.Slide(story, id);
            if (slide.Border != Border) story = story.ReplaceSlide(id, s => s with { Border = Border });
        }
        return story;
    }
}

public sealed record PutSlideBorderStyle(ShapeStyle Style) : ICommand
{
    public Story Apply(Story story) =>
        story with { Styles = story.Styles with { SlideBorders = PutColor.Put(story.Styles.SlideBorders, Style, s => s.Id) } };
}

/// <summary>What surrounds a slide during a presentation.</summary>
public sealed record SetPresentation(Presentation Presentation) : ICommand
{
    public Story Apply(Story story) => story.Presentation == Presentation ? story : story with { Presentation = Presentation };
}
