using System.Collections.Immutable;
using StoryPoint.Geometry;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>Adds objects in front of the others.</summary>
public sealed record AddObjects(string SlideId, ImmutableArray<VisualObject> Objects) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Slide(story, SlideId);
        return story.ReplaceSlide(SlideId, s => s with { Objects = s.Objects.AddRange(Objects) });
    }
}

/// <summary>Removes objects together with the relations and animations that point to them.</summary>
public sealed record DeleteObjects(ImmutableArray<string> Ids) : ICommand
{
    public Story Apply(Story story)
    {
        foreach (var id in Ids) Require.Object(story, id);
        var removed = Ids.ToHashSet(StringComparer.Ordinal);
        foreach (var slide in story.Slides.Where(s => s.Objects.Flatten().Any(o => removed.Contains(o.Id))).ToArray())
        {
            var objects = Tree.Rewrite(slide.Objects, o =>
            {
                if (removed.Contains(o.Id)) return null;
                if (o is not GroupObject group) return o;
                // A group with nothing left disappears too; otherwise its frame follows what remains.
                if (group.Children.IsEmpty) { removed.Add(group.Id); return null; }
                return group.Children.Any(c => removed.Contains(c.Id)) ? group : Groups.Fit(group);
            });
            // Descendants of removed groups are gone as well.
            var left = objects.Flatten().Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
            removed.UnionWith(slide.Objects.Flatten().Select(o => o.Id).Where(id => !left.Contains(id)));
            story = story.ReplaceSlide(slide.Id, s => s with { Objects = objects });
        }
        return References.Remove(story, removed);
    }
}

/// <summary>Drops references to objects that no longer exist.</summary>
internal static class References
{
    public static Story Remove(Story story, IReadOnlySet<string> gone)
    {
        foreach (var slide in story.Slides.ToArray())
        {
            var objects = Tree.Rewrite(slide.Objects, o =>
            {
                if (o.Semantics is { } semantics && semantics.Relations.Any(r => gone.Contains(r.Target)))
                    o = o with { Semantics = semantics with { Relations = semantics.Relations.RemoveAll(r => gone.Contains(r.Target)) } };
                if (o is CodeObject { Run.Output: { } output } code && gone.Contains(output))
                    o = code with { Run = code.Run! with { Output = null } };
                return o;
            });
            var timeline = slide.Timeline;
            if (timeline.SelectMany(q => q.Steps).SelectMany(s => s.Animations).Any(a => gone.Contains(a.Target)))
                timeline = [.. timeline
                    .Select(q => q with
                    {
                        Steps = [.. q.Steps
                            .Select(step => step with { Animations = step.Animations.RemoveAll(a => gone.Contains(a.Target)) })
                            .Where(step => !step.Animations.IsEmpty)],
                    })
                    .Where(q => !q.Steps.IsEmpty)];
            if (objects != slide.Objects || timeline != slide.Timeline)
                story = story.ReplaceSlide(slide.Id, s => s with { Objects = objects, Timeline = timeline });
        }
        return story;
    }
}

public sealed record FrameChange(string Id, Rect Frame, double Rotation);

/// <summary>
/// Moves, resizes and rotates. The children of a resized group are resized with it, and a group follows children
/// that are moved inside it.
/// </summary>
public sealed record SetFrames(ImmutableArray<FrameChange> Changes) : ICommand
{
    public Story Apply(Story story)
    {
        var byId = Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var changed = Require.Change(story, [.. byId.Keys], o =>
        {
            var change = byId[o.Id];
            var rotation = ((change.Rotation % 360) + 360) % 360;
            if (change.Frame == o.Frame && rotation == o.Rotation) return o;
            if (o is GroupObject group && (change.Frame.Width != o.Frame.Width || change.Frame.Height != o.Frame.Height))
            {
                var sx = o.Frame.Width > 0 ? change.Frame.Width / o.Frame.Width : 1;
                var sy = o.Frame.Height > 0 ? change.Frame.Height / o.Frame.Height : 1;
                o = group with { Children = Groups.Scale(group.Children, sx, sy) };
            }
            return o with { Frame = change.Frame, Rotation = rotation };
        });

        foreach (var slide in changed.Slides.ToArray())
        {
            // Only groups that contain a changed child are refitted; the inner ones come first.
            var objects = Tree.Rewrite(slide.Objects, o =>
                o is GroupObject g && g.Children.Flatten().Any(c => byId.ContainsKey(c.Id)) ? Groups.Fit(g) : o);
            if (objects != slide.Objects) changed = changed.ReplaceSlide(slide.Id, s => s with { Objects = objects });
        }
        return changed;
    }
}

public sealed record MoveObjects(ImmutableArray<string> Ids, double Dx, double Dy) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, Ids, o => o with { Frame = o.Frame.Translate(Dx, Dy) });
}

