using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace StoryWords;

/// <summary>
/// A document as text: <c>words.yaml</c> holds the structure, and <c>themes/&lt;id&gt;.md</c> the summary and the
/// conversation of one theme, so that it can be read without the application. See docs/storywords/FORMAT.md.
/// </summary>
public static partial class IdeaFormat
{
    public const string FormatName = "storywords";
    public const int Version = 1;
    public const string FileName = "words.yaml";
    public const string ZipExtension = ".storywords";
    private const string Marker = "<!-- storywords:";

    public static string ThemeFile(string themeId) => $"themes/{themeId}.md";

    // ───── writing ─────

    public static string WriteStructure(Idea idea) => YamlText.Write(new Map()
        .Add("format", FormatName)
        .Add("formatVersion", Version)
        .Add("id", idea.Id)
        .Add("title", idea.Title)
        .Add("classes", List(idea.Classes, c => new Map(flow: true).Add("id", c.Id).Add("name", c.Name).Add("color", c.Color)))
        .Add("files", List(idea.Files, f => new Map().Add("id", f.Id).Add("name", f.Name).Add("path", f.Path).Add("sha256", f.Sha256)
            .Add("size", (double)f.Size)))
        .Add("themes", List(idea.Themes, t => new Map()
            .Add("id", t.Id)
            .Add("parent", t.Parent)
            .Add("title", t.Title)
            .Add("class", t.Class)
            .Add("tags", List(t.Tags, tag => tag))
            .Add("links", List(t.Links, l => new Map(flow: true).Add("theme", l.Theme).Add("full", l.Full ? true : null)))
            .Add("from", t.From)
            .Add("collapsed", t.Collapsed ? true : null)
            .Add("summarizedMessages", t.SummarizedMessages == 0 ? null : t.SummarizedMessages))));

    private static List<object> List<T>(ImmutableArray<T> items, Func<T, object> write) => [.. items.Select(write)];

    /// <summary>The file of a theme; null when there is nothing to put in it.</summary>
    public static string? WriteTheme(Theme theme)
    {
        if (theme.Summary.Length == 0 && theme.Messages.IsEmpty) return null;
        var text = new StringBuilder();
        if (theme.Summary.Length > 0) Block(text, "summary", "Summary", theme.Summary);
        foreach (var m in theme.Messages)
        {
            var head = new StringBuilder($"message id={m.Id} from={(m.FromUser ? "you" : "assistant")} at={m.At.ToString("O", CultureInfo.InvariantCulture)}");
            if (m.Context is not null) head.Append(" context=").Append(m.Context);
            if (m.Model is not null) head.Append(" model=").Append(Uri.EscapeDataString(m.Model));
            if (m.Tokens != 0) head.Append(" tokens=").Append(m.Tokens.ToString(CultureInfo.InvariantCulture));
            if (!m.Files.IsEmpty) head.Append(" files=").AppendJoin(',', m.Files);
            Block(text, head.ToString(), m.FromUser ? "You" : "Assistant", m.Text);
        }
        return text.ToString();

        static void Block(StringBuilder to, string head, string title, string content)
        {
            to.Append(Marker).Append(head).Append(" -->\n## ").Append(title).Append("\n\n");
            // A line of the content that looks like a marker gets a backslash, removed again when read.
            to.Append(string.Join('\n', content.Split('\n').Select(line => Marked().IsMatch(line) ? "\\" + line : line))).Append("\n\n");
        }
    }

    // ───── reading ─────

    /// <param name="themeFile">The text of the file of a theme, or null when it has none.</param>
    /// <exception cref="DocumentFormatException">The document cannot be read.</exception>
    public static Idea Read(string structure, Func<string, string?> themeFile)
    {
        Idea idea;
        try { idea = ReadStructure(YamlText.Parse(structure)); }
        catch (DocumentFormatException e) { throw e.In(FileName); }
        idea = idea with { Themes = [.. idea.Themes.Select(t => themeFile(t.Id) is { } text ? ReadTheme(t, text) : t)] };
        var problems = IdeaValidator.Validate(idea);
        if (problems.Count > 0)
            throw new DocumentFormatException(problems[0] + (problems.Count > 1 ? $" (and {problems.Count - 1} more)" : ""));
        return idea;
    }

