using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

public sealed record SetDocumentTitle(string Title) : ICommand
{
    public Story Apply(Story story) => story with { Metadata = story.Metadata with { Title = Title } };
}

public sealed record SetDefaultSlideSize(Size Size) : ICommand
{
    public Story Apply(Story story) => story with { Metadata = story.Metadata with { DefaultSlideSize = Size } };
}

/// <summary>Inserts a slide after another one, or at the end of the last section.</summary>
public sealed record AddSlide(Slide Slide) : ICommand
{
    public string? AfterSlideId { get; init; }

    public Story Apply(Story story)
    {
        if (story.Sections.IsEmpty) throw new CommandException("The document has no section.");
        var index = AfterSlideId is null ? story.Sections.Length - 1
            : story.Sections.IndexOf(story.SectionOf(AfterSlideId) ?? throw new CommandException($"There is no slide '{AfterSlideId}'."));
        var section = story.Sections[index];
        var position = AfterSlideId is null ? section.Slides.Length
            : section.Slides.IndexOf(section.Slides.First(s => s.Id == AfterSlideId)) + 1;
        return story with { Sections = story.Sections.SetItem(index, section with { Slides = section.Slides.Insert(position, Slide) }) };
    }
}

public sealed record DeleteSlides(ImmutableArray<string> Ids) : ICommand
{
    public Story Apply(Story story)
    {
        foreach (var id in Ids) Require.Slide(story, id);
        var gone = Ids.ToHashSet(StringComparer.Ordinal);
        return story with
        {
            Sections = [.. story.Sections.Select(s => s.Slides.Any(x => gone.Contains(x.Id)) ? s with { Slides = s.Slides.RemoveAll(x => gone.Contains(x.Id)) } : s)],
            Layout = story.Layout with { Placements = story.Layout.Placements.RemoveAll(p => gone.Contains(p.Slide)) },
            Rules = story.Rules.RemoveAll(r => r.Scope == RuleScope.Slide && r.Target is not null && gone.Contains(r.Target)),
        };
    }
}

/// <summary>Moves a slide one place earlier (-1) or later (+1) in the reading order, crossing section borders.</summary>
public sealed record ShiftSlide(string SlideId, int Offset) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.Slide(story, SlideId);
        var sections = story.Sections.ToList();
        var s = sections.FindIndex(x => x.Slides.Contains(slide));
        var i = sections[s].Slides.IndexOf(slide);
        var target = i + Math.Sign(Offset);

        if (target >= 0 && target < sections[s].Slides.Length)
            sections[s] = sections[s] with { Slides = sections[s].Slides.RemoveAt(i).Insert(target, slide) };
        else
        {
            var other = s + Math.Sign(Offset);
            if (other < 0 || other >= sections.Count) return story;
            sections[s] = sections[s] with { Slides = sections[s].Slides.RemoveAt(i) };
            sections[other] = sections[other] with { Slides = sections[other].Slides.Insert(Offset < 0 ? sections[other].Slides.Length : 0, slide) };
        }
        return story with { Sections = [.. sections] };
    }
}

/// <summary>Title, background and border of a slide.</summary>
public sealed record SetSlideProperties(string SlideId, string Title, SlideBackground? Background, SlideBorder? Border) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Slide(story, SlideId);
        return story.ReplaceSlide(SlideId, s => s with { Title = Title, Background = Background, Border = Border });
    }
}

public enum ResizeMode
{
    /// <summary>Objects keep their coordinates and sizes.</summary>
    Keep,
    /// <summary>Everything is scaled by the same factor and centred in the new surface.</summary>
    Scale,
}

