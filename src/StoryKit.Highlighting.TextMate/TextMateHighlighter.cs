using StoryKit.Highlighting;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace StoryKit.Highlighting.TextMate;

/// <summary>Syntax colors from TextMate grammars. An unknown language is shown without colors.</summary>
public sealed class TextMateHighlighter : ICodeHighlighter
{
    private const int MaxLines = 2000;
    private const int MaxLineLength = 2000;
    private static readonly TimeSpan LineTimeLimit = TimeSpan.FromMilliseconds(200);

    private readonly Lock gate = new();
    private readonly Theme lightTheme = new(ThemeName.LightPlus);
    private readonly Theme darkTheme = new(ThemeName.DarkPlus);

    private sealed class Theme(ThemeName name)
    {
        public RegistryOptions Options { get; } = new(name);
        public Registry? Registry { get; set; }
    }

    public IReadOnlyList<IReadOnlyList<CodeSpan>> Highlight(IReadOnlyList<string> lines, string language, bool dark)
    {
        var result = new IReadOnlyList<CodeSpan>[lines.Count];
        Array.Fill(result, []);
        lock (gate)
        {
            var set = dark ? darkTheme : lightTheme;
            var registry = set.Registry ??= new Registry(set.Options);
            var scope = ScopeOf(set.Options, language);
            if (scope is null || registry.LoadGrammar(scope) is not { } grammar) return result;
            var theme = registry.GetTheme();

            IStateStack? state = null;
            for (var n = 0; n < lines.Count && n < MaxLines; n++)
            {
                var line = lines[n];
                if (line.Length > MaxLineLength) break;
                var tokens = grammar.TokenizeLine(line, state, LineTimeLimit);
                state = tokens.RuleStack;
                var spans = new List<CodeSpan>();
                foreach (var token in tokens.Tokens)
                {
                    var start = Math.Min(token.StartIndex, line.Length);
                    var end = Math.Min(token.EndIndex, line.Length);
                    // Rules come most specific first.
                    var color = theme.Match(token.Scopes).Select(r => r.foreground).FirstOrDefault(f => f > 0);
                    if (end > start && color > 0 && theme.GetColor(color) is { Length: 7 or 9 } value && value[0] == '#')
                        spans.Add(new CodeSpan(start, end - start, value));
                }
                result[n] = spans;
            }
        }
        return result;
    }

    private static string? ScopeOf(RegistryOptions options, string language)
    {
        var id = language.ToLowerInvariant() switch { "c#" or "cs" => "csharp", "py" => "python", "js" => "javascript", "ts" => "typescript", var other => other };
        var found = options.GetAvailableLanguages().FirstOrDefault(l => l.Id == id);
        return found is null ? null : options.GetScopeByLanguageId(found.Id);
    }
}