    private static Idea ReadStructure(YamlMappingNode root)
    {
        var m = new MapReader(root, "The document");
        if (m.String("format") != FormatName) throw m.Fail($"This is not a StoryWords document (format must be '{FormatName}').");
        if (m.Int("formatVersion", 0) is var version && version != Version)
            throw m.Fail($"The document has format version {version}; this program reads version {Version}.");
        var idea = new Idea
        {
            Id = m.String("id"),
            Title = m.String("title", "Untitled"),
            Classes = Items(m, "classes", "A class", c => new ThemeClass(c.String("id"), c.String("name"), c.String("color"))),
            Files = Items(m, "files", "A file", f => new AttachedFile(f.String("id"), f.String("name"), f.String("path"), f.String("sha256"),
                (long)f.Double("size", 0))),
            Themes = Items(m, "themes", "A theme", t => new Theme
            {
                Id = t.String("id"),
                Parent = t.OptionalString("parent"),
                Title = t.String("title", ""),
                Class = t.OptionalString("class"),
                Tags = [.. t.Items("tags").Select(n => MapReader.Text(n, "tag"))],
                Links = Items(t, "links", "A link", l => new ThemeLink(l.String("theme"), l.Bool("full", false))),
                From = t.OptionalString("from"),
                Collapsed = t.Bool("collapsed", false),
                SummarizedMessages = t.Int("summarizedMessages", 0),
            }),
        };
        m.Done();
        return idea;
    }

    private static ImmutableArray<T> Items<T>(MapReader m, string key, string what, Func<MapReader, T> read) =>
    [
        .. m.Items(key).Select(node =>
        {
            var item = new MapReader(node, what);
            var result = read(item);
            item.Done();
            return result;
        }),
    ];

    private static Theme ReadTheme(Theme theme, string text)
    {
        var file = ThemeFile(theme.Id);
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var messages = ImmutableArray.CreateBuilder<Message>();
        var summary = "";
        var at = 0;
        while (at < lines.Count)
        {
            var head = Head().Match(lines[at]);
            if (!head.Success) throw Fail(at, "A block starting with '<!-- storywords:' was expected.");
            var line = at++;
            if (at < lines.Count && lines[at].StartsWith("## ", StringComparison.Ordinal)) at++;
            if (at < lines.Count && lines[at].Length == 0) at++;
            var content = new List<string>();
            for (; at < lines.Count && !lines[at].StartsWith(Marker, StringComparison.Ordinal); at++)
                content.Add(Escaped().IsMatch(lines[at]) ? lines[at][1..] : lines[at]);
            // The empty line that separates the blocks.
            if (content.Count > 0 && content[^1].Length == 0) content.RemoveAt(content.Count - 1);
            var body = string.Join('\n', content);

            if (head.Groups["kind"].Value == "summary") { summary = body; continue; }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in head.Groups["values"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=');
                if (equals <= 0 || !values.TryAdd(pair[..equals], pair[(equals + 1)..])) throw Fail(line, $"'{pair}' is not understood.");
            }
            string? Take(string key) => values.Remove(key, out var value) ? value : null;
            var from = Take("from") switch { "you" => true, "assistant" => false, _ => throw Fail(line, "'from' must be you or assistant.") };
            var when = DateTimeOffset.TryParse(Take("at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
                ? date : throw Fail(line, "'at' must be a date and time.");
            var message = new Message
            {
                Id = Take("id") ?? throw Fail(line, "A message needs 'id'."),
                FromUser = from, At = when, Text = body,
                Context = Take("context"),
                Model = Take("model") is { } model ? Uri.UnescapeDataString(model) : null,
                Tokens = Take("tokens") is not { } tokens ? 0
                    : long.TryParse(tokens, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Fail(line, "'tokens' must be a number."),
                Files = [.. Take("files")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? []],
            };
            if (values.Count > 0) throw Fail(line, $"A message does not have '{values.Keys.First()}'.");
            messages.Add(message);
        }
        return theme with { Summary = summary, Messages = messages.ToImmutable() };

        DocumentFormatException Fail(int line, string message) => new DocumentFormatException(message, line + 1, 1).In(file);
    }

    [GeneratedRegex(@"\A\\*<!-- storywords:")] private static partial Regex Marked();
    [GeneratedRegex(@"\A\\+<!-- storywords:")] private static partial Regex Escaped();
    [GeneratedRegex(@"\A<!-- storywords:(?<kind>summary|message)(?<values>( [^ ]+)*) -->\s*\z")] private static partial Regex Head();
}
