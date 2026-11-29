using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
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
        Try(() => source = DocumentSession.Open(DocumentPath(path)));
        return source;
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
            catch (Exception e) when (e is StoryFormatException or IOException or UnauthorizedAccessException or ArgumentException)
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
