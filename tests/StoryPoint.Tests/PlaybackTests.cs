using System.Collections.Immutable;
using StoryPoint.Animation;
using StoryPoint.Application;
using StoryPoint.Format;
using StoryPoint.Model;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>A clock that moves only when a test says so.</summary>
internal sealed class ManualClock : TimeProvider
{
    private long now = 1;

    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => now;
    public void Advance(double milliseconds) => now += (long)milliseconds;
}

public class TimelineTests
{
    private static Animate Move(string target, AnimatedProperty property, double from, double to, double duration = 100, double delay = 0) => new()
    {
        Target = target, Property = property, DurationMs = duration, DelayMs = delay, Keys = [new Keyframe(0, from), new Keyframe(1, to)],
    };

    private static AnimationSequence Sequence(string id, SequenceTrigger trigger, params Animate[][] steps) => new()
    {
        Id = id, Trigger = trigger, Steps = [.. steps.Select(s => new AnimationStep { Animations = [.. s] })],
    };

    private static Slide Slide(params AnimationSequence[] timeline) => new()
    {
        Id = "s", Size = new Size(1000, 500), Timeline = [.. timeline],
        Objects = [new ShapeObject { Id = "a", Frame = new Rect(500, 100, 40, 40) }],
    };

    private static double X(Slide slide) => slide.FindObject("a")!.Frame.X;

    [Theory]
    [InlineData("linear", 0.25, 0.25)]
    [InlineData("ease-in", 0.5, 0.125)]
    [InlineData("ease-out", 0.5, 0.875)]
    [InlineData("ease-in-out", 0.5, 0.5)]
    [InlineData("unknown", 0.3, 0.3)]
    public void Easing_shapes_progress_and_keeps_the_ends(string name, double t, double expected)
    {
        Assert.Equal(expected, Easing.Apply(name, t), 6);
        Assert.Equal((0d, 1d), (Easing.Apply(name, -1), Easing.Apply(name, 2)));
    }

    [Fact]
    public void Keyframes_are_joined_by_straight_lines()
    {
        ImmutableArray<Keyframe> keys = [new(0, 0), new(0.5, 100), new(1, 50)];

        Assert.Equal((50d, 100d, 75d), (Timeline.Value(keys, 0.25), Timeline.Value(keys, 0.5), Timeline.Value(keys, 0.75)));
    }

    [Fact]
    public void Steps_follow_each_other_and_delays_hold_the_first_value()
    {
        var slide = Slide(Sequence("e", SequenceTrigger.Enter,
            [Move("a", AnimatedProperty.X, 0, 100, 100, delay: 50)],
            [Move("a", AnimatedProperty.X, 100, 300, 100)]));

        double At(double time) => X(Timeline.At(slide, new PlaybackState(0, time)));

        Assert.Equal((0d, 0d, 50d, 100d, 200d, 300d), (At(-1), At(40), At(100), At(150), At(200), At(10_000)));
        Assert.Equal(250, Timeline.Duration(slide.Timeline[0]));
        Assert.Equal(500, X(slide));
    }

    [Fact]
    public void Advance_sequences_are_units_and_commands_play_alone()
    {
        var slide = Slide(
            Sequence("e", SequenceTrigger.Enter, [Move("a", AnimatedProperty.X, 0, 100)]),
            Sequence("n", SequenceTrigger.Advance, [Move("a", AnimatedProperty.X, 100, 200)]),
            Sequence("c", SequenceTrigger.Command, [Move("a", AnimatedProperty.Y, 0, 10)]));

        Assert.Equal(2, Timeline.Units(slide).Length);
        Assert.Equal(100, X(Timeline.At(slide, new PlaybackState(1, -1))));
        Assert.Equal(150, X(Timeline.At(slide, new PlaybackState(1, 50))));
        var played = Timeline.Command(slide, slide.Timeline[2], 50);
        Assert.Equal((500d, 5d), (X(played), played.Objects[0].Frame.Y));
    }

