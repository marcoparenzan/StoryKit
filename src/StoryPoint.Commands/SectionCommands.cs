using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

internal static class Sections
{
    public static int IndexOf(Story story, string id)
    {
        for (var i = 0; i < story.Sections.Length; i++)
            if (story.Sections[i].Id == id) return i;
        throw new CommandException($"There is no section '{id}'.");
    }
}

/// <summary>Adds an empty section after another one, or at the end.</summary>
public sealed record AddSection(string Id, string Name) : ICommand
{
    public string? AfterSectionId { get; init; }

    public Story Apply(Story story)
    {
        var position = AfterSectionId is null ? story.Sections.Length : Sections.IndexOf(story, AfterSectionId) + 1;
        return story with { Sections = story.Sections.Insert(position, new Section { Id = Id, Name = Name }) };
    }
}

/// <summary>Name, collapsed state and effect on the page layout. Null values are left as they are.</summary>
public sealed record SetSection(string Id) : ICommand
{
    public string? Name { get; init; }
    public bool? Collapsed { get; init; }
    public BreakKind? BreakBefore { get; init; }

    public Story Apply(Story story)
    {
        var index = Sections.IndexOf(story, Id);
        var section = story.Sections[index];
        var changed = section with
        {
            Name = Name ?? section.Name, Collapsed = Collapsed ?? section.Collapsed, BreakBefore = BreakBefore ?? section.BreakBefore,
        };
        return changed == section ? story : story with { Sections = story.Sections.SetItem(index, changed) };
    }
}

/// <summary>Moves a section, with its slides, one place earlier (-1) or later (+1).</summary>
public sealed record ShiftSection(string Id, int Offset) : ICommand
{
    public Story Apply(Story story)
    {
        var index = Sections.IndexOf(story, Id);
        var target = index + Math.Sign(Offset);
        if (target < 0 || target >= story.Sections.Length || target == index) return story;
        var section = story.Sections[index];
        return story with { Sections = story.Sections.RemoveAt(index).Insert(target, section) };
    }
}

/// <summary>
/// Removes a section. Its slides either join the previous section (the next one for the first section), keeping the
/// reading order, or are removed with it. A document keeps at least one section.
/// </summary>
public sealed record DeleteSection(string Id, bool KeepSlides) : ICommand
{
    public Story Apply(Story story)
    {
        var index = Sections.IndexOf(story, Id);
        if (story.Sections.Length == 1) throw new CommandException("A document needs at least one section.");
        var section = story.Sections[index];

        if (KeepSlides)
        {
            var sections = story.Sections;
            if (index > 0) sections = sections.SetItem(index - 1, sections[index - 1] with { Slides = sections[index - 1].Slides.AddRange(section.Slides) });
            else sections = sections.SetItem(1, sections[1] with { Slides = section.Slides.AddRange(sections[1].Slides) });
            story = story with { Sections = sections.RemoveAt(index) };
        }
        else
        {
            if (!section.Slides.IsEmpty) story = new DeleteSlides([.. section.Slides.Select(s => s.Id)]).Apply(story);
            story = story with { Sections = story.Sections.RemoveAt(index) };
        }
        return story with { Rules = story.Rules.RemoveAll(r => r.Scope == RuleScope.Section && r.Target == Id) };
    }
}

/// <summary>
/// Moves slides into a section, before a given slide or at its end. The moved slides keep their relative order.
/// </summary>
public sealed record MoveSlides(ImmutableArray<string> Ids, string SectionId) : ICommand
{
    public string? BeforeSlideId { get; init; }

    public Story Apply(Story story)
    {
        foreach (var id in Ids) Require.Slide(story, id);
        var moving = Ids.ToHashSet(StringComparer.Ordinal);
        var index = Sections.IndexOf(story, SectionId);
        var target = story.Sections[index].Slides;

        // The insertion point is the first slide from the requested one onwards that stays where it is.
        string? anchor = null;
        if (BeforeSlideId is not null)
        {
            var start = target.IndexOf(target.FirstOrDefault(s => s.Id == BeforeSlideId)
                ?? throw new CommandException($"'{BeforeSlideId}' is not in that section."));
            anchor = target.Skip(start).FirstOrDefault(s => !moving.Contains(s.Id))?.Id;
        }

        var moved = story.Slides.Where(s => moving.Contains(s.Id)).ToImmutableArray();
        var sections = story.Sections
            .Select(s => s.Slides.Any(x => moving.Contains(x.Id)) ? s with { Slides = s.Slides.RemoveAll(x => moving.Contains(x.Id)) } : s)
            .ToArray();
        var rest = sections[index].Slides;
        var position = anchor is null ? rest.Length : rest.IndexOf(rest.First(s => s.Id == anchor));
        var result = rest.InsertRange(position, moved);
        // Moving slides to where they already are changes nothing.
        sections[index] = result.SequenceEqual(story.Sections[index].Slides) ? story.Sections[index] : sections[index] with { Slides = result };

        var unchanged = sections.Select((s, i) => s.Slides.SequenceEqual(story.Sections[i].Slides)).All(same => same);
        return unchanged ? story : story with { Sections = [.. sections] };
    }
}

/// <summary>Size on the page and break before one slide.</summary>
public sealed record PutPlacement(Placement Placement) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Slide(story, Placement.Slide);
        return story with
        {
            Layout = story.Layout with { Placements = PutColor.Put(story.Layout.Placements, Placement, p => p.Slide) },
        };
    }
}

/// <summary>The description and the notes of a slide. Null removes them.</summary>
public sealed record SetSlideTexts(string SlideId, RichText? Description, RichText? Notes) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.Slide(story, SlideId);
        return slide.Description == Description && slide.Notes == Notes
            ? story
            : story.ReplaceSlide(SlideId, s => s with { Description = Description, Notes = Notes });
    }
}

/// <summary>What an object means. Null removes the information.</summary>
public sealed record SetSemantics(string Id, Semantics? Semantics) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, [Id], o => o with { Semantics = Semantics });
}

public sealed record PutRule(Rule Rule) : ICommand
{
    public Story Apply(Story story) => story with { Rules = PutColor.Put(story.Rules, Rule, r => r.Id) };
}

public sealed record DeleteRule(string Id) : ICommand
{
    public Story Apply(Story story)
    {
        if (story.Rules.All(r => r.Id != Id)) throw new CommandException($"There is no rule '{Id}'.");
        return story with { Rules = story.Rules.RemoveAll(r => r.Id == Id) };
    }
}

/// <summary>
/// Gives objects a shared style and drops the object-level overrides it replaces. Formatting of single runs inside
/// text is kept.
/// </summary>
public sealed record UseStyle(ImmutableArray<string> Ids, string Style) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, Ids, o => o switch
    {
        TextObject t => t.Style == Style && t.Props == TextProps.None ? t : t with { Style = Style, Props = TextProps.None },
        CodeObject c => c.Style == Style && c.Props == TextProps.None ? c : c with { Style = Style, Props = TextProps.None },
        ShapeObject s => s.Style == Style && s.Paint == Paint.None ? s : s with { Style = Style, Paint = Paint.None },
        LineObject l => l.Style == Style && l.Paint == Paint.None ? l : l with { Style = Style, Paint = Paint.None },
        ImageObject i => i.Style == Style && i.Paint == Paint.None ? i : i with { Style = Style, Paint = Paint.None },
        SlideObject s => s.Style == Style && s.Paint == Paint.None ? s : s with { Style = Style, Paint = Paint.None },
        _ => o,
    });
}
