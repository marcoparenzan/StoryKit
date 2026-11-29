namespace StoryWords;

/// <summary>A change of the document. Every change goes through one, so that it can be undone.</summary>
public interface ICommand
{
    /// <exception cref="CommandException">The change cannot be made.</exception>
    Idea Apply(Idea idea);
}

public sealed class CommandException(string message) : Exception(message);

public sealed record SetIdeaTitle(string Title) : ICommand
{
    public Idea Apply(Idea idea) => idea with { Title = Texts.Line(Title) };
}

/// <summary>Adds a theme after a sibling, or as the last of its siblings.</summary>
public sealed record AddTheme(Theme Theme, string? After = null) : ICommand
{
    public Idea Apply(Idea idea)
    {
        if (Theme.Parent is { } parent) Require.Theme(idea, parent);
        var at = After is null ? idea.Themes.Length : idea.Themes.IndexOf(Require.Theme(idea, After)) + 1;
        return idea with { Themes = idea.Themes.Insert(at, Theme) };
    }
}

public sealed record RenameTheme(string Id, string Title) : ICommand
{
    public Idea Apply(Idea idea) => Require.Change(idea, Id, t => t with { Title = Texts.Line(Title) });
}

public sealed record SetThemeClass(string Id, string? Class) : ICommand
{
    public Idea Apply(Idea idea) => Require.Change(idea, Id, t => t.Class == Class ? t : t with { Class = Class });
}

public sealed record SetThemeTags(string Id, ImmutableArray<string> Tags) : ICommand
{
    public Idea Apply(Idea idea)
    {
        ImmutableArray<string> tags =
            [.. Tags.Select(t => Texts.Line(t).TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        return Require.Change(idea, Id, t => t.Tags.SequenceEqual(tags) ? t : t with { Tags = tags });
    }
}

public sealed record SetSummary(string Id, string Summary) : ICommand
{
    public Idea Apply(Idea idea)
    {
        var text = Texts.Clean(Summary).Trim();
        return Require.Change(idea, Id, t => t with { Summary = text, SummarizedMessages = text.Length == 0 ? 0 : t.Messages.Length });
    }
}

public sealed record SetCollapsed(string Id, bool Collapsed) : ICommand
{
    public Idea Apply(Idea idea) => Require.Change(idea, Id, t => t.Collapsed == Collapsed ? t : t with { Collapsed = Collapsed });
}

/// <summary>Moves a theme, with everything below it, under another one or to the top.</summary>
/// <param name="Index">The place among the new siblings, the theme itself not counted.</param>
public sealed record MoveTheme(string Id, string? Parent, int Index) : ICommand
{
    public Idea Apply(Idea idea)
    {
        var theme = Require.Theme(idea, Id);
        if (Parent is not null)
        {
            Require.Theme(idea, Parent);
            if (idea.Branch(Id).Any(t => t.Id == Parent)) throw new CommandException("A theme cannot go under itself.");
        }
        var rest = idea.Themes.Remove(theme);
        var siblings = rest.Where(t => t.Parent == Parent).ToList();
        var index = Math.Clamp(Index, 0, siblings.Count);
        var at = index < siblings.Count ? rest.IndexOf(siblings[index]) : rest.Length;
        return idea with { Themes = rest.Insert(at, theme with { Parent = Parent }) };
    }
}

/// <summary>Removes a theme and everything below it.</summary>
public sealed record DeleteTheme(string Id) : ICommand
{
    public Idea Apply(Idea idea)
    {
        Require.Theme(idea, Id);
        var gone = idea.Branch(Id).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        return idea with
        {
            Themes =
            [
                .. idea.Themes.Where(t => !gone.Contains(t.Id))
                    .Select(t => t.Links.Any(l => gone.Contains(l.Theme)) ? t with { Links = t.Links.RemoveAll(l => gone.Contains(l.Theme)) } : t),
            ],
        };
    }
}

public sealed record SetLink(string Id, string Target, bool Full) : ICommand
{
    public Idea Apply(Idea idea)
    {
        Require.Theme(idea, Target);
        if (Id == Target) throw new CommandException("A theme needs no link to itself.");
        var link = new ThemeLink(Target, Full);
        return Require.Change(idea, Id, t =>
        {
            var at = t.Links.Select(l => l.Theme).ToList().IndexOf(Target);
            return t with { Links = at < 0 ? t.Links.Add(link) : t.Links.SetItem(at, link) };
        });
    }
}

public sealed record RemoveLink(string Id, string Target) : ICommand
{
    public Idea Apply(Idea idea) => Require.Change(idea, Id, t => t with { Links = t.Links.RemoveAll(l => l.Theme == Target) });
}

public sealed record AddMessage(string ThemeId, Message Message) : ICommand
{
    public Idea Apply(Idea idea) =>
        Require.Change(idea, ThemeId, t => t with { Messages = t.Messages.Add(Message with { Text = Texts.Clean(Message.Text) }) });
}

public sealed record AddFile(AttachedFile File) : ICommand
{
    public Idea Apply(Idea idea) => idea.Files.Any(f => f.Id == File.Id) ? idea : idea with { Files = idea.Files.Add(File) };
}

/// <summary>Replaces the list of classes; themes of a class that goes away have none.</summary>
public sealed record SetClasses(ImmutableArray<ThemeClass> Classes) : ICommand
{
    public Idea Apply(Idea idea)
    {
        var kept = Classes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return idea with
        {
            Classes = [.. Classes.Select(c => c with { Name = Texts.Line(c.Name) })],
            Themes = [.. idea.Themes.Select(t => t.Class is { } c && !kept.Contains(c) ? t with { Class = null } : t)],
        };
    }
}

internal static class Require
{
    public static Theme Theme(Idea idea, string id) => idea.Theme(id) ?? throw new CommandException($"There is no theme '{id}'.");

    public static Idea Change(Idea idea, string id, Func<Theme, Theme> change)
    {
        var theme = Theme(idea, id);
        var next = change(theme);
        return ReferenceEquals(next, theme) ? idea : idea with { Themes = idea.Themes.Replace(theme, next, ReferenceEqualityComparer.Instance) };
    }
}
