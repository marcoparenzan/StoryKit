using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>A command that cannot be applied to this document.</summary>
public sealed class CommandException(string message) : Exception(message);

/// <summary>
/// One change to a document. Every change — from the editor, a script or the AI — is a command.
/// <see cref="Apply"/> returns a new document or throws <see cref="CommandException"/>; it never changes its argument.
/// New ids are part of the command, so that later commands of the same batch can refer to them.
/// </summary>
public interface ICommand
{
    Story Apply(Story story);
}

public enum ChangeOrigin { User, Script, Rule, Assistant }

/// <summary>Commands applied together and undone together.</summary>
/// <param name="BaseVersion">The document version the author of the batch looked at, when it may be out of date.</param>
public sealed record CommandBatch(string Label, ImmutableArray<ICommand> Commands, ChangeOrigin Origin = ChangeOrigin.User, long? BaseVersion = null)
{
    public static CommandBatch Of(string label, params ICommand[] commands) => new(label, [.. commands]);

    /// <summary>Applies all commands and checks the invariants; any failure leaves nothing applied.</summary>
    public Story Apply(Story story)
    {
        var current = Commands.Aggregate(story, (s, command) => command.Apply(s));
        var problems = StoryValidator.Validate(current);
        return problems.Count == 0 ? current : throw new CommandException(problems[0].ToString());
    }
}

internal static class Require
{
    public static Slide Slide(Story story, string id) => story.FindSlide(id) ?? throw new CommandException($"There is no slide '{id}'.");

    public static (Slide Slide, VisualObject Object) Object(Story story, string id) =>
        story.FindObject(id) ?? throw new CommandException($"There is no object '{id}'.");

    public static T Object<T>(Story story, string id) where T : VisualObject =>
        Object(story, id).Object as T ?? throw new CommandException($"'{id}' is not the right kind of object.");

    /// <summary>The slide that holds all the objects.</summary>
    public static Slide SingleSlide(Story story, ImmutableArray<string> ids)
    {
        if (ids.IsDefaultOrEmpty) throw new CommandException("No object was given.");
        var slide = Object(story, ids[0]).Slide;
        foreach (var id in ids)
            if (slide.FindObject(id) is null) throw new CommandException("The objects are not on the same slide.");
        return slide;
    }

    /// <summary>Changes the given objects, wherever they are.</summary>
    public static Story Change(Story story, ImmutableArray<string> ids, Func<VisualObject, VisualObject> change)
    {
        foreach (var id in ids) Object(story, id);
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var slide in story.Slides.Where(s => s.Objects.Flatten().Any(o => wanted.Contains(o.Id))).ToArray())
        {
            var objects = Tree.Rewrite(slide.Objects, o => wanted.Contains(o.Id) ? change(o) : o);
            if (objects != slide.Objects) story = story.ReplaceSlide(slide.Id, s => s with { Objects = objects });
        }
        return story;
    }
}
