using System.Collections.Immutable;
using System.Security.Cryptography;

namespace StoryPoint.Model;

/// <summary>A size in slide units (inside a slide) or points (on a page).</summary>
public readonly record struct Size(double Width, double Height);

/// <summary>An axis-aligned rectangle: the frame of an object before rotation.</summary>
public readonly record struct Rect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
    public Rect Translate(double dx, double dy) => new(X + dx, Y + dy, Width, Height);
}

public enum ResourceKind { Image, Font, Media, Code }
public enum TextAlign { Left, Center, Right, Justify }
public enum VerticalAlign { Top, Middle, Bottom }
public enum ListKind { None, Bullet, Number }
public enum DashStyle { Solid, Dashed, Dotted }
public enum CodeOverflow { Clip, Wrap, Shrink }
public enum RuleScope { Document, Section, Slide }
public enum BreakKind { None, Row, Page }
public enum LayoutMode { Flow, Grid }
public enum PageFormat { A3, A4, A5, Custom }
public enum SequenceTrigger { Enter, Advance, Command }
public enum AnimatedProperty { X, Y, Width, Height, Rotation, Opacity }

/// <summary>Stable identifiers: a type prefix and a random part. Generated once, never reused.</summary>
public static class Ids
{
    private const string Alphabet = "abcdefghijkmnpqrstuvwxyz23456789";

    public static string New(string prefix) => prefix + "-" + RandomNumberGenerator.GetString(Alphabet, 10);

    /// <summary>A letter or underscore followed by letters, digits, '_', '-' or '.'.</summary>
    public static bool IsValid(string id) =>
        id.Length is > 0 and <= 128 && (char.IsAsciiLetter(id[0]) || id[0] == '_')
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}

public static class Colors
{
    public const string PalettePrefix = "palette:";

    /// <summary>#RRGGBB, #RRGGBBAA or palette:colorId.</summary>
    public static bool IsValid(string color)
    {
        if (color.StartsWith(PalettePrefix, StringComparison.Ordinal)) return Ids.IsValid(color[PalettePrefix.Length..]);
        return color.Length is 7 or 9 && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit);
    }
}

public static class SlidePresets
{
    public static readonly ImmutableArray<(string Name, Size Size)> All =
    [
        ("Landscape", new(960, 540)),
        ("Square", new(720, 720)),
        ("Portrait", new(540, 960)),
        ("Tall narrow", new(360, 960)),
        // Sheets of paper in points, for pages composed by hand: exported to PDF they keep their real size.
        ("A4", new(595.276, 841.89)),
        ("A4 landscape", new(841.89, 595.276)),
        ("A3", new(841.89, 1190.551)),
        ("A3 landscape", new(1190.551, 841.89)),
    ];

    public static Size Landscape => All[0].Size;
}
