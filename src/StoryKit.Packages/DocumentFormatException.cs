namespace StoryKit.Packages;

/// <summary>A document that cannot be read or written. Line and column are 1-based; 0 means unknown.</summary>
public sealed class DocumentFormatException(string message, long line = 0, long column = 0) : Exception(message)
{
    public long Line { get; } = line;
    public long Column { get; } = column;

    /// <summary>The same problem, saying in which file when the position is known.</summary>
    public DocumentFormatException In(string file) =>
        Line > 0 ? new DocumentFormatException($"{file}({Line},{Column}): {Message}", Line, Column) : this;
}
