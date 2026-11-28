using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using StoryPoint.Model;

namespace StoryPoint.Text;

/// <summary>Formatting after styles have been resolved.</summary>
public sealed record GlyphStyle(string Family, double Size, bool Bold, bool Italic, bool Underline, string Color);

public sealed record StyledRun(string Text, GlyphStyle Style);

public sealed record StyledParagraph(ImmutableArray<StyledRun> Runs, GlyphStyle EndStyle)
{
    public TextAlign Align { get; init; }
    public ListKind List { get; init; }
    public int Level { get; init; }
    public double LineSpacing { get; init; } = 1;
    public double SpaceBefore { get; init; }
    public double SpaceAfter { get; init; }
}

/// <summary>Text drawn with one style at one position; <see cref="X"/> is relative to the box.</summary>
public sealed record Fragment(string Text, double X, double Width, GlyphStyle Style, FontFace Face);

public sealed record LaidLine(double Top, double Height, double Baseline, ImmutableArray<Fragment> Fragments);

/// <summary><see cref="Height"/> is the height of all the text, which may exceed the box.</summary>
public sealed record LaidText(ImmutableArray<LaidLine> Lines, double Height, bool Overflows);

/// <summary>
/// Breaks and positions text. Every output (editor, presentation, export) draws these positions, so line breaks are
/// decided here and nowhere else. Breaks happen at spaces, after hyphens, around ideographs and at explicit line feeds.
/// </summary>
public sealed class TextLayoutEngine(FontLibrary fonts)
{
    private const double IndentFactor = 1.5;

    private sealed record Piece(string Text, GlyphStyle Style, FontFace Face, double Width);

    /// <summary>A stretch with no break opportunity inside. <see cref="Trimmed"/> is the width without trailing spaces.</summary>
    private sealed record Word(List<Piece> Pieces, double Width, double Trimmed, bool ForcesBreak);

    public LaidText Layout(IReadOnlyList<StyledParagraph> paragraphs, double width, double height, VerticalAlign vertical = VerticalAlign.Top)
    {
        var lines = new List<LaidLine>();
        double y = 0;
        var numbers = new int[9];
        for (var index = 0; index < paragraphs.Count; index++)
        {
            var paragraph = paragraphs[index];
            var level = Math.Clamp(paragraph.Level, 0, 8);
            if (paragraph.List == ListKind.Number) { numbers[level]++; Array.Clear(numbers, level + 1, 8 - level); }
            else Array.Clear(numbers, level, 9 - level);

            var first = paragraph.Runs.Length > 0 ? paragraph.Runs[0].Style : paragraph.EndStyle;
            var indent = (level + (paragraph.List == ListKind.None ? 0 : 1)) * IndentFactor * first.Size;
            var available = Math.Max(width - indent, 1);
            if (index > 0) y += paragraph.SpaceBefore;

            var broken = Break(Words(paragraph), available);
            for (var l = 0; l < broken.Count; l++)
            {
                var (words, endsParagraph) = broken[l];
                var pieces = words.SelectMany(w => w.Pieces).ToList();
                var styles = pieces.Count > 0 ? pieces.Select(p => (p.Face, p.Style.Size)) : [(fonts.Face(first.Family, first.Bold, first.Italic), first.Size)];
                var ascent = styles.Max(s => s.Face.Ascent * s.Size);
                var descent = styles.Max(s => s.Face.Descent * s.Size);
                var gap = styles.Max(s => s.Face.LineGap * s.Size);
                var natural = ascent + descent + gap;
                var lineHeight = natural * paragraph.LineSpacing;
                var baseline = y + (lineHeight - natural) / 2 + gap / 2 + ascent;

                var used = words.Sum(w => w.Width) - (words.Count > 0 ? words[^1].Width - words[^1].Trimmed : 0);
                var offset = indent + paragraph.Align switch
                {
                    TextAlign.Center => (available - used) / 2,
                    TextAlign.Right => available - used,
                    _ => 0,
                };
                var stretchable = paragraph.Align == TextAlign.Justify && !endsParagraph
                    ? words.Take(words.Count - 1).Count(w => w.Width > w.Trimmed) : 0;
                var extra = stretchable > 0 ? Math.Max(available - used, 0) / stretchable : 0;

                var fragments = Place(words, offset, extra);
                if (l == 0 && paragraph.List != ListKind.None)
                {
                    var marker = paragraph.List == ListKind.Bullet ? "•" : numbers[level].ToString(CultureInfo.InvariantCulture) + ".";
                    var face = fonts.Face(first.Family, first.Bold, first.Italic);
                    var markerWidth = face.Measure(marker, first.Size);
                    var markerX = indent - IndentFactor * first.Size;
                    fragments = fragments.Insert(0, new Fragment(marker, markerX, markerWidth, first with { Underline = false }, face));
                }
                lines.Add(new LaidLine(y, lineHeight, baseline, fragments));
                y += lineHeight;
            }
            if (index < paragraphs.Count - 1) y += paragraph.SpaceAfter;
        }

        var shift = vertical switch
        {
            VerticalAlign.Middle => (height - y) / 2,
            VerticalAlign.Bottom => height - y,
            _ => 0,
        };
        if (shift != 0) lines = [.. lines.Select(line => line with { Top = line.Top + shift, Baseline = line.Baseline + shift })];
        return new LaidText([.. lines], y, y > height + 0.5);
    }

