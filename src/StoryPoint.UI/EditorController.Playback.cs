using System.Collections.Immutable;
using StoryPoint.Animation;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.UI;

/// <summary>
/// Playing animations, on screen during a presentation and as a preview on the canvas. Playback only computes what to
/// show: the document is never changed by it.
/// </summary>
public sealed partial class EditorController
{
    /// <summary>Added to a start time to mean that the animation is long over.</summary>
    private const double Over = 1e12;

    private int unit;
    private long startedAt;
    private Slide? comingFrom;
    /// <summary>The sequence being played by command, over the current state of the slide.</summary>
    private AnimationSequence? command;
    private CanvasPreview? playing;

    private sealed record CanvasPreview(string SlideId, string? SequenceId, long Started);

    /// <summary>The time between two frames of a movement.</summary>
    public const int FrameMs = 33;

    /// <summary>The clock of playback; tests replace it.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    private double Since(long timestamp) => Clock.GetElapsedTime(timestamp).TotalMilliseconds;

    // ───── presentation ─────

    private static double TransitionTime(Slide slide) => slide.Transition is { Kind: Continuity.Kind } t ? t.DurationMs : 0;

    private double UnitTime(Slide slide)
    {
        if (command is not null) return Timeline.Duration(command);
        var units = Timeline.Units(slide);
        return unit < units.Length ? Timeline.Duration(units[unit]) : 0;
    }

    /// <summary>Plays a sequence that starts by command; the next step returns to where the slide was.</summary>
    public void PlayCommand(string sequenceId)
    {
        if (PresentedSlide?.Timeline.FirstOrDefault(s => s.Id == sequenceId) is not { Trigger: SequenceTrigger.Command } sequence) return;
        (command, comingFrom, startedAt) = (sequence, null, Clock.GetTimestamp());
        Notify();
    }

    /// <summary>Goes to a slide: from its beginning, or with all its animations done.</summary>
    private void Enter(int index, bool atEnd, bool withTransition)
    {
        var previous = PresentedSlide;
        Presenting = Math.Clamp(index, 0, Math.Max(SlideCount - 1, 0));
        var slide = PresentedSlide;
        if (slide is null) return;
        command = null;
        unit = atEnd ? Timeline.Units(slide).Length - 1 : 0;
        comingFrom = withTransition && previous is not null && TransitionTime(slide) > 0
            ? Timeline.At(previous, new PlaybackState(int.MaxValue, 0))
            : null;
        startedAt = Clock.GetTimestamp();
        if (atEnd) Finish();
    }

    /// <summary>Jumps to the end of what is moving.</summary>
    private void Finish()
    {
        comingFrom = null;
        startedAt = Clock.GetTimestamp() - (long)(Over / 1000 * Clock.TimestampFrequency);
    }

    /// <summary>What the presentation shows right now.</summary>
    public Slide? Frame
    {
        get
        {
            if (PresentedSlide is not { } slide) return null;
            var elapsed = Since(startedAt);
            if (comingFrom is not null)
            {
                var transition = TransitionTime(slide);
                if (elapsed < transition)
                    return Continuity.Between(comingFrom, Timeline.At(slide, new PlaybackState(0, -1)), elapsed / transition);
                // The animations of the slide start when the transition ends.
                elapsed -= transition;
            }
            var state = Timeline.At(slide, new PlaybackState(unit, command is null ? elapsed : Over));
            return command is null ? state : Timeline.Command(state, command, elapsed);
        }
    }

    private bool Moving =>
        PresentedSlide is { } slide && Since(startedAt) < (comingFrom is null ? 0 : TransitionTime(slide)) + UnitTime(slide);

    /// <summary>Whether the screen or the canvas has to be drawn again soon.</summary>
    public bool IsAnimating => IsPresenting ? Moving : playing is not null;

    public bool CanShowPrevious => IsPresenting && (command is not null || unit > 0 || Presenting > 0);

    public bool CanShowNext => PresentedSlide is { } slide
        && (command is not null || Moving || unit + 1 < Timeline.Units(slide).Length || Presenting + 1 < SlideCount);

