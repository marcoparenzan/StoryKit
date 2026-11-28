using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>A stretch of text. Offsets count UTF-16 characters from the start of a paragraph.</summary>
public readonly record struct TextRange(int StartParagraph, int StartOffset, int EndParagraph, int EndOffset)
{
    public bool IsEmpty => StartParagraph == EndParagraph && StartOffset == EndOffset;
}

public static class RichTextEdit
{
    /// <summary>
    /// Applies properties to a range, splitting runs where needed. Without a range the whole text is formatted and the
    /// properties that are set are removed from the runs, because the object-level value now covers them.
    /// </summary>
    public static RichText Format(RichText text, TextRange range, TextProps props)
    {
        if (range.StartParagraph < 0 || range.EndParagraph >= text.Paragraphs.Length || range.StartParagraph > range.EndParagraph)
            throw new CommandException("The text range is outside the text.");
        return text with
        {
            Paragraphs = [.. text.Paragraphs.Select((paragraph, i) =>
            {
                if (i < range.StartParagraph || i > range.EndParagraph) return paragraph;
                var from = i == range.StartParagraph ? range.StartOffset : 0;
                var to = i == range.EndParagraph ? range.EndOffset : int.MaxValue;
                var runs = ImmutableArray.CreateBuilder<Run>();
                var position = 0;
                foreach (var run in paragraph.Runs)
                {
                    var (start, end) = (position, position + run.Text.Length);
                    position = end;
                    var a = Math.Clamp(from, start, end) - start;
                    var b = Math.Clamp(to, start, end) - start;
                    // Never cut a surrogate pair in two.
                    if (a > 0 && a < run.Text.Length && char.IsLowSurrogate(run.Text[a])) a--;
                    if (b > 0 && b < run.Text.Length && char.IsLowSurrogate(run.Text[b])) b++;
                    if (b <= a) { runs.Add(run); continue; }
                    if (a > 0) runs.Add(run with { Text = run.Text[..a] });
                    runs.Add(run with { Text = run.Text[a..b], Props = run.Props.With(props) });
                    if (b < run.Text.Length) runs.Add(run with { Text = run.Text[b..] });
                }
                return paragraph with { Runs = Merge(runs) };
            })],
        };
    }

    /// <summary>Joins neighbours with the same formatting and drops empty runs.</summary>
    public static ImmutableArray<Run> Merge(IEnumerable<Run> runs)
    {
        var result = new List<Run>();
        foreach (var run in runs)
        {
            if (run.Text.Length == 0) continue;
            if (result.Count > 0 && result[^1].Props == run.Props) result[^1] = result[^1] with { Text = result[^1].Text + run.Text };
            else result.Add(run);
        }
        return [.. result];
    }

    internal static TextProps Without(TextProps run, TextProps set) => new()
    {
        Font = set.Font is null ? run.Font : null, Size = set.Size is null ? run.Size : null, Bold = set.Bold is null ? run.Bold : null,
        Italic = set.Italic is null ? run.Italic : null, Underline = set.Underline is null ? run.Underline : null,
        Color = set.Color is null ? run.Color : null,
    };
}

public sealed record SetText(string Id, RichText Body) : ICommand
{
    public Story Apply(Story story)
    {
        Require.Object<TextObject>(story, Id);
        return Require.Change(story, [Id], o => ((TextObject)o) with { Body = Body });
    }
}

/// <summary>Character formatting of whole objects, or of a range inside one text object.</summary>
public sealed record FormatText(ImmutableArray<string> Ids, TextProps Props) : ICommand
{
    public TextRange? Range { get; init; }

    public Story Apply(Story story)
    {
        if (Range is { } range)
        {
            if (Ids.Length != 1) throw new CommandException("A range applies to one text object.");
            Require.Object<TextObject>(story, Ids[0]);
            return Require.Change(story, Ids, o => ((TextObject)o) with { Body = RichTextEdit.Format(((TextObject)o).Body, range, Props) });
        }
        return Require.Change(story, Ids, Whole);
    }

    private VisualObject Whole(VisualObject o) => o switch
    {
        TextObject t => t with
        {
            Props = t.Props.With(Props),
            Body = t.Body with
            {
                Paragraphs = [.. t.Body.Paragraphs.Select(p => p with
                {
                    Runs = RichTextEdit.Merge(p.Runs.Select(r => r with { Props = RichTextEdit.Without(r.Props, Props) })),
                })],
            },
        },
        CodeObject c => c with { Props = c.Props.With(Props) },
        GroupObject g => g with { Children = [.. g.Children.Select(Whole)] },
        _ => o,
    };
}

/// <summary>Paragraph and box formatting. Null properties are left as they are.</summary>
public sealed record FormatParagraphs(ImmutableArray<string> Ids) : ICommand
{
    public TextAlign? Align { get; init; }
    public VerticalAlign? VerticalAlign { get; init; }
    public ListKind? List { get; init; }
    public double? LineSpacing { get; init; }
    public double? SpaceBefore { get; init; }
    public double? SpaceAfter { get; init; }
    public TextRange? Range { get; init; }

    public Story Apply(Story story) => Require.Change(story, Ids, Format);

    private VisualObject Format(VisualObject o) => o switch
    {
        TextObject t => t with
        {
            VerticalAlign = VerticalAlign ?? t.VerticalAlign,
            Body = t.Body with
            {
                Paragraphs = [.. t.Body.Paragraphs.Select((p, i) =>
                    Range is { } r && (i < r.StartParagraph || i > r.EndParagraph) ? p : p with
                    {
                        Align = Align ?? p.Align, List = List ?? p.List, LineSpacing = LineSpacing ?? p.LineSpacing,
                        SpaceBefore = SpaceBefore ?? p.SpaceBefore, SpaceAfter = SpaceAfter ?? p.SpaceAfter,
                    })],
            },
        },
        GroupObject g => g with { Children = [.. g.Children.Select(Format)] },
        _ => o,
    };
}

/// <summary>Replaces the content and the display settings of a code block.</summary>
public sealed record SetCode(string Id, string Language, string Source) : ICommand
{
    public bool LineNumbers { get; init; }
    public string? Highlight { get; init; }
    public CodeOverflow Overflow { get; init; }
    public string Theme { get; init; } = "light";

    public Story Apply(Story story)
    {
        Require.Object<CodeObject>(story, Id);
        if (string.IsNullOrWhiteSpace(Language)) throw new CommandException("A code block needs a language.");
        return Require.Change(story, [Id], o => ((CodeObject)o) with
        {
            Language = Language, Source = Source.ReplaceLineEndings("\n"), Resource = null,
            LineNumbers = LineNumbers, Highlight = string.IsNullOrWhiteSpace(Highlight) ? null : Highlight.Replace(" ", ""),
            Overflow = Overflow, Theme = Theme,
        });
    }
}

public sealed record SetShapeGeometry(ImmutableArray<string> Ids, string Geometry) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, Ids, o => o is ShapeObject s ? s with { Geometry = Geometry } : o);
}

public sealed record SetLineCaps(ImmutableArray<string> Ids, string StartCap, string EndCap) : ICommand
{
    public Story Apply(Story story) => Require.Change(story, Ids, o => o is LineObject l ? l with { StartCap = StartCap, EndCap = EndCap } : o);
}
