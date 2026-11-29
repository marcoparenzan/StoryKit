using System.Text.RegularExpressions;

namespace StoryWords;

/// <summary>The invariants of a document, checked after reading a file and after every change.</summary>
public static partial class IdeaValidator
{
    public static IReadOnlyList<string> Validate(Idea idea)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Fail(string id, string message) => problems.Add($"{id}: {message}");
        void Register(string id)
        {
            if (!Ids.IsValid(id) || !PackagePath.IsSafe($"themes/{id}.md")) Fail(id, "is not a valid id");
            // Ids name files, so they must differ also when letter case does not count.
            else if (!ids.Add(id)) Fail(id, "is used by more than one element");
        }
        void Line(string id, string value, string what)
        {
            if (value != Texts.Line(value)) Fail(id, $"the {what} must be one line of storable text");
        }
        void Text(string id, string value)
        {
            if (value != Texts.Clean(value)) Fail(id, "contains characters that cannot be stored");
        }

        Register(idea.Id);
        Line(idea.Id, idea.Title, "title");
        foreach (var c in idea.Classes)
        {
            Register(c.Id);
            Line(c.Id, c.Name, "name");
            if (!ColorPattern().IsMatch(c.Color)) Fail(c.Id, $"'{c.Color}' is not a color");
        }
        foreach (var theme in idea.Themes) Register(theme.Id);
        foreach (var message in idea.Themes.SelectMany(t => t.Messages)) Register(message.Id);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in idea.Files)
        {
            Register(file.Id);
            Line(file.Id, file.Name, "name");
            if (!PackagePath.IsSafe(file.Path) || !file.Path.StartsWith("attachments/", StringComparison.Ordinal))
                Fail(file.Id, $"'{file.Path}' is not a relative path under attachments/");
            else if (!paths.Add(file.Path)) Fail(file.Id, $"path '{file.Path}' is used twice");
            if (!HashPattern().IsMatch(file.Sha256)) Fail(file.Id, "sha256 must be 64 lower-case hexadecimal digits");
        }

        var themes = idea.Themes.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var classes = idea.Classes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var files = idea.Files.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var parents = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var theme in idea.Themes) parents.TryAdd(theme.Id, theme.Parent);

        foreach (var theme in idea.Themes)
        {
            Line(theme.Id, theme.Title, "title");
            Text(theme.Id, theme.Summary);
            foreach (var tag in theme.Tags) Line(theme.Id, tag, "tag");
            if (theme.Parent is { } parent && !themes.Contains(parent)) Fail(theme.Id, $"is under '{parent}', which does not exist");
            // Walking up must reach the top.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (string? at = theme.Id; at is not null; at = parents.GetValueOrDefault(at))
                if (!seen.Add(at)) { Fail(theme.Id, "is under itself"); break; }
            if (theme.Class is { } c && !classes.Contains(c)) Fail(theme.Id, $"has class '{c}', which does not exist");
            if (theme.SummarizedMessages < 0) Fail(theme.Id, "the number of summarized messages must be zero or more");
            var linked = new HashSet<string>(StringComparer.Ordinal);
            foreach (var link in theme.Links)
            {
                if (!themes.Contains(link.Theme) || link.Theme == theme.Id) Fail(theme.Id, $"has a link to '{link.Theme}', which is not another theme");
                else if (!linked.Add(link.Theme)) Fail(theme.Id, $"links '{link.Theme}' twice");
            }
            foreach (var message in theme.Messages)
            {
                Text(message.Id, message.Text);
                foreach (var file in message.Files)
                    if (!files.Contains(file)) Fail(message.Id, $"refers to file '{file}', which does not exist");
                if (message.Context is { } context && !ContextPattern().IsMatch(context)) Fail(message.Id, "has a context that cannot be stored");
                if (message.Tokens < 0) Fail(message.Id, "the number of tokens must be zero or more");
            }
        }
        return problems;
    }

    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")] private static partial Regex ColorPattern();
    [GeneratedRegex(@"\A[0-9a-f]{64}\z")] private static partial Regex HashPattern();
    [GeneratedRegex(@"\A[A-Za-z0-9_.\-/|+*]*\z")] private static partial Regex ContextPattern();
}