/// <summary>Opacity, fill, border and shared style. A property of <see cref="Paint"/> that is null is left as it is.</summary>
public sealed record SetAppearance(ImmutableArray<string> Ids) : ICommand
{
    public double? Opacity { get; init; }
    public Paint? Paint { get; init; }
    /// <summary>Set to apply <see cref="Style"/>, which may be null to detach the object from its style.</summary>
    public bool SetStyle { get; init; }
    public string? Style { get; init; }

    public Story Apply(Story story)
    {
        if (Opacity is < 0 or > 1) throw new CommandException("Opacity must be between 0 and 1.");
        return Require.Change(story, Ids, o =>
        {
            if (Opacity is { } opacity) o = o with { Opacity = opacity };
            if (SetStyle) o = Styled(o, Style);
            return Paint is { } paint ? Painted(o, paint) : o;
        });
    }

    private static VisualObject Painted(VisualObject o, Paint paint) => o switch
    {
        ShapeObject s => s with { Paint = s.Paint.With(paint) },
        LineObject l => l with { Paint = l.Paint.With(paint) },
        ImageObject i => i with { Paint = i.Paint.With(paint) },
        TextObject t => t with { Paint = t.Paint.With(paint) },
        SlideObject s => s with { Paint = s.Paint.With(paint) },
        GroupObject g => g with { Children = [.. g.Children.Select(c => Painted(c, paint))] },
        _ => o,
    };

    /// <summary>Applying a style removes the local values it defines.</summary>
    private VisualObject Styled(VisualObject o, string? style) => o switch
    {
        _ when style is null => o with { Style = null },
        TextObject t => t with
        {
            Style = style, Props = TextProps.None,
            Body = t.Body with { Paragraphs = [.. t.Body.Paragraphs.Select(p => p with { Runs = [.. p.Runs.Select(r => r with { Props = TextProps.None })] })] },
        },
        CodeObject c => c with { Style = style, Props = TextProps.None },
        ShapeObject s => s with { Style = style, Paint = Model.Paint.None },
        LineObject l => l with { Style = style, Paint = Model.Paint.None },
        ImageObject i => i with { Style = style, Paint = Model.Paint.None },
        SlideObject s => s with { Style = style, Paint = Model.Paint.None },
        _ => o,
    };
}

/// <summary>Hides objects, or shows them again.</summary>
public sealed record SetHidden(ImmutableArray<string> Ids, bool Hidden) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, Ids, o => o.Hidden == Hidden ? o : o with { Hidden = Hidden });
}

/// <summary>
/// Takes the copied slide of an object again. The object stays where it is with its width and its border; when the
/// new copy has other proportions, the height follows around the same centre.
/// </summary>
public sealed record ReplaceCopiedSlide(string Id, Slide Content, SlideSource? Source) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Object<SlideObject>(story, Id);
        return Require.Change(story, [Id], o =>
        {
            var old = (SlideObject)o;
            var frame = old.Frame;
            var proportion = Content.Size.Height / Content.Size.Width;
            if (Math.Abs(proportion - old.Content.Size.Height / old.Content.Size.Width) > 1e-6)
            {
                var height = Math.Round(frame.Width * proportion, 3);
                frame = new Rect(frame.X, Math.Round(frame.CenterY - height / 2, 3), frame.Width, height);
            }
            return old with { Content = Content, Source = Source, Frame = frame };
        });
    }
}

public enum ZMove { Front, Back, Forward, Backward }

/// <summary>Changes the stacking order among siblings.</summary>
public sealed record Reorder(ImmutableArray<string> Ids, ZMove Move) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.SingleSlide(story, Ids);
        var wanted = Ids.ToHashSet(StringComparer.Ordinal);

        ImmutableArray<VisualObject> Sort(ImmutableArray<VisualObject> items)
        {
            items = [.. items.Select(o => o is GroupObject g && g.Children.Flatten().Any(c => wanted.Contains(c.Id))
                ? g with { Children = Sort(g.Children) } : o)];
            if (!items.Any(o => wanted.Contains(o.Id))) return items;
            var list = items.ToList();
            switch (Move)
            {
                case ZMove.Front: list = [.. items.Where(o => !wanted.Contains(o.Id)), .. items.Where(o => wanted.Contains(o.Id))]; break;
                case ZMove.Back: list = [.. items.Where(o => wanted.Contains(o.Id)), .. items.Where(o => !wanted.Contains(o.Id))]; break;
                case ZMove.Forward:
                    for (var i = list.Count - 2; i >= 0; i--)
                        if (wanted.Contains(list[i].Id) && !wanted.Contains(list[i + 1].Id)) (list[i], list[i + 1]) = (list[i + 1], list[i]);
                    break;
                default:
                    for (var i = 1; i < list.Count; i++)
                        if (wanted.Contains(list[i].Id) && !wanted.Contains(list[i - 1].Id)) (list[i], list[i - 1]) = (list[i - 1], list[i]);
                    break;
            }
            return [.. list];
        }

        return story.ReplaceSlide(slide.Id, s => s with { Objects = Sort(s.Objects) });
    }
}