    [Theory]
    [InlineData("initial", 0)]
    [InlineData("final", 200)]
    [InlineData("step:0@50ms", 50)]
    [InlineData("step:1@0ms", 100)]
    [InlineData("step:99999999999@0ms", 200)]
    public void Static_outputs_show_the_chosen_state(string state, double expected)
    {
        var slide = Slide(
            Sequence("e", SequenceTrigger.Enter, [Move("a", AnimatedProperty.X, 0, 100)]),
            Sequence("n", SequenceTrigger.Advance, [Move("a", AnimatedProperty.X, 100, 200)])) with { StaticState = state };

        Assert.Equal(expected, X(Timeline.Static(slide)));
    }

    [Fact]
    public void Opacity_and_size_stay_in_range_and_groups_take_their_content_along()
    {
        var slide = new Slide
        {
            Id = "s", Size = new Size(100, 100),
            Objects = [new GroupObject { Id = "g", Frame = new Rect(0, 0, 40, 40), Children = [new ShapeObject { Id = "a", Frame = new Rect(10, 10, 20, 20) }] }],
            Timeline = [Sequence("e", SequenceTrigger.Enter, [Move("g", AnimatedProperty.Width, 40, 80), Move("g", AnimatedProperty.Opacity, 0, 5)])],
        };

        var group = (GroupObject)Timeline.At(slide, new PlaybackState(0, 100)).Objects[0];

        Assert.Equal((80d, 1d), (group.Frame.Width, group.Opacity));
        Assert.Equal(new Rect(20, 10, 40, 20), group.Children[0].Frame);
    }

    [Fact]
    public void Objects_with_the_same_name_move_and_the_others_fade()
    {
        var from = new Slide
        {
            Id = "a", Size = new Size(100, 100),
            Objects =
            [
                new ShapeObject { Id = "one", Continuity = "hero", Frame = new Rect(0, 0, 10, 10), Rotation = 350 },
                new ShapeObject { Id = "gone", Frame = new Rect(1, 1, 5, 5) },
            ],
        };
        var to = new Slide
        {
            Id = "b", Size = new Size(100, 100), Transition = new Transition { Kind = Continuity.Kind, DurationMs = 100 },
            Objects =
            [
                new ShapeObject { Id = "two", Continuity = "hero", Frame = new Rect(40, 20, 30, 30), Rotation = 10 },
                new ShapeObject { Id = "new", Frame = new Rect(2, 2, 5, 5) },
            ],
        };

        var middle = Continuity.Between(from, to, 0.5);

        var hero = middle.FindObject("two")!;
        Assert.Equal(new Rect(20, 10, 20, 20), hero.Frame);
        Assert.Equal(360, hero.Rotation);
        Assert.Equal(0.5, middle.FindObject("new")!.Opacity);
        Assert.Equal(0.5, middle.FindObject("leaving-gone")!.Opacity);
        Assert.Same(to, Continuity.Between(from, to, 1));
        var plain = to with { Transition = null };
        Assert.Same(plain, Continuity.Between(from, plain, 0.5));
    }
}

