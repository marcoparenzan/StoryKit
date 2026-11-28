using System.Globalization;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>A slide, layout or master: the part, for what it refers to, and its content.</summary>
internal sealed record Sheet(OpenXmlPart Part, XElement Xml);

/// <summary>Values read from a file nobody vouches for: absent or absurd ones become null.</summary>
internal static class Read
{
    private const long Limit = 10_000_000_000;

    public static long? Long(XElement? element, string name) =>
        long.TryParse((string?)element?.Attribute(name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp(v, -Limit, Limit) : null;

    public static bool Bool(XElement? element, string name, bool missing = false) =>
        (string?)element?.Attribute(name) is { } v ? v is "1" or "true" or "on" : missing;

    /// <summary>Text that a document can hold: no control characters except tab and line feed.</summary>
    public static string Clean(string? text, int limit = 100_000)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new System.Text.StringBuilder(Math.Min(text.Length, limit));
        for (var i = 0; i < text.Length && result.Length < limit; i++)
        {
            var c = text[i];
            if (c == '\v') result.Append('\n');
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) result.Append(c).Append(text[++i]);
            else if (!char.IsSurrogate(c) && c is not ('￾' or '￿') && (!char.IsControl(c) || c is '\t' or '\n')) result.Append(c);
        }
        return result.ToString();
    }

    public static string? Name(string? text, int limit = 200)
    {
        var clean = Clean(text, limit).ReplaceLineEndings(" ").Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>The children of a shape tree; where alternatives are offered, the one meant for older programs.</summary>
    public static IEnumerable<XElement> Shapes(XElement tree)
    {
        foreach (var child in tree.Elements())
        {
            if (child.Name != Mc + "AlternateContent") yield return child;
            else if ((child.Element(Mc + "Fallback") ?? child.Element(Mc + "Choice")) is { } chosen)
                foreach (var inner in chosen.Elements()) yield return inner;
        }
    }
}
