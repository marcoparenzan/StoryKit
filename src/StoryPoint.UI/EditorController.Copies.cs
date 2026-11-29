using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Geometry;
using StoryPoint.Layout;
using StoryPoint.Model;

namespace StoryPoint.UI;

/// <summary>
/// Composing pages by hand: slides copied from other documents, taken again from them, laid out on a surface, and
/// objects that are hidden instead of removed.
/// </summary>
public sealed partial class EditorController
{
    private const double CopyMargin = 36;
    private const double CopyGap = 12;
    private static readonly Paint CopyBorder = new() { Stroke = "#1B1F24", StrokeWidth = 1.5 };

    /// <summary>Starts a document of empty sheets.</summary>
    public void NewPages(PageFormat format, Size size)
    {
        Load(DocumentSession.New(DocumentSession.NewPages(format, size)), null);
        Report("New pages. Import slides to compose them.");
    }

    // ───── the other document ─────

    /// <summary>Reads another document, as it was last saved, to show and copy its slides; null with the reason in the message.</summary>
    public DocumentSession? ReadSource(string path)
    {
        DocumentSession? source = null;
        if (Try(() => source = DocumentSession.Open(DocumentPath(path)))) recent.Add(source!.Location!);
        return source;
    }

    /// <summary>Whether the panel with the slides of another document is open.</summary>
    public bool ShowsImport { get; private set; }
    /// <summary>The document whose slides the panel offers. It stays chosen while other work goes on.</summary>
    public DocumentSession? SourceDocument { get; private set; }
    /// <summary>Whether slides added from now on get a border.</summary>
    public bool BorderCopies { get; set; } = true;
    private DateTime sourceWritten;

    /// <summary>
    /// Opens the panel on the document used for this one: the one chosen before, otherwise the original of its latest
    /// copy, otherwise the latest document used.
    /// </summary>
    /// <param name="anyPlace">Whether documents outside the documents folder may be read.</param>
    public void ShowImport(bool anyPlace)
    {
        ShowsImport = true;
        if (SourceDocument is { Location: { } chosen } && !IsThisDocument(chosen)) RefreshSource();
        else
        {
            SourceDocument = null;
            var used = CopiedSlides.Reverse().Select(c => c.Source).OfType<SlideSource>().Select(s => TryFind(s, anyPlace)).OfType<string>();
            foreach (var path in used.Concat(KnownDocuments(anyPlace)))
                if (Quietly(path) is { } source)
                {
                    Keep(source);
                    break;
                }
        }
        Notify();
    }

    public void CloseImport()
    {
        ShowsImport = false;
        Notify();
    }

    /// <summary>Chooses the document of the panel.</summary>
    public bool ChooseSource(string path)
    {
        if (ReadSource(path) is not { } source) return false;
        Keep(source);
        (Message, MessageIsError) = (null, false);
        Notify();
        return true;
    }

    /// <summary>Reads the document of the panel again if it was saved since it was read.</summary>
    public void RefreshSource()
    {
        if (SourceDocument?.Location is not { } path || Written(path) == sourceWritten) return;
        if (Quietly(path) is { } source) Keep(source);
    }

