using System.Globalization;
using System.Xml.Linq;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>The colors, fonts and line widths of a theme, as seen through the color map of a master.</summary>
internal sealed class ImportTheme
{
    private static readonly Dictionary<string, string> Presets = new()
    {
        ["black"] = "000000", ["white"] = "FFFFFF", ["red"] = "FF0000", ["green"] = "008000", ["blue"] = "0000FF", ["yellow"] = "FFFF00",
        ["gray"] = "808080", ["grey"] = "808080", ["orange"] = "FFA500", ["purple"] = "800080", ["cyan"] = "00FFFF", ["magenta"] = "FF00FF",
        ["ltGray"] = "D3D3D3", ["dkGray"] = "A9A9A9", ["lime"] = "00FF00", ["navy"] = "000080",
    };

    private readonly Dictionary<string, string> colors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> map = new(StringComparer.Ordinal)
    {
        ["bg1"] = "lt1", ["tx1"] = "dk1", ["bg2"] = "lt2", ["tx2"] = "dk2",
    };
    private readonly List<double> lineWidths = [];

    public string MajorFont { get; private set; } = "Calibri";
    public string MinorFont { get; private set; } = "Calibri";

    /// <param name="colorMap">The element whose attributes map the names used by slides to those of the theme.</param>
    public ImportTheme(XElement? theme, XElement? colorMap)
    {
        var elements = theme?.Element(A + "themeElements");
        foreach (var entry in elements?.Element(A + "clrScheme")?.Elements() ?? [])
        {
            var value = (string?)entry.Element(A + "srgbClr")?.Attribute("val") ?? (string?)entry.Element(A + "sysClr")?.Attribute("lastClr");
            if (IsHex(value)) colors[entry.Name.LocalName] = value!;
        }
        var fonts = elements?.Element(A + "fontScheme");
        MajorFont = Read.Name((string?)fonts?.Element(A + "majorFont")?.Element(A + "latin")?.Attribute("typeface")) ?? MajorFont;
        MinorFont = Read.Name((string?)fonts?.Element(A + "minorFont")?.Element(A + "latin")?.Attribute("typeface")) ?? MinorFont;
        foreach (var line in elements?.Element(A + "fmtScheme")?.Element(A + "lnStyleLst")?.Elements(A + "ln") ?? [])
            lineWidths.Add((Read.Long(line, "w") ?? 12700) / EmuPerUnit);
        foreach (var attribute in colorMap?.Attributes() ?? [])
            if (!attribute.IsNamespaceDeclaration) map[attribute.Name.LocalName] = attribute.Value;
    }

    public double LineWidth(long index) => index >= 1 && index <= lineWidths.Count ? lineWidths[(int)index - 1] : 0.75;

    public string Font(string? typeface) => typeface switch
    {
        null or "" => MinorFont,
        _ when typeface.StartsWith("+mj", StringComparison.Ordinal) => MajorFont,
        _ when typeface.StartsWith("+mn", StringComparison.Ordinal) => MinorFont,
        _ => Read.Name(typeface) ?? MinorFont,
    };

    /// <summary>A color of the theme by the name a slide uses.</summary>
    public string? Named(string name) =>
        colors.TryGetValue(map.TryGetValue(name, out var mapped) ? mapped : name, out var value) ? "#" + value.ToUpperInvariant() : null;

    private static bool IsHex(string? value) => value is { Length: 6 } && value.All(char.IsAsciiHexDigit);

    /// <summary>The color an element holds, as #RRGGBB or #RRGGBBAA; null when it holds none.</summary>
    /// <param name="placeholder">What the theme means by "the color of the style".</param>
    public string? Color(XElement? holder, string? placeholder = null)
    {
        var choice = holder?.Elements().FirstOrDefault(e => e.Name.Namespace == A
            && e.Name.LocalName is "srgbClr" or "schemeClr" or "sysClr" or "prstClr" or "scrgbClr" or "hslClr");
        if (choice is null) return null;
        var value = (string?)choice.Attribute("val");
        double[]? rgb = choice.Name.LocalName switch
        {
            "srgbClr" => Parse(value),
            "sysClr" => Parse((string?)choice.Attribute("lastClr")),
            "prstClr" => Parse(value is not null && Presets.TryGetValue(value, out var preset) ? preset : null),
            "schemeClr" => value == "phClr" ? Parse(placeholder?.TrimStart('#')) : Parse(value is null ? null : Named(value)?.TrimStart('#')),
            "scrgbClr" => [Srgb(Fraction(choice, "r")), Srgb(Fraction(choice, "g")), Srgb(Fraction(choice, "b"))],
            "hslClr" => FromHsl((Read.Long(choice, "hue") ?? 0) / 21600000.0, Fraction(choice, "sat"), Fraction(choice, "lum")),
            _ => null,
        };
        if (rgb is null) return null;

        var alpha = 1.0;
        foreach (var change in choice.Elements())
        {
            var amount = Fraction(change, "val");
            switch (change.Name.LocalName)
            {
                case "alpha": alpha = Math.Clamp(amount, 0, 1); break;
                case "lumMod": rgb = Luminance(rgb, l => l * amount); break;
                case "lumOff": rgb = Luminance(rgb, l => l + amount); break;
                // Tint and shade work on light, not on the stored numbers.
                case "tint": rgb = [.. rgb.Select(c => Srgb(1 - (1 - Linear(c)) * Math.Clamp(amount, 0, 1)))]; break;
                case "shade": rgb = [.. rgb.Select(c => Srgb(Linear(c) * Math.Clamp(amount, 0, 1)))]; break;
            }
        }
        var text = "#" + string.Concat(rgb.Select(c => Byte(c).ToString("X2", CultureInfo.InvariantCulture)));
        return alpha < 0.999 ? text + Byte(alpha).ToString("X2", CultureInfo.InvariantCulture) : text;
    }

    private static int Byte(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 255);
    private static double Fraction(XElement e, string name) => (Read.Long(e, name) ?? 0) / 100000.0;
    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static double Srgb(double c) => c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(Math.Clamp(c, 0, 1), 1 / 2.4) - 0.055;

    private static double[]? Parse(string? hex) =>
        IsHex(hex) ? [.. Enumerable.Range(0, 3).Select(i => Convert.ToByte(hex!.Substring(i * 2, 2), 16) / 255.0)] : null;

    private static double[] Luminance(double[] rgb, Func<double, double> change)
    {
        var (max, min) = (rgb.Max(), rgb.Min());
        var (light, spread) = ((max + min) / 2, max - min);
        var saturation = spread == 0 ? 0 : spread / (1 - Math.Abs(2 * light - 1));
        var hue = spread == 0 ? 0
            : max == rgb[0] ? ((rgb[1] - rgb[2]) / spread + 6) % 6
            : max == rgb[1] ? (rgb[2] - rgb[0]) / spread + 2
            : (rgb[0] - rgb[1]) / spread + 4;
        return FromHsl(hue / 6, saturation, Math.Clamp(change(light), 0, 1));
    }

    private static double[] FromHsl(double hue, double saturation, double light)
    {
        saturation = Math.Clamp(saturation, 0, 1);
        light = Math.Clamp(light, 0, 1);
        var a = saturation * Math.Min(light, 1 - light);
        double Channel(double n)
        {
            var k = (n + ((hue % 1 + 1) % 1) * 12) % 12;
            return light - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1));
        }
        return [Channel(0), Channel(8), Channel(4)];
    }
}