public sealed record AlignObjects(ImmutableArray<string> Ids, AlignMode Mode) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.SingleSlide(story, Ids);
        var objects = Ids.Select(id => slide.FindObject(id)!).ToArray();
        var moves = Shapes.Align([.. objects.Select(Shapes.Bounds)], Mode, slide.Size);
        return new SetFrames([.. objects.Select((o, i) => new FrameChange(o.Id, o.Frame.Translate(moves[i].X, moves[i].Y), o.Rotation))]).Apply(story);
    }
}

public sealed record DistributeObjects(ImmutableArray<string> Ids, DistributeAxis Axis) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.SingleSlide(story, Ids);
        if (Ids.Length < 3) throw new CommandException("Distributing needs at least three objects.");
        var objects = Ids.Select(id => slide.FindObject(id)!).ToArray();
        var moves = Shapes.Distribute([.. objects.Select(Shapes.Bounds)], Axis);
        return new SetFrames([.. objects.Select((o, i) => new FrameChange(o.Id, o.Frame.Translate(moves[i].X, moves[i].Y), o.Rotation))]).Apply(story);
    }
}

public sealed record GroupObjects(ImmutableArray<string> Ids, string GroupId) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.SingleSlide(story, Ids);
        var wanted = Ids.ToHashSet(StringComparer.Ordinal);
        var members = slide.Objects.Where(o => wanted.Contains(o.Id)).ToImmutableArray();
        if (members.Length < 2 || members.Length != wanted.Count)
            throw new CommandException("Grouping needs at least two objects that are not already inside a group.");

        var box = Shapes.Union(members.Select(Shapes.Bounds));
        var group = new GroupObject
        {
            Id = GroupId, Frame = box,
            Children = [.. members.Select(m => m with { Frame = m.Frame.Translate(-box.X, -box.Y) })],
        };
        // The group takes the place of its frontmost member.
        var position = slide.Objects.IndexOf(members[^1]) - (members.Length - 1);
        var rest = slide.Objects.RemoveAll(o => wanted.Contains(o.Id));
        return story.ReplaceSlide(slide.Id, s => s with { Objects = rest.Insert(position, group) });
    }
}

/// <summary>Replaces a top-level or nested group with its children, which stay where they are on screen.</summary>
public sealed record Ungroup(string GroupId) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.Object(story, GroupId).Slide;
        Require.Object<GroupObject>(story, GroupId);

        ImmutableArray<VisualObject> Expand(ImmutableArray<VisualObject> items) => [.. items.SelectMany(o => o switch
        {
            GroupObject g when g.Id == GroupId => g.Children.Select(c => Groups.ToParent(g, c)),
            GroupObject g when g.Children.Flatten().Any(c => c.Id == GroupId) => [g with { Children = Expand(g.Children) }],
            _ => [o],
        })];

        story = story.ReplaceSlide(slide.Id, s => s with { Objects = Expand(s.Objects) });
        return References.Remove(story, new HashSet<string> { GroupId });
    }
}

public static class Groups
{
    /// <summary>A child expressed in the coordinates of the group's parent.</summary>
    public static VisualObject ToParent(GroupObject group, VisualObject child)
    {
        var offset = new Vec(child.Frame.CenterX - group.Frame.Width / 2, child.Frame.CenterY - group.Frame.Height / 2);
        var center = group.Frame.Center() + offset.Rotate(group.Rotation);
        return child with
        {
            Frame = new(center.X - child.Frame.Width / 2, center.Y - child.Frame.Height / 2, child.Frame.Width, child.Frame.Height),
            Rotation = (child.Rotation + group.Rotation) % 360,
            Opacity = child.Opacity * group.Opacity,
        };
    }

    /// <summary>Makes the frame of a group the box of its children without moving them on screen.</summary>
    public static GroupObject Fit(GroupObject group)
    {
        var box = Shapes.Union(group.Children.Select(Shapes.Bounds));
        if (box == new Rect(0, 0, group.Frame.Width, group.Frame.Height)) return group;
        var offset = new Vec(box.CenterX - group.Frame.Width / 2, box.CenterY - group.Frame.Height / 2);
        var center = group.Frame.Center() + offset.Rotate(group.Rotation);
        return group with
        {
            Frame = new(center.X - box.Width / 2, center.Y - box.Height / 2, box.Width, box.Height),
            Children = [.. group.Children.Select(c => c with { Frame = c.Frame.Translate(-box.X, -box.Y) })],
        };
    }

    /// <summary>Scales frames inside a group. Rotated children keep their angle, so the result is approximate for them.</summary>
    public static ImmutableArray<VisualObject> Scale(ImmutableArray<VisualObject> children, double sx, double sy) =>
        [.. children.Select(child =>
        {
            var f = child.Frame;
            var scaled = child with { Frame = new(f.X * sx, f.Y * sy, f.Width * sx, f.Height * sy) };
            return scaled is GroupObject g ? g with { Children = Scale(g.Children, sx, sy) } : scaled;
        })];
}
