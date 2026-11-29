namespace StoryWords;

// The document is an immutable value: a change produces a new Idea that shares the unchanged parts.

public sealed record Idea
{
    public required string Id { get; init; }
    public string Title { get; init; } = "Untitled";
    public ImmutableArray<ThemeClass> Classes { get; init; } = [];
    /// <summary>All the themes; those with the same parent are siblings, in the order of this list.</summary>
    public ImmutableArray<Theme> Themes { get; init; } = [];
    public ImmutableArray<AttachedFile> Files { get; init; } = [];

    public static ImmutableArray<ThemeClass> StartingClasses { get; } =
    [
        new("idea", "Idea", "#D97706"), new("question", "Question", "#0284C7"), new("decision", "Decision", "#16A34A"),
        new("risk", "Risk", "#DC2626"), new("todo", "To do", "#7C3AED"),
    ];

    /// <summary>A new idea with its first theme.</summary>
    public static Idea New(string title) => new()
    {
        Id = Ids.New("idea"), Title = title, Classes = StartingClasses,
        Themes = [new Theme { Id = Ids.New("t"), Title = title }],
    };

    public Theme? Theme(string? id) => Themes.FirstOrDefault(t => t.Id == id);

    public IEnumerable<Theme> Children(string? parent) => Themes.Where(t => t.Parent == parent);

    /// <summary>The themes from a root down to a theme, which is the last.</summary>
    public IReadOnlyList<Theme> PathTo(string id)
    {
        var path = new List<Theme>();
        for (var theme = Theme(id); theme is not null && !path.Contains(theme); theme = Theme(theme.Parent)) path.Insert(0, theme);
        return path;
    }

    /// <summary>A theme and everything below it.</summary>
    public IEnumerable<Theme> Branch(string id)
    {
        if (Theme(id) is not { } theme) yield break;
        yield return theme;
        foreach (var child in Children(id))
            foreach (var below in Branch(child.Id)) yield return below;
    }

    /// <summary>
    /// Says where a theme sits and what it is linked to. An answer keeps the value it was given in, so that one can
    /// see when the surroundings have changed since.
    /// </summary>
    public string ContextOf(string id)
    {
        var path = string.Join("/", PathTo(id).Select(t => t.Id));
        var links = Theme(id)?.Links.Select(l => l.Theme + (l.Full ? "*" : "")).Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>();
        return $"{path}|{string.Join("+", links)}";
    }
}

public sealed record ThemeClass(string Id, string Name, string Color);

/// <summary>A theme of the idea, with the conversation that develops it.</summary>
public sealed record Theme
{
    public required string Id { get; init; }
    /// <summary>The theme above; null for a theme at the top.</summary>
    public string? Parent { get; init; }
    public string Title { get; init; } = "";
    public string? Class { get; init; }
    public ImmutableArray<string> Tags { get; init; } = [];
    public string Summary { get; init; } = "";
    /// <summary>How many messages there were when the summary was written.</summary>
    public int SummarizedMessages { get; init; }
    public ImmutableArray<ThemeLink> Links { get; init; } = [];
    public ImmutableArray<Message> Messages { get; init; } = [];
    /// <summary>The message this theme was started from.</summary>
    public string? From { get; init; }
    public bool Collapsed { get; init; }

    /// <summary>Whether the conversation went on after the summary was written.</summary>
    public bool SummaryIsOld => Summary.Length > 0 && Messages.Length > SummarizedMessages;
}

/// <param name="Full">The whole conversation is given to the model, not only the summary.</param>
public sealed record ThemeLink(string Theme, bool Full);

public sealed record Message
{
    public required string Id { get; init; }
    public bool FromUser { get; init; }
    public string Text { get; init; } = "";
    public DateTimeOffset At { get; init; }
    /// <summary>The files sent with the message.</summary>
    public ImmutableArray<string> Files { get; init; } = [];
    /// <summary>For an answer, <see cref="Idea.ContextOf"/> when it was given.</summary>
    public string? Context { get; init; }
    public string? Model { get; init; }
    public long Tokens { get; init; }
}

/// <summary>A file kept in the document, under <c>attachments/</c>.</summary>
public sealed record AttachedFile(string Id, string Name, string Path, string Sha256, long Size);

public static class Ids
{
    public static string New(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..10]}";

    public static bool IsValid(string id) =>
        id.Length is > 0 and <= 80 && (char.IsAsciiLetter(id[0]) || id[0] == '_')
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') && !id.EndsWith('.');
}

public static class Texts
{
    /// <summary>Text as it is stored: line feeds only, no other control characters, no unpaired surrogates.</summary>
    public static string Clean(string text)
    {
        text = text.ReplaceLineEndings("\n");
        var result = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) result.Append(c).Append(text[++i]);
            else if (!char.IsSurrogate(c) && c is not ('￾' or '￿') && (!char.IsControl(c) || c is '\n' or '\t')) result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>One line, for titles and names.</summary>
    public static string Line(string text) => Clean(text).Replace('\n', ' ').Replace('\t', ' ').Trim();

    public static string Cut(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)] + "…";
}
