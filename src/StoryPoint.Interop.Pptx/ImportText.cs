using System.Collections.Immutable;
using System.Xml.Linq;
using StoryPoint.Application;
using StoryPoint.Model;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>
/// Reads text. Formatting comes in layers (presentation defaults, master, layout, shape, paragraph, run); the result
/// carries the effective values on every run.
/// </summary>
internal sealed class ImportText(ImportTheme theme, Report report, int slide, ISet<string> fonts)
{
    private static XElement? Highest(IReadOnlyList<XElement> layers, params XName[] names)
    {
        for (var i = layers.Count - 1; i >= 0; i--)
            if (layers[i].Elements().FirstOrDefault(e => names.Contains(e.Name)) is { } found) return found;
        return null;
    }

    private static string? Attribute(IReadOnlyList<XElement> layers, string name)
    {
        for (var i = layers.Count - 1; i >= 0; i--)
            if ((string?)layers[i].Attribute(name) is { } value) return value;
        return null;
    }

    /// <summary>A list style standing for the font reference of a shape style (for example white text on a colored shape).</summary>
    public static XElement? FromFontReference(XElement? reference)
    {
        if (reference is null || !reference.HasElements) return null;
        var typeface = (string?)reference.Attribute("idx") == "major" ? "+mj-lt" : "+mn-lt";
        return new XElement(A + "lstStyle", Enumerable.Range(1, 9).Select(level => new XElement(A + $"lvl{level}pPr",
            new XElement(A + "defRPr",
                new XElement(A + "solidFill", reference.Elements()),
                new XElement(A + "latin", new XAttribute("typeface", typeface))))));
    }

    /// <param name="styles">The list styles that apply to the text, the weakest first.</param>
    /// <param name="fontScale">The reduction applied by "shrink text on overflow".</param>
    public RichText Body(XElement body, IReadOnlyList<XElement> styles, double fontScale)
    {
        var paragraphs = body.Elements(A + "p").Take(5000).Select(p => Paragraph(p, styles, fontScale)).ToImmutableArray();
        return paragraphs.IsEmpty ? RichText.Empty : new RichText { Paragraphs = paragraphs };
    }

    private Paragraph Paragraph(XElement p, IReadOnlyList<XElement> styles, double fontScale)
    {
        var own = p.Element(A + "pPr");
        var level = (int)Math.Clamp(Read.Long(own, "lvl") ?? 0, 0, 8);
        List<XElement> layers = [.. styles.Select(s => s.Element(A + $"lvl{level + 1}pPr")).OfType<XElement>()];
        if (own is not null) layers.Add(own);
        List<XElement> defaults = [.. layers.Select(l => l.Element(A + "defRPr")).OfType<XElement>()];

        var runs = new List<Run>();
        void Add(string text, TextProps props)
        {
            if (runs.Count > 0 && runs[^1].Props == props) runs[^1] = runs[^1] with { Text = runs[^1].Text + text };
            else runs.Add(new Run { Text = text, Props = props });
        }
        foreach (var child in p.Elements().Take(5000))
        {
            var properties = child.Element(A + "rPr");
            if (child.Name == A + "r" || child.Name == A + "fld")
            {
                var text = Read.Clean((string?)child.Element(A + "t"));
                if (Read.Name((string?)properties?.Attribute("cap")) == "all") text = text.ToUpperInvariant();
                if (text.Length > 0) Add(text, Properties(defaults, properties, fontScale));
            }
            else if (child.Name == A + "br") Add("\n", Properties(defaults, properties, fontScale));
        }
        // An empty line keeps the size it had.
        if (runs.Count == 0) runs.Add(new Run { Text = "", Props = Properties(defaults, p.Element(A + "endParaRPr"), fontScale) });

        var size = runs[0].Props.Size ?? 18;
        var bullet = Highest(layers, A + "buNone", A + "buChar", A + "buAutoNum", A + "buBlip");
        var list = bullet is null || bullet.Name == A + "buNone" || runs.All(r => r.Text.Length == 0) ? ListKind.None
            : bullet.Name == A + "buAutoNum" ? ListKind.Number : ListKind.Bullet;
        if (list == ListKind.Number && (string?)bullet!.Attribute("type") is not (null or "arabicPeriod"))
            report.Add(NoteKind.Adapted, "Numbering styles became 1., 2., 3.", slide);
        var line = Spacing(Highest(layers, A + "lnSpc"), size) is { } spacing ? (spacing.Relative ? spacing.Value : spacing.Value / (size * 1.2)) : 1;
        double Space(string name) => Spacing(Highest(layers, A + name), size) is { } s
            ? Math.Clamp(s.Relative ? s.Value * size * 1.2 : s.Value, 0, 1000) : 0;
        var (before, after) = (Space("spcBef"), Space("spcAft"));

        return new Paragraph
        {
            Runs = [.. runs],
            Align = Attribute(layers, "algn") switch
            {
                "ctr" => TextAlign.Center,
                "r" => TextAlign.Right,
                "just" or "dist" => TextAlign.Justify,
                _ => null,
            },
            List = list == ListKind.None ? null : list,
            Level = list == ListKind.None ? 0 : level,
            LineSpacing = Math.Abs(line - 1) < 0.005 ? null : Math.Round(Math.Clamp(line, 0.1, 10), 3),
            SpaceBefore = before == 0 ? null : Math.Round(before, 2),
            SpaceAfter = after == 0 ? null : Math.Round(after, 2),
        };
    }

