using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using StoryPoint.Model;

namespace StoryPoint.Animation;

/// <summary>A moment of the playback of one slide: the units before <see cref="Unit"/> are done, that one is at <see cref="TimeMs"/>.</summary>
public readonly record struct PlaybackState(int Unit, double TimeMs)
{
    public static PlaybackState Start => new(0, 0);
}

public static class Easing
{
    public static readonly string[] Names = ["linear", "ease-in", "ease-out", "ease-in-out"];

    /// <summary>Progress from 0 to 1, shaped. Unknown names behave as linear.</summary>
    public static double Apply(string name, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return name switch
        {
            "ease-in" => t * t * t,
            "ease-out" => 1 - Math.Pow(1 - t, 3),
            "ease-in-out" => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2,
            _ => t,
        };
    }
}

/// <summary>
/// Plays a timeline without ever changing the document: every moment is computed from the stored slide.
/// <para>
/// The playback of a slide is a series of units. Unit 0 is made of all the sequences that start when the slide is
/// entered, running together; each following unit is a sequence started by advancing. Sequences started by command
/// are played alone, when asked. Before the first animation of a property begins, the property has its first value;
/// after an animation ends, it keeps its last value.
/// </para>
/// </summary>
public static partial class Timeline
{
    /// <summary>The units played by entering and advancing; unit 0 may be empty.</summary>
    public static ImmutableArray<ImmutableArray<AnimationSequence>> Units(Slide slide) =>
    [
        [.. slide.Timeline.Where(s => s.Trigger == SequenceTrigger.Enter)],
        .. slide.Timeline.Where(s => s.Trigger == SequenceTrigger.Advance).Select(s => ImmutableArray.Create(s)),
    ];

    public static double Duration(AnimationSequence sequence) => sequence.Steps.Sum(Duration);

    private static double Duration(AnimationStep step) =>
        step.Animations.IsEmpty ? 0 : step.Animations.Max(a => a.DelayMs + a.DurationMs);

    public static double Duration(IEnumerable<AnimationSequence> unit) => unit.Select(Duration).DefaultIfEmpty(0).Max();

    /// <summary>The slide as it looks at a moment of its playback.</summary>
    public static Slide At(Slide slide, PlaybackState state)
    {
        if (slide.Timeline.IsEmpty) return slide;
        var units = Units(slide);
        var values = new Dictionary<(string Target, AnimatedProperty Property), double>();

        // Properties that will be animated start from their first value.
        foreach (var animation in units.SelectMany(u => u).SelectMany(s => s.Steps).SelectMany(s => s.Animations))
            if (!animation.Keys.IsEmpty) values.TryAdd((animation.Target, animation.Property), animation.Keys[0].Value);

        for (var i = 0; i < units.Length && i <= state.Unit; i++)
            foreach (var sequence in units[i])
                Apply(values, sequence, i < state.Unit ? double.PositiveInfinity : state.TimeMs);
        return With(slide, values);
    }

    /// <summary>The slide while one sequence is played by command, over the state before entering anything else.</summary>
    public static Slide Command(Slide slide, AnimationSequence sequence, double timeMs)
    {
        var values = new Dictionary<(string, AnimatedProperty), double>();
        Apply(values, sequence, timeMs);
        return With(slide, values);
    }

    private static void Apply(Dictionary<(string, AnimatedProperty), double> values, AnimationSequence sequence, double time)
    {
        double offset = 0;
        foreach (var step in sequence.Steps)
        {
            foreach (var animation in step.Animations)
            {
                var local = time - offset - animation.DelayMs;
                if (local < 0 || animation.Keys.IsEmpty) continue;
                var progress = animation.DurationMs > 0 ? Math.Min(local / animation.DurationMs, 1) : 1;
                values[(animation.Target, animation.Property)] = Value(animation.Keys, Easing.Apply(animation.Easing, progress));
            }
            offset += Duration(step);
        }
    }

    /// <summary>Linear interpolation between the keyframes around a position.</summary>
    public static double Value(ImmutableArray<Keyframe> keys, double position)
    {
        if (position <= keys[0].At) return keys[0].Value;
        for (var i = 1; i < keys.Length; i++)
            if (position <= keys[i].At)
            {
                var (a, b) = (keys[i - 1], keys[i]);
                return a.Value + (b.Value - a.Value) * (position - a.At) / (b.At - a.At);
            }
        return keys[^1].Value;
    }