public sealed record ResizeSlide(string SlideId, Size Size, ResizeMode Mode) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.Slide(story, SlideId);
        if (Size.Width <= 0 || Size.Height <= 0) throw new CommandException("A slide needs a positive size.");
        if (Mode == ResizeMode.Keep) return story.ReplaceSlide(SlideId, s => s with { Size = Size });

        var factor = Math.Min(Size.Width / slide.Size.Width, Size.Height / slide.Size.Height);
        var dx = (Size.Width - slide.Size.Width * factor) / 2;
        var dy = (Size.Height - slide.Size.Height * factor) / 2;
        var topLevel = slide.Objects.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);

        double Key(Animate a, double value) => a.Property switch
        {
            AnimatedProperty.X => value * factor + (topLevel.Contains(a.Target) ? dx : 0),
            AnimatedProperty.Y => value * factor + (topLevel.Contains(a.Target) ? dy : 0),
            AnimatedProperty.Width or AnimatedProperty.Height => value * factor,
            _ => value,
        };

        return story.ReplaceSlide(SlideId, s => s with
        {
            Size = Size,
            Objects = [.. s.Objects.Select(o => Scale(story.Styles, o, factor, dx, dy))],
            Timeline = [.. s.Timeline.Select(q => q with
            {
                Steps = [.. q.Steps.Select(step => step with
                {
                    Animations = [.. step.Animations.Select(a => a with { Keys = [.. a.Keys.Select(k => k with { Value = Key(a, k.Value) })] })],
                })],
            })],
        });
    }

    /// <summary>Scales one object. Sizes inherited from a shared style become local overrides, so the style is not touched.</summary>
    internal static VisualObject Scale(Styles styles, VisualObject o, double f, double dx, double dy)
    {
        var frame = new Rect(o.Frame.X * f + dx, o.Frame.Y * f + dy, o.Frame.Width * f, o.Frame.Height * f);

        Paint PaintBy(Paint local)
        {
            var effective = (styles.ShapeStyle(o.Style)?.Paint ?? Paint.None).With(local);
            return local with
            {
                StrokeWidth = effective.StrokeWidth * f ?? (effective.Stroke is null ? null : f),
                CornerRadius = effective.CornerRadius * f,
            };
        }
        TextProps TextBy(TextProps local, double fallback) =>
            local with { Size = ((styles.TextStyle(o.Style)?.Props.Size) is var shared && local.Size is { } own ? own : shared ?? fallback) * f };

        o = o with { Frame = frame };
        return o switch
        {
            TextObject t => t with
            {
                Props = TextBy(t.Props, TextDefaults.Size),
                Paint = t.Paint with { StrokeWidth = t.Paint.StrokeWidth * f, CornerRadius = t.Paint.CornerRadius * f },
                Body = t.Body with
                {
                    Paragraphs = [.. t.Body.Paragraphs.Select(p => p with
                    {
                        SpaceBefore = p.SpaceBefore * f, SpaceAfter = p.SpaceAfter * f,
                        Runs = [.. p.Runs.Select(r => r.Props.Size is { } size ? r with { Props = r.Props with { Size = size * f } } : r)],
                    })],
                },
            },
            CodeObject c => c with { Props = TextBy(c.Props, TextDefaults.CodeSize) },
            ShapeObject s => s with { Paint = PaintBy(s.Paint) },
            LineObject l => l with { Paint = PaintBy(l.Paint) },
            ImageObject i => i with { Paint = i.Paint with { StrokeWidth = i.Paint.StrokeWidth * f, CornerRadius = i.Paint.CornerRadius * f } },
            SlideObject s => s with { Paint = PaintBy(s.Paint) },
            GroupObject g => g with { Children = [.. g.Children.Select(c => Scale(styles, c, f, 0, 0))] },
            _ => o,
        };
    }
}

public sealed record AddResource(Resource Resource) : ICommand
{
    public Story Apply(Story story) => story with { Resources = story.Resources.Add(Resource) };
}

/// <summary>Adds or replaces a shared palette color.</summary>
public sealed record PutColor(NamedColor Color) : ICommand
{
    public Story Apply(Story story) => story with { Styles = story.Styles with { Colors = Put(story.Styles.Colors, Color, c => c.Id) } };

    internal static ImmutableArray<T> Put<T>(ImmutableArray<T> items, T item, Func<T, string> id)
    {
        for (var i = 0; i < items.Length; i++)
            if (id(items[i]) == id(item)) return items.SetItem(i, item);
        return items.Add(item);
    }
}

public sealed record PutTextStyle(TextStyle Style) : ICommand
{
    public Story Apply(Story story) => story with { Styles = story.Styles with { Text = PutColor.Put(story.Styles.Text, Style, s => s.Id) } };
}

public sealed record PutShapeStyle(ShapeStyle Style) : ICommand
{
    public Story Apply(Story story) => story with { Styles = story.Styles with { Shapes = PutColor.Put(story.Styles.Shapes, Style, s => s.Id) } };
}
