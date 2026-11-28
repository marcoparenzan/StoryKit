using System.Collections.Concurrent;
using HarfBuzzSharp;

namespace StoryPoint.Text;

/// <summary>One font file, loaded for measurement.</summary>
public sealed class FontFace : IDisposable
{
    private readonly Blob blob;
    private readonly Face face;
    private readonly Font font;
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, double> widths = new(StringComparer.Ordinal);
    private readonly double unitsPerEm;

    internal FontFace(string path, string family, bool bold, bool italic)
    {
        (FileName, Family, Bold, Italic) = (System.IO.Path.GetFileName(path), family, bold, italic);
        blob = Blob.FromFile(path);
        blob.MakeImmutable();
        face = new Face(blob, 0);
        font = new Font(face);
        font.SetFunctionsOpenType();
        unitsPerEm = face.UnitsPerEm;
        font.SetScale(face.UnitsPerEm, face.UnitsPerEm);
        if (!font.TryGetHorizontalFontExtents(out var extents)) throw new InvalidDataException($"'{path}' has no horizontal metrics.");
        // HarfBuzz reports the descender as a negative number.
        Ascent = extents.Ascender / unitsPerEm;
        Descent = -extents.Descender / unitsPerEm;
        LineGap = extents.LineGap / unitsPerEm;
    }

    public string FileName { get; }
    public string Family { get; }
    public bool Bold { get; }
    public bool Italic { get; }
    /// <summary>Distances from the baseline for a font size of one.</summary>
    public double Ascent { get; }
    public double Descent { get; }
    public double LineGap { get; }

    /// <summary>The advance width of a piece of text at the given size, after shaping.</summary>
    public double Measure(string text, double size)
    {
        if (text.Length == 0) return 0;
        if (widths.TryGetValue(text, out var cached)) return cached * size;
        double units = 0;
        lock (gate)
        {
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            font.Shape(buffer);
            foreach (var position in buffer.GetGlyphPositionSpan()) units += position.XAdvance;
        }
        var em = units / unitsPerEm;
        if (widths.Count < 50_000 && text.Length <= 64) widths[text] = em;
        return em * size;
    }

    public void Dispose()
    {
        font.Dispose();
        face.Dispose();
        blob.Dispose();
    }
}

/// <summary>
/// The fonts the application ships. The family asked for by a document is kept in the document; when it is not one of
/// these, a substitute is used for display.
/// </summary>
public sealed class FontLibrary : IDisposable
{
    public const string Sans = "DejaVu Sans";
    public const string Serif = "DejaVu Serif";
    public const string Mono = "DejaVu Sans Mono";

    private static readonly Dictionary<string, string> Substitutes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = Sans, ["Helvetica"] = Sans, ["Calibri"] = Sans, ["Segoe UI"] = Sans, ["Verdana"] = Sans, ["Noto Sans"] = Sans,
        ["Times New Roman"] = Serif, ["Times"] = Serif, ["Georgia"] = Serif, ["Cambria"] = Serif, ["Noto Serif"] = Serif,
        ["Consolas"] = Mono, ["Courier New"] = Mono, ["Courier"] = Mono, ["Cascadia Code"] = Mono, ["Noto Sans Mono"] = Mono,
    };

    private readonly Dictionary<(string Family, bool Bold, bool Italic), FontFace> faces = new();

    public FontLibrary(string folder)
    {
        foreach (var (family, stem, italicName, boldItalicName) in new[]
        {
            (Sans, "DejaVuSans", "Oblique", "BoldOblique"),
            (Serif, "DejaVuSerif", "Italic", "BoldItalic"),
            (Mono, "DejaVuSansMono", "Oblique", "BoldOblique"),
        })
        {
            Add(stem + ".ttf", false, false);
            Add(stem + "-Bold.ttf", true, false);
            Add($"{stem}-{italicName}.ttf", false, true);
            Add($"{stem}-{boldItalicName}.ttf", true, true);

            void Add(string file, bool bold, bool italic) =>
                faces[(family.ToUpperInvariant(), bold, italic)] = new FontFace(System.IO.Path.Combine(folder, file), family, bold, italic);
        }
        Folder = folder;
    }

    public string Folder { get; }
    public IReadOnlyList<string> Families { get; } = [Sans, Serif, Mono];
    public IEnumerable<FontFace> Faces => faces.Values;

    public bool IsAvailable(string family) => faces.ContainsKey((family.ToUpperInvariant(), false, false));

    public string Resolve(string family) =>
        IsAvailable(family) ? Families.First(f => f.Equals(family, StringComparison.OrdinalIgnoreCase))
        : Substitutes.GetValueOrDefault(family, Sans);

    public FontFace Face(string family, bool bold, bool italic) => faces[(Resolve(family).ToUpperInvariant(), bold, italic)];

    public void Dispose()
    {
        foreach (var face in faces.Values) face.Dispose();
    }
}
