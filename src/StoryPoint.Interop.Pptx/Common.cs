using System.Collections.Immutable;
using System.Xml.Linq;
using StoryPoint.Application;
using StoryPoint.Model;

namespace StoryPoint.Interop.Pptx;

/// <summary>Namespaces and units of PresentationML.</summary>
internal static class Ml
{
    public static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    public static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static readonly XNamespace P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main";
    public static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    public const string SectionsExtension = "{521415D9-36F7-43E2-AB2F-B90AF26B5E84}";

    /// <summary>A slide unit is a point, so that font sizes keep their numbers.</summary>
    public const double EmuPerUnit = 12700;

    /// <summary>The limits PowerPoint puts on the side of a slide (1 to 56 inches), in slide units.</summary>
    public const double MinSide = 72, MaxSide = 4032;

    public static long Emu(double units) => (long)Math.Round(units * EmuPerUnit);
}

/// <summary>Collects the report: the same message on several slides is one line.</summary>
internal sealed class Report
{
    private readonly Dictionary<(NoteKind, string), SortedSet<int>> notes = new();

    public void Add(NoteKind kind, string message, int? slide = null)
    {
        if (!notes.TryGetValue((kind, message), out var slides)) notes[(kind, message)] = slides = [];
        if (slide is { } n) slides.Add(n);
    }

    public IReadOnlyList<ConversionNote> Notes =>
        [.. notes.OrderBy(n => n.Key.Item1).ThenBy(n => n.Key.Item2, StringComparer.Ordinal)
            .Select(n => new ConversionNote(n.Key.Item1, n.Key.Item2, [.. n.Value]))];
}
