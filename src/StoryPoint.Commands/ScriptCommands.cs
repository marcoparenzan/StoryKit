using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>Adds or replaces a script of the document. Storing a script never runs it.</summary>
public sealed record PutScript(Script Script) : ICommand
{
    public Story Apply(Story story) => story with { Scripts = PutColor.Put(story.Scripts, Script, s => s.Id) };
}

/// <summary>Removes a script and the references that rules and code blocks have to it.</summary>
public sealed record DeleteScript(string Id) : ICommand
{
    public Story Apply(Story story)
    {
        if (story.Scripts.All(s => s.Id != Id)) throw new CommandException($"There is no script '{Id}'.");
        foreach (var slide in story.Slides.ToArray())
        {
            var objects = Tree.Rewrite(slide.Objects, o =>
                o is CodeObject { Run.Script: { } used } code && used == Id ? code with { Run = null } : o);
            if (objects != slide.Objects) story = story.ReplaceSlide(slide.Id, s => s with { Objects = objects });
        }
        return story with
        {
            Scripts = story.Scripts.RemoveAll(s => s.Id == Id),
            Rules = [.. story.Rules.Select(r => r.Script == Id ? r with { Script = null } : r)],
        };
    }
}

/// <summary>Links a code block to an explicit run action; null removes it.</summary>
public sealed record SetRunAction(string ObjectId, RunAction? Run) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Object<CodeObject>(story, ObjectId);
        return Require.Change(story, [ObjectId], o => ((CodeObject)o) with { Run = Run });
    }
}

/// <summary>The animations of a slide.</summary>
public sealed record SetTimeline(string SlideId, ImmutableArray<AnimationSequence> Timeline) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Slide(story, SlideId);
        return story.ReplaceSlide(SlideId, s => s with { Timeline = Timeline });
    }
}

/// <summary>How a slide is entered from the previous one, and the state static outputs show.</summary>
public sealed record SetSlidePlayback(string SlideId, Transition? Transition, string StaticState) : ICommand
{
    public Story Apply(Story story)
    {
        var slide = Require.Slide(story, SlideId);
        return slide.Transition == Transition && slide.StaticState == StaticState
            ? story
            : story.ReplaceSlide(SlideId, s => s with { Transition = Transition, StaticState = StaticState });
    }
}

/// <summary>The name that makes an object the same thing as one of the previous slide during a transition.</summary>
public sealed record SetContinuity(string ObjectId, string? Name) : ICommand
{
    public Story Apply(Story story) =>
        Require.Change(story, [ObjectId], o => o.Continuity == Name ? o : o with { Continuity = Name });
}