    /// <summary>
    /// Documents whose slides can be offered: those used lately, those the copies of this document come from, and
    /// those of the documents folder. The open document is not among them.
    /// </summary>
    public IReadOnlyList<string> KnownDocuments(bool anyPlace) =>
    [
        .. recent.List()
            .Concat(CopiedSlides.Select(c => c.Source).OfType<SlideSource>().Select(s => TryFind(s, anyPlace)).OfType<string>())
            .Concat(Workspace.List().Select(e => Workspace.PathOf(e.Name, e.Kind)))
            .Where(p => (anyPlace || IsInWorkspace(p)) && Path.Exists(p) && !IsThisDocument(p))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    private bool IsThisDocument(string path) => string.Equals(path, Session.Location, StringComparison.OrdinalIgnoreCase);

    private void Keep(DocumentSession source)
    {
        SourceDocument = source;
        sourceWritten = Written(source.Location!);
    }

    private static DateTime Written(string path) =>
        File.GetLastWriteTimeUtc(Directory.Exists(path) ? Path.Combine(path, StoryYaml.FileName) : path);

    private static DocumentSession? Quietly(string path)
    {
        try { return DocumentSession.Open(path); }
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private string? TryFind(SlideSource source, bool anyPlace)
    {
        try { return FindSource(source, anyPlace); }
        catch (IOException) { return null; }
    }

    /// <summary>The numbers of the slides of this document that show a copy of a slide of the panel.</summary>
    public IReadOnlyList<int> PagesWith(string sourceSlideId)
    {
        if (SourceDocument?.Location is not { } location) return [];
        var wanted = new SlideSource(SourceName(location), sourceSlideId);
        return [.. Session.Story.Slides.Select((slide, i) => (slide, Number: i + 1))
            .Where(x => x.slide.Objects.Flatten().OfType<SlideObject>().Any(c => c.Source is { } from
                && from.Slide == wanted.Slide && string.Equals(from.Document, wanted.Document, StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.Number)];
    }

    /// <summary>
    /// Copies one slide of the document of the panel onto the current slide: at a point, or in the first free place.
    /// Its longer side is that of the copy added before it, so that a page fills up evenly with upright and wide slides.
    /// </summary>
    /// <param name="at">Where its centre goes, in slide units.</param>
    public bool AddFromSource(string slideId, Vec? at = null)
    {
        RefreshSource();
        if (!HasSlide || SourceDocument is not { Location: { } location } source) return false;
        if (source.Story.FindSlide(slideId) is not { } slide)
        {
            Report("That slide is no longer in the document.", error: true);
            return false;
        }
        var copier = new SlideCopier(Session);
        Slide? copy = null;
        if (!Try(() => copy = copier.Copy(source, slide))) return false;

        var surface = Slide.Size;
        var shortest = Math.Min(surface.Width, surface.Height);
        var (margin, gap) = (Math.Min(30, shortest * 0.05), Math.Min(CopyGap, shortest * 0.02));
        var shown = Slide.Objects.Where(o => !o.Hidden).ToList();
        var side = shown.OfType<SlideObject>().LastOrDefault() is { } before
            ? Math.Max(before.Frame.Width, before.Frame.Height)
            : (surface.Width - 2 * margin - gap) / 2;
        var scale = new[] { side / Math.Max(copy!.Size.Width, copy.Size.Height),
            (surface.Width - 2 * margin) / copy.Size.Width, (surface.Height - 2 * margin) / copy.Size.Height }.Min();
        var size = new Size(Math.Round(copy.Size.Width * scale, 3), Math.Round(copy.Size.Height * scale, 3));

        var crowded = false;
        Rect frame;
        if (at is { } point)
            frame = new Rect(
                Math.Round(Math.Clamp(point.X - size.Width / 2, 0, Math.Max(surface.Width - size.Width, 0)), 3),
                Math.Round(Math.Clamp(point.Y - size.Height / 2, 0, Math.Max(surface.Height - size.Height, 0)), 3),
                size.Width, size.Height);
        else
        {
            // Something that covers nearly everything, such as a frame around the page, does not take the room.
            var taken = shown.Select(Shapes.Bounds).Where(b => b.Width * b.Height < 0.8 * surface.Width * surface.Height).ToList();
            if (SlideArrangement.FreeSpot(surface, taken, size, margin, gap) is { } free) frame = free;
            else
            {
                crowded = true;
                frame = new Rect(Math.Round((surface.Width - size.Width) / 2, 3), Math.Round((surface.Height - size.Height) / 2, 3), size.Width, size.Height);
                while (Slide.Objects.Any(o => o.Frame.X == frame.X && o.Frame.Y == frame.Y))
                    frame = frame.Translate(DuplicateOffset, DuplicateOffset);
            }
        }

        var item = new SlideObject
        {
            Id = Model.Ids.New("obj"), Frame = frame, Content = copy,
            Source = new SlideSource(SourceName(location), copy.Id),
            Paint = BorderCopies ? CopyBorder : Paint.None,
        };
        if (!Execute("Add slide copy", [.. copier.Commands, new AddObjects(Slide.Id, [item])])) return false;
        Select(item.Id);
        if (crowded) Report("There is no free room here: the slide was put in the middle. Move it, or add a new page.");
        return true;
    }

    /// <summary>Adds to the current slide every slide of the panel that the document does not show yet.</summary>
    public bool AddRemaining()
    {
        RefreshSource();
        if (SourceDocument is not { } source) return false;
        var left = source.Story.Slides.Select(s => s.Id).Where(id => PagesWith(id).Count == 0).ToList();
        return ImportSlides(source, left, BorderCopies);
    }

    /// <summary>How a copy remembers its document: by name in the documents folder, otherwise by its full path.</summary>
    private string SourceName(string path) => IsInWorkspace(path) ? Path.GetFileName(path) : path;

    private bool IsInWorkspace(string path) => string.Equals(
        Path.GetDirectoryName(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Workspace.Root), StringComparison.OrdinalIgnoreCase);

    /// <summary>The place of the document a copy comes from.</summary>
    /// <param name="anyPlace">Whether documents outside the documents folder may be read, as the desktop application does.</param>
    /// <exception cref="IOException">It cannot be read from here.</exception>
    private string FindSource(SlideSource source, bool anyPlace)
    {
        var name = source.Document;
        IEnumerable<string> candidates;
        if (Path.IsPathFullyQualified(name))
        {
            // A document must not make the program connect to another computer on its own.
            if (name.StartsWith(@"\\", StringComparison.Ordinal) || name.StartsWith("//", StringComparison.Ordinal))
                throw new IOException($"'{name}' is on the network: use Choose original.");
            if (!anyPlace && !IsInWorkspace(name))
                throw new IOException($"'{Path.GetFileName(name)}' is outside the documents folder: use Choose original.");
            candidates = [name];
        }
        else
        {
            if (name.Contains('/') || !PackagePath.IsSafe(name)) throw new IOException($"'{name}' is not the name of a document.");
            candidates = anyPlace && Path.GetDirectoryName(Session.Location) is { } beside
                ? [Path.Combine(Workspace.Root, name), Path.Combine(beside, name)]
                : [Path.Combine(Workspace.Root, name)];
        }
        return candidates.FirstOrDefault(Path.Exists) ?? throw new IOException($"'{name}' was not found: use Choose original.");
    }

    // ───── copies ─────

    public IEnumerable<SlideObject> CopiedSlides => Session.Story.Slides.SelectMany(s => s.Objects.Flatten()).OfType<SlideObject>();

    /// <summary>
    /// Copies slides of another document onto the current slide, in the order they have there. On an empty slide they
    /// are laid out in a grid; otherwise they are added in the middle, one over the other.
    /// </summary>
    public bool ImportSlides(DocumentSession source, IReadOnlyCollection<string> slideIds, bool bordered)
    {
        var chosen = source.Story.Slides.Where(s => slideIds.Contains(s.Id)).ToList();
        if (!HasSlide || chosen.Count == 0 || source.Location is not { } location) return false;

        var copier = new SlideCopier(Session);
        var copies = new List<Slide>();
        if (!Try(() => copies.AddRange(chosen.Select(s => copier.Copy(source, s))))) return false;

        var surface = Slide.Size;
        var shortest = Math.Min(surface.Width, surface.Height);
        var frames = Slide.Objects.All(o => o.Hidden)
            ? SlideArrangement.Arrange(surface, [.. copies.Select(c => c.Size)], ArrangeMode.Grid, 0,
                Math.Min(CopyMargin, shortest * 0.05), Math.Min(CopyGap, shortest * 0.02))
            : [];
        if (frames.IsEmpty) frames = [.. copies.Select((copy, i) => Added(copy.Size, i))];

        var objects = copies.Select((copy, i) => (VisualObject)new SlideObject
        {
            Id = Model.Ids.New("obj"), Frame = frames[i], Content = copy,
            Source = new SlideSource(SourceName(location), copy.Id),
            Paint = bordered ? CopyBorder : Paint.None,
        }).ToImmutableArray();
        if (!Execute("Import slides", [.. copier.Commands, new AddObjects(Slide.Id, objects)])) return false;
        Select(objects.Select(o => o.Id));
        Report($"Imported {Count(objects.Length, "slide")} from {Path.GetFileName(location)}.");
        return true;

        Rect Added(Size size, int index)
        {
            var scale = Math.Min(surface.Width * 0.4 / size.Width, surface.Height * 0.8 / size.Height);
            var (w, h) = (Math.Round(size.Width * scale, 3), Math.Round(size.Height * scale, 3));
            var frame = new Rect(Math.Round((surface.Width - w) / 2) + index * DuplicateOffset, Math.Round((surface.Height - h) / 2) + index * DuplicateOffset, w, h);
            while (Slide.Objects.Any(o => o.Frame.X == frame.X && o.Frame.Y == frame.Y))
                frame = frame.Translate(DuplicateOffset, DuplicateOffset);
            return frame;
        }
    }

    /// <summary>Gives a copy another original, chosen by the person.</summary>
    public bool ReplaceCopy(string objectId, DocumentSession source, string slideId)
    {
        if (source.Story.FindSlide(slideId) is not { } slide || source.Location is not { } location) return false;
        var copier = new SlideCopier(Session);
        Slide? copy = null;
        if (!Try(() => copy = copier.Copy(source, slide))) return false;
        if (!Execute("Replace copied slide",
                [.. copier.Commands, new ReplaceCopiedSlide(objectId, copy!, new SlideSource(SourceName(location), slideId))])) return false;
        Report($"The slide now comes from {Path.GetFileName(location)}.");
        return true;
    }

    /// <summary>
    /// Takes copies again from their documents, as these were last saved. Position, width and border stay. What cannot
    /// be updated is left as it is and named in the message.
    /// </summary>
    /// <param name="anyPlace">Whether documents outside the documents folder may be read.</param>
    public void UpdateCopies(IReadOnlyCollection<string> objectIds, bool anyPlace)
    {
        var copier = new SlideCopier(Session);
        var documents = new Dictionary<string, DocumentSession>(StringComparer.OrdinalIgnoreCase);
        var changes = new List<ICommand>();
        var problems = new List<string>();
        var current = 0;
        foreach (var target in CopiedSlides.Where(c => objectIds.Contains(c.Id)))
        {
            var title = target.Content.Title.Length == 0 ? "A slide" : $"'{target.Content.Title}'";
            if (target.Source is not { } from)
            {
                problems.Add($"{title} does not say where it comes from: use Choose original.");
                continue;
            }
            try
            {
                var path = FindSource(from, anyPlace);
                if (!documents.TryGetValue(path, out var source)) documents[path] = source = DocumentSession.Open(path);
                if (source.Story.FindSlide(from.Slide) is not { } slide)
                {
                    problems.Add($"{title} is no longer in {Path.GetFileName(path)}.");
                    continue;
                }
                var copy = copier.Copy(source, slide);
                if (SlideCopier.Same(copy, target.Content)) current++;
                else changes.Add(new ReplaceCopiedSlide(target.Id, copy, from));
            }
            catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                problems.Add($"{title}: {e.Message}");
            }
        }
        if (changes.Count > 0 && !Execute("Update copied slides", [.. copier.Commands, .. changes])) return;

        var done = new List<string>();
        if (changes.Count > 0) done.Add($"Updated {Count(changes.Count, "slide")}.");
        if (current > 0) done.Add($"{Count(current, "slide")} already up to date.");
        done.AddRange(problems.Distinct());
        Report(done.Count > 0 ? string.Join(" ", done) : "There is no copied slide to update.", problems.Count > 0);
    }

    private static string Count(int number, string noun) => number == 1 ? $"1 {noun}" : $"{number} {noun}s";

    // ───── laying out ─────

    /// <summary>What laying out would move: the selected slides and pictures, or without a selection all the copied slides.</summary>
    public IReadOnlyList<VisualObject> ToLayOut() =>
    [
        .. Slide.Objects.Where(o => !o.Hidden && (selection.Count == 0
            ? o is SlideObject
            : o is SlideObject or ImageObject && selection.Contains(o.Id))),
    ];

    /// <summary>Computes the places of slides and pictures again, in their order from back to front.</summary>
    public bool LayOut(ArrangeMode mode, int columns, double margin, double gap)
    {
        var items = ToLayOut();
        if (items.Count == 0)
        {
            Report("There is no copied slide or picture to lay out.", error: true);
            return false;
        }
        // A slide keeps its own proportions even if its frame had others.
        var sizes = items.Select(o => o is SlideObject s ? s.Content.Size : new Size(Math.Max(o.Frame.Width, 1), Math.Max(o.Frame.Height, 1))).ToList();
        var frames = SlideArrangement.Arrange(Slide.Size, sizes, mode, columns, margin, gap);
        if (frames.IsEmpty)
        {
            Report("The margins and spaces leave no room.", error: true);
            return false;
        }
        return Execute("Lay out", new SetFrames([.. items.Select((o, i) => new FrameChange(o.Id, frames[i], 0))]));
    }

    // ───── hiding ─────

    public IEnumerable<VisualObject> HiddenObjects => HasSlide ? Slide.Objects.Flatten().Where(o => o.Hidden) : [];

    public void HideSelection() => OnSelection("Hide", ids => new SetHidden(ids, true));

    public void Unhide(params ImmutableArray<string> ids)
    {
        if (!ids.IsEmpty && Execute("Show", new SetHidden(ids, false))) Select(ids);
    }

    /// <summary>A few words to recognise an object in a list.</summary>
    public static string Label(VisualObject item)
    {
        var words = item.Name
            ?? (item switch { TextObject t => t.Body.PlainText, SlideObject s => s.Content.Title, _ => null })?.ReplaceLineEndings(" ").Trim();
        if (string.IsNullOrEmpty(words)) return $"{Rules.ObjectQuery.TypeOf(item)} {item.Id}";
        return words.Length > 30 ? words[..30] + "…" : words;
    }
}