    /// <summary>Joins neighbouring pieces with the same style into one fragment, except where justification adds space.</summary>
    private static ImmutableArray<Fragment> Place(List<Word> words, double x, double extra)
    {
        var result = ImmutableArray.CreateBuilder<Fragment>();
        var text = new StringBuilder();
        Piece? current = null;
        double start = x, width = 0;

        void Flush()
        {
            if (current is null) return;
            var content = text.ToString().TrimEnd(' ');
            if (content.Length > 0)
                result.Add(new Fragment(content, start, current.Face.Measure(content, current.Style.Size), current.Style, current.Face));
            current = null;
            text.Clear();
        }

        foreach (var word in words)
        {
            foreach (var piece in word.Pieces)
            {
                if (current is null || current.Style != piece.Style)
                {
                    var next = current is null ? x : start + width;
                    Flush();
                    (current, start, width) = (piece, next, 0);
                }
                text.Append(piece.Text);
                width += piece.Width;
            }
            x = current is null ? x : start + width;
            if (extra > 0 && word.Width > word.Trimmed)
            {
                Flush();
                x += extra;
            }
        }
        Flush();
        return result.ToImmutable();
    }

    private List<Word> Words(StyledParagraph paragraph)
    {
        var words = new List<Word>();
        var pieces = new List<Piece>();
        var text = new StringBuilder();
        GlyphStyle? style = null;

        void ClosePiece()
        {
            if (text.Length == 0 || style is null) return;
            var face = fonts.Face(style.Family, style.Bold, style.Italic);
            var content = text.ToString();
            pieces.Add(new Piece(content, style, face, face.Measure(content, style.Size)));
            text.Clear();
        }
        void CloseWord(bool forced)
        {
            ClosePiece();
            if (pieces.Count == 0 && !forced) return;
            var total = pieces.Sum(p => p.Width);
            var trimmed = total;
            for (var i = pieces.Count - 1; i >= 0; i--)
            {
                var content = pieces[i].Text.TrimEnd(' ');
                trimmed -= pieces[i].Width - pieces[i].Face.Measure(content, pieces[i].Style.Size);
                if (content.Length > 0) break;
            }
            words.Add(new Word(pieces, total, trimmed, forced));
            pieces = [];
        }

        var previous = new Rune(0);
        foreach (var run in paragraph.Runs)
        {
            ClosePiece();
            style = run.Style;
            foreach (var rune in run.Text.EnumerateRunes())
            {
                if (rune.Value == '\n') { CloseWord(forced: true); previous = rune; continue; }
                var breakBefore = (previous.Value is ' ' or '\t' && rune.Value is not (' ' or '\t'))
                    || (previous.Value == '-' && Rune.IsLetter(rune))
                    || IsIdeograph(rune) || IsIdeograph(previous);
                if (breakBefore) CloseWord(forced: false);
                if (rune.Value == '\t') text.Append("    ");
                else text.Append(rune.ToString());
                previous = rune;
            }
        }
        CloseWord(forced: false);
        return words;
    }

    private static bool IsIdeograph(Rune r) => r.Value is (>= 0x2E80 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x3FFFF);

    private static List<(List<Word> Words, bool EndsParagraph)> Break(List<Word> words, double available)
    {
        var lines = new List<(List<Word>, bool)>();
        var line = new List<Word>();
        double used = 0;
        var queue = new LinkedList<Word>(words);
        var endedWithBreak = false;
        while (queue.First is { Value: var word })
        {
            queue.RemoveFirst();
            if (line.Count > 0 && used + word.Trimmed > available + 0.01)
            {
                lines.Add((line, false));
                (line, used) = ([], 0);
            }
            // A word longer than the line is split between characters.
            if (line.Count == 0 && word.Trimmed > available + 0.01 && Split(word, available) is var (head, tail))
            {
                queue.AddFirst(tail);
                word = head;
            }
            line.Add(word);
            used += word.Width;
            endedWithBreak = word.ForcesBreak;
            if (word.ForcesBreak)
            {
                lines.Add((line, true));
                (line, used) = ([], 0);
            }
        }
        // A paragraph always has a line, and a trailing line feed opens a new one.
        if (line.Count > 0 || lines.Count == 0 || endedWithBreak) lines.Add((line, true));
        return lines;
    }

    private static (Word Head, Word Tail)? Split(Word word, double available)
    {
        var head = new List<Piece>();
        double used = 0;
        for (var i = 0; i < word.Pieces.Count; i++)
        {
            var piece = word.Pieces[i];
            if (used + piece.Width <= available) { head.Add(piece); used += piece.Width; continue; }

            var elements = StringInfo.GetTextElementEnumerator(piece.Text);
            var length = 0;
            while (elements.MoveNext())
            {
                var end = elements.ElementIndex + elements.GetTextElement().Length;
                var width = piece.Face.Measure(piece.Text[..end], piece.Style.Size);
                // At least one character is taken, so that the splitting always advances.
                if (used + width > available && (head.Count > 0 || length > 0)) break;
                length = end;
            }
            var tail = new List<Piece>();
            if (length > 0) head.Add(Cut(piece, piece.Text[..length]));
            if (length < piece.Text.Length) tail.Add(Cut(piece, piece.Text[length..]));
            tail.AddRange(word.Pieces.Skip(i + 1));
            if (tail.Count == 0) return null;
            var headWidth = head.Sum(p => p.Width);
            var tailWidth = tail.Sum(p => p.Width);
            return (new Word(head, headWidth, headWidth, false),
                    new Word(tail, tailWidth, Math.Max(tailWidth - (word.Width - word.Trimmed), 0), word.ForcesBreak));
        }
        return null;

        static Piece Cut(Piece p, string text) => p with { Text = text, Width = p.Face.Measure(text, p.Style.Size) };
    }
}