    /// <summary>Either a multiple of the line height, or points.</summary>
    private static (double Value, bool Relative)? Spacing(XElement? element, double size)
    {
        if (Read.Long(element?.Element(A + "spcPct"), "val") is { } percent) return (percent / 100000.0, true);
        if (Read.Long(element?.Element(A + "spcPts"), "val") is { } points) return (points / 100.0, false);
        return null;
    }

    private TextProps Properties(IReadOnlyList<XElement> defaults, XElement? own, double fontScale)
    {
        List<XElement> layers = own is null ? [.. defaults] : [.. defaults, own];
        var size = long.TryParse(Attribute(layers, "sz"), out var hundredths) ? hundredths / 100.0 : 18;
        var font = theme.Font((string?)Highest(layers, A + "latin")?.Attribute("typeface"));
        var fill = Highest(layers, A + "solidFill", A + "gradFill", A + "noFill");
        var color = fill?.Name.LocalName switch
        {
            "solidFill" => theme.Color(fill),
            "gradFill" => theme.Color(fill.Descendants(A + "gs").FirstOrDefault()),
            "noFill" => "#00000000",
            _ => null,
        } ?? theme.Named("tx1") ?? "#000000";

        if (fill?.Name == A + "gradFill") report.Add(NoteKind.Adapted, "Gradients became a single color.", slide);
        if (Attribute(layers, "strike") is "sngStrike" or "dblStrike") report.Add(NoteKind.Lost, "Strikethrough is not supported.", slide);
        if (own?.Element(A + "highlight") is not null) report.Add(NoteKind.Lost, "Highlighting of text was removed.", slide);
        if (Attribute(layers, "baseline") is { } baseline && baseline is not ("0" or "0%"))
            report.Add(NoteKind.Lost, "Superscript and subscript became normal text.", slide);
        fonts.Add(font);

        bool On(string name) => Attribute(layers, name) is "1" or "true";
        return new TextProps
        {
            Font = font,
            Size = Math.Round(Math.Clamp(size * fontScale, 1, 2000), 2),
            Bold = On("b") ? true : null,
            Italic = On("i") ? true : null,
            Underline = Attribute(layers, "u") is { } u && u != "none" ? true : null,
            Color = color,
        };
    }

    /// <summary>Notes keep their words, lists and emphasis; their size is that of the application.</summary>
    public static RichText Notes(XElement body)
    {
        var paragraphs = body.Elements(A + "p").Take(5000).Select(p =>
        {
            var properties = p.Element(A + "pPr");
            var list = properties?.Element(A + "buAutoNum") is not null ? ListKind.Number
                : properties?.Element(A + "buChar") is not null ? ListKind.Bullet : ListKind.None;
            var runs = new List<Run>();
            foreach (var child in p.Elements().Take(5000))
            {
                if (child.Name == A + "br") runs.Add(new Run { Text = "\n" });
                if (child.Name != A + "r" && child.Name != A + "fld") continue;
                var text = Read.Clean((string?)child.Element(A + "t"));
                if (text.Length == 0) continue;
                var own = child.Element(A + "rPr");
                runs.Add(new Run
                {
                    Text = text,
                    Props = new TextProps
                    {
                        Bold = Read.Bool(own, "b") ? true : null, Italic = Read.Bool(own, "i") ? true : null,
                        Underline = (string?)own?.Attribute("u") is { } u && u != "none" ? true : null,
                    },
                });
            }
            return new Paragraph
            {
                Runs = [.. runs],
                List = list == ListKind.None ? null : list,
                Level = list == ListKind.None ? 0 : (int)Math.Clamp(Read.Long(properties, "lvl") ?? 0, 0, 8),
            };
        }).ToImmutableArray();
        return new RichText { Paragraphs = paragraphs };
    }
}
