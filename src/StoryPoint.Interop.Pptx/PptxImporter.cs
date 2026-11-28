using System.Collections.Immutable;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using StoryPoint.Application;
using StoryPoint.Format;
using StoryPoint.Model;
using static StoryPoint.Interop.Pptx.Ml;

namespace StoryPoint.Interop.Pptx;

/// <summary>
/// Reads a .pptx into a new document. The file is untrusted: its size and content are limited, external references
/// are not followed, and nothing in it is run.
/// </summary>
internal sealed class PptxImporter
{
    public const long MaxFileBytes = 100L * 1024 * 1024;
    private const long MaxExpandedBytes = 600L * 1024 * 1024;
    private const long MaxPartCharacters = 20_000_000;
    private const int MaxEntries = 10_000, MaxSlides = 2000, MaxObjects = 20_000, MaxImageBytes = 20 * 1024 * 1024;

    private readonly Dictionary<OpenXmlPart, XElement> xml = new();
    private readonly Dictionary<string, Resource> pictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImmutableArray<byte>> files = new(StringComparer.Ordinal);
    private long expanded;
    private int objects;

    private PptxImporter() { }

    public Report Report { get; } = new();
    /// <summary>The names of the fonts the text asks for.</summary>
    public ISet<string> Fonts { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

    public static PresentationImport Run(byte[] bytes, string fileName)
    {
        if (bytes.Length > MaxFileBytes) throw new ConversionException("The file is larger than 100 MB.");
        try
        {
            Check(bytes);
            using var stream = new MemoryStream(bytes, writable: false);
            using var document = PresentationDocument.Open(stream, isEditable: false);
            return new PptxImporter().Convert(document, fileName);
        }
        // Damaged files fail in many ways; all of them mean the same to the caller.
        catch (Exception e) when (e is not (ConversionException or OutOfMemoryException))
        {
            throw new ConversionException($"The file could not be read as a PowerPoint presentation. {e.Message}", e);
        }
    }

    private static void Check(byte[] bytes)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries) throw new ConversionException("The file has too many parts.");
            if (archive.Entries.Sum(e => e.Length) > MaxExpandedBytes) throw new ConversionException("The content of the file is too large.");
        }
        catch (InvalidDataException e)
        {
            throw new ConversionException("This is not a .pptx file. Older .ppt files and files protected by a password cannot be read.", e);
        }
    }

    public void Count()
    {
        if (++objects > MaxObjects) throw new ConversionException($"The presentation has more than {MaxObjects} objects.");
    }

    /// <summary>The content of a part, read once.</summary>
    public XElement Xml(OpenXmlPart part)
    {
        if (xml.TryGetValue(part, out var known)) return known;
        using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPartCharacters,
        });
        var root = XDocument.Load(reader).Root ?? throw new ConversionException("A part of the file is empty.");
        return xml[part] = root;
    }

    private Sheet? Sheet(OpenXmlPart? part) => part is null ? null : new Sheet(part, Xml(part));

    /// <summary>Copies a picture into the new document; null when it cannot be used.</summary>
    public string? Picture(OpenXmlPart owner, XElement blip, int slide)
    {
        var id = (string?)blip.Attribute(R + "embed");
        if (id is null || !owner.TryGetPartById(id, out var part) || part is not ImagePart image)
        {
            Report.Add(NoteKind.Ignored, "Pictures linked from outside the file were not fetched.", slide);
            return null;
        }
        using var stream = image.GetStream(FileMode.Open, FileAccess.Read);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (memory.Length + count > MaxImageBytes)
            {
                Report.Add(NoteKind.Lost, "Pictures larger than 20 MB were left out.", slide);
                return null;
            }
            memory.Write(buffer, 0, count);
        }
        var bytes = memory.ToArray();
        if (ImageInfo.Read(bytes) is not { } info)
        {
            Report.Add(NoteKind.Lost, $"Pictures of type {Read.Name(image.ContentType, 60)} were left out (PNG, JPEG, GIF and WebP are read).", slide);
            return null;
        }
        var hash = StoryPackage.Hash(bytes);
        if (pictures.TryGetValue(hash, out var known)) return known.Id;
        if ((expanded += bytes.Length) > MaxExpandedBytes) throw new ConversionException("The pictures of the file are too large.");
        var extension = info.MediaType[(info.MediaType.IndexOf('/') + 1)..];
        var resource = new Resource
        {
            Id = Ids.New("res"), Kind = ResourceKind.Image, Path = $"resources/images/{hash[..16]}.{extension}",
            MediaType = info.MediaType, Sha256 = hash,
        };
        pictures[hash] = resource;
        files[resource.Path] = [.. bytes];
        return resource.Id;
    }

    private PresentationImport Convert(PresentationDocument document, string fileName)
    {
        var presentation = document.PresentationPart ?? throw new ConversionException("The file has no presentation in it.");
        var root = Xml(presentation);
        var extent = root.Element(P + "sldSz");
        double Side(string name, double standard) =>
            Math.Round(Math.Clamp((Read.Long(extent, name) ?? (long)(standard * EmuPerUnit)) / EmuPerUnit, 1, 100_000), 3);
        var size = new Size(Side("cx", 960), Side("cy", 540));
        var defaultText = root.Element(P + "defaultTextStyle");

        var entries = (root.Element(P + "sldIdLst")?.Elements(P + "sldId") ?? []).ToList();
        if (entries.Count > MaxSlides) throw new ConversionException($"The presentation has more than {MaxSlides} slides.");
        var slides = new List<(string Number, Slide Slide)>();
        foreach (var entry in entries)
        {
            var relation = (string?)entry.Attribute(R + "id");
            if (relation is null || !presentation.TryGetPartById(relation, out var found) || found is not SlidePart part) continue;
            var number = slides.Count + 1;
            var slide = Sheet(part)!;
            var layout = Sheet(part.SlideLayoutPart);
            var masterPart = part.SlideLayoutPart?.SlideMasterPart;
            var master = Sheet(masterPart);
            var themePart = masterPart?.ThemePart;
            var colorMap = slide.Xml.Element(P + "clrMapOvr")?.Element(A + "overrideClrMapping") ?? master?.Xml.Element(P + "clrMap");
            var theme = new ImportTheme(themePart is null ? null : Xml(themePart), colorMap);
            Notes(part, slide.Xml, number);
            var converted = new ImportSlide(this, slide, layout, master, theme, defaultText, number).Convert(Ids.New("slide"), size);
            slides.Add(((string?)entry.Attribute("id") ?? "", converted));
        }

        if (presentation.VbaProjectPart is not null) Report.Add(NoteKind.Ignored, "Macros were not imported and are never run.");
        if (root.Element(P + "embeddedFontLst") is not null) Report.Add(NoteKind.Ignored, "Fonts embedded in the file were not imported.");
        var substituted = Fonts.Where(f => !f.StartsWith("DejaVu", StringComparison.OrdinalIgnoreCase)).ToList();
        if (substituted.Count > 0)
            Report.Add(NoteKind.Adapted, "StoryPoint draws with its own fonts, so lines may wrap differently. Substituted: "
                + string.Join(", ", substituted.Take(12)) + (substituted.Count > 12 ? ", …" : "") + ".");

        var title = Read.Name(document.PackageProperties.Title) ?? Read.Name(Path.GetFileNameWithoutExtension(fileName)) ?? "Imported presentation";
        var story = DocumentSession.NewStory(title);
        story = story with
        {
            Metadata = story.Metadata with { DefaultSlideSize = size },
            Resources = [.. pictures.Values],
            Sections = Sections(root, slides),
        };
        if (StoryValidator.Validate(story) is { Count: > 0 } problems)
            throw new ConversionException($"The file produced a document that is not valid: {problems[0]}");
        return new PresentationImport(new StoryPackage(story, files.ToImmutableDictionary(StringComparer.Ordinal)), Report.Notes);
    }

    private void Notes(SlidePart part, XElement slide, int number)
    {
        if (slide.Descendants(P + "transition").Any()) Report.Add(NoteKind.Lost, "Transitions were not imported.", number);
        if (slide.Element(P + "timing")?.Descendants(P + "cTn").Skip(1).Any() == true) Report.Add(NoteKind.Lost, "Animations were not imported.", number);
        if (!Read.Bool(slide, "show", true)) Report.Add(NoteKind.Adapted, "Hidden slides are shown.", number);
        if (slide.Descendants(A + "hlinkClick").Any() || slide.Descendants(A + "hlinkHover").Any())
            Report.Add(NoteKind.Ignored, "Links and click actions were removed.", number);
        if (part.Parts.Any(p => p.OpenXmlPart.RelationshipType.Contains("comment", StringComparison.OrdinalIgnoreCase)))
            Report.Add(NoteKind.Lost, "Comments were not imported.", number);
    }

    private ImmutableArray<Section> Sections(XElement root, List<(string Number, Slide Slide)> slides)
    {
        var listed = root.Element(P + "extLst")?.Elements(P + "ext").Elements(P14 + "sectionLst").Elements(P14 + "section").Take(MaxSlides).ToList() ?? [];
        var remaining = slides.ToList();
        var sections = new List<Section>();
        foreach (var section in listed)
        {
            var own = new List<Slide>();
            foreach (var reference in section.Elements(P14 + "sldIdLst").Elements(P14 + "sldId"))
            {
                var index = remaining.FindIndex(s => s.Number == (string?)reference.Attribute("id"));
                if (index < 0) continue;
                own.Add(remaining[index].Slide);
                remaining.RemoveAt(index);
            }
            sections.Add(new Section { Id = Ids.New("section"), Name = Read.Name((string?)section.Attribute("name")) ?? "Section", Slides = [.. own] });
        }
        if (sections.Count == 0) return [new Section { Id = Ids.New("section"), Slides = [.. remaining.Select(s => s.Slide)] }];
        if (remaining.Count > 0) sections[^1] = sections[^1] with { Slides = [.. sections[^1].Slides, .. remaining.Select(s => s.Slide)] };
        // Section order is the order of the slides: sections listed in another order are put right.
        var order = slides.Select((s, i) => (s.Slide.Id, i)).ToDictionary(s => s.Id, s => s.i);
        var arranged = sections.OrderBy(s => s.Slides.IsEmpty ? int.MaxValue : s.Slides.Min(x => order[x.Id])).ToList();
        if (!arranged.SelectMany(s => s.Slides).Select(s => order[s.Id]).SequenceEqual(Enumerable.Range(0, slides.Count)))
            Report.Add(NoteKind.Adapted, "The slides follow the order of their sections.");
        return [.. arranged];
    }
}