    private static Slide With(Slide slide, Dictionary<(string Target, AnimatedProperty Property), double> values)
    {
        if (values.Count == 0) return slide;
        var targets = values.Keys.Select(k => k.Target).ToHashSet(StringComparer.Ordinal);
        var objects = Tree.Rewrite(slide.Objects, o =>
        {
            if (!targets.Contains(o.Id)) return o;
            double Get(AnimatedProperty property, double stored) => values.TryGetValue((o.Id, property), out var v) ? v : stored;
            var frame = new Rect(
                Get(AnimatedProperty.X, o.Frame.X), Get(AnimatedProperty.Y, o.Frame.Y),
                Math.Max(Get(AnimatedProperty.Width, o.Frame.Width), 0), Math.Max(Get(AnimatedProperty.Height, o.Frame.Height), 0));
            var changed = o with
            {
                Frame = frame, Rotation = Get(AnimatedProperty.Rotation, o.Rotation),
                Opacity = Math.Clamp(Get(AnimatedProperty.Opacity, o.Opacity), 0, 1),
            };
            // A group that changes size takes its content with it.
            if (changed is GroupObject g && o.Frame.Width > 0 && o.Frame.Height > 0 && (frame.Width != o.Frame.Width || frame.Height != o.Frame.Height))
                changed = g with { Children = Scale(g.Children, frame.Width / o.Frame.Width, frame.Height / o.Frame.Height) };
            return changed == o ? o : changed;
        });
        return slide with { Objects = objects };
    }

    internal static ImmutableArray<VisualObject> Scale(ImmutableArray<VisualObject> items, double sx, double sy) =>
    [
        .. items.Select(o =>
        {
            var f = o.Frame;
            var scaled = o with { Frame = new Rect(f.X * sx, f.Y * sy, f.Width * sx, f.Height * sy) };
            return scaled is GroupObject g ? g with { Children = Scale(g.Children, sx, sy) } : scaled;
        }),
    ];

    /// <summary>The state used by static outputs such as the PDF: initial, final, or step:N@Tms.</summary>
    public static Slide Static(Slide slide)
    {
        if (slide.Timeline.IsEmpty) return slide;
        if (slide.StaticState == "initial") return At(slide, new PlaybackState(0, -1));
        var match = Moment().Match(slide.StaticState);
        return At(slide, match.Success
            ? new PlaybackState(Number(match.Groups[1].Value), Number(match.Groups[2].Value))
            : new PlaybackState(int.MaxValue, 0));

        static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
    }

    [GeneratedRegex(@"\Astep:([0-9]+)@([0-9]+)ms\z")] private static partial Regex Moment();
}

/// <summary>
/// The passage between two consecutive slides: objects with the same continuity name move and change size from where
/// they were to where they are; the others fade out and in.
/// </summary>
public static class Continuity
{
    public const string Kind = "continuity";

    /// <summary>What is shown at a progress from 0 to 1, in the coordinates of the new slide.</summary>
    public static Slide Between(Slide from, Slide to, double progress)
    {
        if (to.Transition is not { Kind: Kind } transition || progress >= 1) return to;
        var t = Easing.Apply(transition.Easing, progress);

        // The previous surface is fitted into the new one, as both are fitted into the same screen.
        var fit = Math.Min(to.Size.Width / from.Size.Width, to.Size.Height / from.Size.Height);
        var (dx, dy) = ((to.Size.Width - from.Size.Width * fit) / 2, (to.Size.Height - from.Size.Height * fit) / 2);
        Rect Map(Rect f) => new(f.X * fit + dx, f.Y * fit + dy, f.Width * fit, f.Height * fit);
        static double Mix(double a, double b, double t) => a + (b - a) * t;

        var previous = from.Objects.Where(o => o.Continuity is not null).GroupBy(o => o.Continuity!).ToDictionary(g => g.Key, g => g.First());
        var matched = new HashSet<string>(StringComparer.Ordinal);
        var arriving = to.Objects.Select(o =>
        {
            if (o.Continuity is null || !previous.TryGetValue(o.Continuity, out var old) || !matched.Add(o.Continuity))
                return o with { Opacity = o.Opacity * t };
            var a = Map(old.Frame);
            var b = o.Frame;
            // The shorter way round.
            var turn = ((o.Rotation - old.Rotation) % 360 + 540) % 360 - 180;
            var frame = new Rect(Mix(a.X, b.X, t), Mix(a.Y, b.Y, t), Mix(a.Width, b.Width, t), Mix(a.Height, b.Height, t));
            var shown = o is GroupObject g && b.Width > 0 && b.Height > 0
                ? g with { Children = Timeline.Scale(g.Children, frame.Width / b.Width, frame.Height / b.Height) }
                : o;
            return shown with
            {
                Frame = frame,
                Rotation = old.Rotation + turn * t,
                Opacity = Mix(old.Opacity, o.Opacity, t),
            };
        }).ToList();

        var leaving = from.Objects
            .Where(o => o.Continuity is null || !matched.Contains(o.Continuity))
            // Leaving objects keep their size on screen; only whole objects are shrunk, not their text sizes, so they
            // are drawn only when both surfaces have the same scale.
            .Where(_ => Math.Abs(fit - 1) < 0.001)
            .Select(o => o with { Id = "leaving-" + o.Id, Frame = Map(o.Frame), Opacity = o.Opacity * (1 - t) });

        return to with { Objects = [.. leaving, .. arriving] };
    }
}