    /// <summary>Finishes what is moving, or plays the next animation, or goes to the next slide.</summary>
    public void ShowNext()
    {
        if (PresentedSlide is not { } slide) return;
        if (Moving) Finish();
        else if (command is not null)
        {
            command = null;
            Finish();
        }
        else if (unit + 1 < Timeline.Units(slide).Length)
        {
            unit++;
            (comingFrom, startedAt) = (null, Clock.GetTimestamp());
        }
        else if (Presenting + 1 < SlideCount) Enter(Presenting!.Value + 1, atEnd: false, withTransition: true);
        Notify();
    }

    /// <summary>Takes back the last animation, or goes to the previous slide as it was left.</summary>
    public void ShowPrevious()
    {
        if (PresentedSlide is null) return;
        if (command is not null)
        {
            command = null;
            Finish();
        }
        else if (unit > 0)
        {
            unit--;
            Finish();
        }
        else if (Presenting > 0) Enter(Presenting!.Value - 1, atEnd: true, withTransition: false);
        Notify();
    }

    /// <summary>Goes to a slide; positions outside the document are brought inside it.</summary>
    public void ShowAt(int index)
    {
        if (Presenting is null) return;
        Enter(index, atEnd: false, withTransition: false);
        Notify();
    }

    // ───── preview on the canvas ─────

    /// <summary>Plays all the animations of a slide, or one sequence, on the canvas.</summary>
    public void PlayPreview(string slideId, string? sequenceId = null)
    {
        if (Session.Story.FindSlide(slideId) is not { Timeline.IsEmpty: false } slide) return;
        if (sequenceId is not null && slide.Timeline.All(s => s.Id != sequenceId)) return;
        ShowSlide(slideId);
        Select();
        EditingId = null;
        playing = new CanvasPreview(slideId, sequenceId, Clock.GetTimestamp());
        Notify();
    }

    public void StopPreview()
    {
        if (playing is null) return;
        playing = null;
        Notify();
    }

    public bool IsPreviewing => playing is not null;

    /// <summary>The slide of the preview at this moment; null when nothing is being previewed. Ends the preview when over.</summary>
    public Slide? PreviewFrame()
    {
        if (playing is not { } p) return null;
        if (Session.Story.FindSlide(p.SlideId) is not { } slide || p.SlideId != Slide.Id)
        {
            playing = null;
            return null;
        }
        const double Pause = 400;
        var elapsed = Since(p.Started);
        if (p.SequenceId is not null)
        {
            if (slide.Timeline.FirstOrDefault(s => s.Id == p.SequenceId) is not { } sequence || elapsed > Timeline.Duration(sequence) + Pause)
            {
                playing = null;
                return null;
            }
            return Timeline.Command(slide, sequence, elapsed);
        }
        // The units one after another, with a pause where the presenter would advance.
        var units = Timeline.Units(slide);
        for (var i = 0; i < units.Length; i++)
        {
            var length = Timeline.Duration(units[i]) + Pause;
            if (elapsed < length) return Timeline.At(slide, new PlaybackState(i, elapsed));
            elapsed -= length;
        }
        playing = null;
        return null;
    }

    // ───── settings ─────

    /// <summary>
    /// Stores, as one step, the playback settings of a slide and the continuity of one of its objects. Animations left
    /// null are not changed. An object that continues another one takes the same continuity name.
    /// </summary>
    public bool SetPlayback(string slideId, ImmutableArray<AnimationSequence>? timeline, Transition? transition, string staticState,
        string? objectId = null, string? continuity = null, string? continuesFrom = null)
    {
        var commands = new List<ICommand>();
        if (timeline is { } sequences) commands.Add(new SetTimeline(slideId, sequences));
        commands.Add(new SetSlidePlayback(slideId, transition, staticState));
        if (objectId is not null)
        {
            var name = string.IsNullOrWhiteSpace(continuity) ? null : continuity.Trim();
            if (continuesFrom is not null && Session.Story.FindObject(continuesFrom) is { } previous)
            {
                name = previous.Object.Continuity ?? name ?? Model.Ids.New("link");
                commands.Add(new SetContinuity(continuesFrom, name));
            }
            commands.Add(new SetContinuity(objectId, name));
        }
        return Execute("Animations", [.. commands]);
    }
}
