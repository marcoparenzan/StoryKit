namespace StoryKit.Highlighting;

/// <summary>A coloured stretch of a line of code.</summary>
public readonly record struct CodeSpan(int Start, int Length, string Color);

public interface ICodeHighlighter
{
    /// <summary>One list of spans per line; characters not covered use the text color.</summary>
    IReadOnlyList<IReadOnlyList<CodeSpan>> Highlight(IReadOnlyList<string> lines, string language, bool dark);
}

public sealed class PlainHighlighter : ICodeHighlighter
{
    public IReadOnlyList<IReadOnlyList<CodeSpan>> Highlight(IReadOnlyList<string> lines, string language, bool dark) =>
        [.. lines.Select(_ => (IReadOnlyList<CodeSpan>)[])];
}