public class PlaybackControllerTests
{
    private static (EditorController Editor, ManualClock Clock) Sample()
    {
        var clock = new ManualClock();
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder())) { Clock = clock };
        TestData.OpenSample(editor);
        return (editor, clock);
    }

    private static Animate Fade(string target) => new()
    {
        Target = target, Property = AnimatedProperty.Opacity, DurationMs = 200, Keys = [new Keyframe(0, 0), new Keyframe(1, 1)],
    };

    private static AnimationSequence One(string id, SequenceTrigger trigger, string target) => new()
    {
        Id = id, Trigger = trigger, Steps = [new AnimationStep { Animations = [Fade(target)] }],
    };

    private static double Opacity(EditorController editor, string id) => editor.Frame!.FindObject(id)!.Opacity;

    [Fact]
    public void Forward_finishes_what_moves_then_plays_the_next_animation_then_changes_slide()
    {
        var (editor, clock) = Sample();
        var slide = editor.Session.Story.FindSlide("sl-code")!;
        Assert.True(editor.SetPlayback("sl-code", slide.Timeline.Add(One("next", SequenceTrigger.Advance, "obj-title")), null, "final"));
        var version = editor.Session.Version;
        editor.StartPresentation(fromStart: true);

        Assert.True(editor.IsAnimating);
        Assert.Equal((0d, 0d), (Opacity(editor, "obj-explain"), Opacity(editor, "obj-title")));
        editor.ShowNext();
        Assert.False(editor.IsAnimating);
        Assert.Equal(1, Opacity(editor, "obj-explain"));

        editor.ShowNext();
        clock.Advance(100);
        Assert.InRange(Opacity(editor, "obj-title"), 0.01, 0.99);
        clock.Advance(500);
        Assert.False(editor.IsAnimating);

        editor.ShowNext();
        Assert.Equal("sl-tall", editor.PresentedSlide!.Id);
        Assert.True(editor.IsAnimating);
        // The heading travels from where it was on the previous slide.
        var start = editor.Frame!.FindObject("obj-title-2")!.Frame;
        clock.Advance(10_000);
        Assert.NotEqual(start, editor.Frame!.FindObject("obj-title-2")!.Frame);
        Assert.False(editor.CanShowNext);

        editor.ShowPrevious();
        Assert.Equal("sl-code", editor.PresentedSlide!.Id);
        Assert.False(editor.IsAnimating);
        Assert.Equal(1, Opacity(editor, "obj-title"));
        editor.ShowPrevious();
        Assert.Equal(0, Opacity(editor, "obj-title"));
        Assert.False(editor.CanShowPrevious);
        Assert.Equal(version, editor.Session.Version);
    }

    [Fact]
    public void A_command_animation_plays_only_when_asked()
    {
        var (editor, clock) = Sample();
        editor.SetPlayback("sl-code", [One("blink", SequenceTrigger.Command, "obj-title")], null, "final");
        editor.StartPresentation(fromStart: true);
        Assert.Equal(1, Opacity(editor, "obj-title"));

        editor.PlayCommand("blink");
        Assert.Equal(0, Opacity(editor, "obj-title"));
        clock.Advance(1000);
        Assert.Equal(1, Opacity(editor, "obj-title"));
        editor.ShowNext();
        Assert.Equal("sl-code", editor.PresentedSlide!.Id);
        editor.ShowNext();
        Assert.Equal("sl-tall", editor.PresentedSlide!.Id);
    }

    [Fact]
    public void A_preview_ends_by_itself_and_changes_nothing()
    {
        var (editor, clock) = Sample();
        var before = editor.Session.Story;

        editor.PlayPreview("sl-code");
        Assert.Equal(0, editor.PreviewFrame()!.FindObject("obj-explain")!.Opacity);
        clock.Advance(5000);

        Assert.Null(editor.PreviewFrame());
        Assert.False(editor.IsPreviewing);
        editor.PlayPreview("sl-code", "seq-enter");
        editor.Key(new KeyInfo("Escape", false, false));
        Assert.False(editor.IsPreviewing);
        Assert.Same(before, editor.Session.Story);
    }

    [Fact]
    public void Linking_an_object_to_the_previous_slide_is_one_step()
    {
        var (editor, _) = Sample();
        var slide = editor.Session.Story.FindSlide("sl-tall")!;
        var version = editor.Session.Version;

        Assert.True(editor.SetPlayback("sl-tall", null, slide.Transition, "final", "obj-picture", "", "obj-arrow"));

        var name = editor.Session.Story.FindObject("obj-picture")!.Value.Object.Continuity;
        Assert.NotNull(name);
        Assert.Equal(name, editor.Session.Story.FindObject("obj-arrow")!.Value.Object.Continuity);
        Assert.Equal(version + 1, editor.Session.Version);
        editor.Undo();
        Assert.Null(editor.Session.Story.FindObject("obj-arrow")!.Value.Object.Continuity);
    }
}
