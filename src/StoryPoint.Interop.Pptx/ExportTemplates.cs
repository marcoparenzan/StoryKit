using System.Xml.Linq;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>The parts PowerPoint requires around the slides: a theme, one master with a blank layout, a notes master.</summary>
internal static class ExportTemplates
{
    public static object[] Namespaces =>
    [
        new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", R), new XAttribute(XNamespace.Xmlns + "p", P),
    ];

    private static XElement ColorMap => new(P + "clrMap",
        new[] { "bg1=lt1", "tx1=dk1", "bg2=lt2", "tx2=dk2", "accent1=accent1", "accent2=accent2", "accent3=accent3", "accent4=accent4",
                "accent5=accent5", "accent6=accent6", "hlink=hlink", "folHlink=folHlink" }
            .Select(pair => pair.Split('=')).Select(p => new XAttribute(p[0], p[1])));

    public static XElement Tree(params object?[] shapes) => new(P + "spTree",
        new XElement(P + "nvGrpSpPr",
            new XElement(P + "cNvPr", new XAttribute("id", 1), new XAttribute("name", "")),
            new XElement(P + "cNvGrpSpPr"), new XElement(P + "nvPr")),
        new XElement(P + "grpSpPr"),
        shapes);

    public static XElement SameColors => new(P + "clrMapOvr", new XElement(A + "masterClrMapping"));

    public static XElement Master(string layoutRelation) => new(P + "sldMaster", Namespaces,
        new XElement(P + "cSld", Tree()),
        ColorMap,
        new XElement(P + "sldLayoutIdLst",
            new XElement(P + "sldLayoutId", new XAttribute("id", 2147483649u), new XAttribute(R + "id", layoutRelation))));

    public static XElement Layout() => new(P + "sldLayout", Namespaces, new XAttribute("type", "blank"), new XAttribute("preserve", 1),
        new XElement(P + "cSld", new XAttribute("name", "Blank"), Tree()),
        SameColors);

    public static XElement NotesMaster() => new(P + "notesMaster", Namespaces,
        new XElement(P + "cSld", Tree(
            Placeholder(2, "Slide image", "sldImg", 2, 381000, 685800, 6096000, 3429000),
            Placeholder(3, "Notes", "body", 1, 685800, 4343400, 5486400, 4114800))),
        ColorMap);

    private static XElement Placeholder(int id, string name, string type, int index, long x, long y, long width, long height) =>
        new(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", 1))),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", type), new XAttribute("idx", index)))),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", x), new XAttribute("y", y)),
                    new XElement(A + "ext", new XAttribute("cx", width), new XAttribute("cy", height))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))));

    public static XElement Theme(string name)
    {
        static XElement Rgb(string value) => new(A + "srgbClr", new XAttribute("val", value));
        XElement Font(string kind) => new(A + kind,
            new XElement(A + "latin", new XAttribute("typeface", "Calibri")),
            new XElement(A + "ea", new XAttribute("typeface", "")),
            new XElement(A + "cs", new XAttribute("typeface", "")));
        static XElement Fill() => new(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr")));
        static XElement Line(int width) => new(A + "ln", new XAttribute("w", width), Fill());
        static XElement Effect() => new(A + "effectStyle", new XElement(A + "effectLst"));

        (string, string)[] colors =
        [
            ("dk1", "000000"), ("lt1", "FFFFFF"), ("dk2", "1B1F24"), ("lt2", "EEF2F5"), ("accent1", "0B6E99"), ("accent2", "D9822B"),
            ("accent3", "3C8D40"), ("accent4", "8E5AA8"), ("accent5", "C0392B"), ("accent6", "607D8B"), ("hlink", "0563C1"), ("folHlink", "954F72"),
        ];
        return new XElement(A + "theme", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("name", name),
            new XElement(A + "themeElements",
                new XElement(A + "clrScheme", new XAttribute("name", name), colors.Select(c => new XElement(A + c.Item1, Rgb(c.Item2)))),
                new XElement(A + "fontScheme", new XAttribute("name", name), Font("majorFont"), Font("minorFont")),
                new XElement(A + "fmtScheme", new XAttribute("name", name),
                    new XElement(A + "fillStyleLst", Fill(), Fill(), Fill()),
                    new XElement(A + "lnStyleLst", Line(6350), Line(12700), Line(19050)),
                    new XElement(A + "effectStyleLst", Effect(), Effect(), Effect()),
                    new XElement(A + "bgFillStyleLst", Fill(), Fill(), Fill()))));
    }
}
