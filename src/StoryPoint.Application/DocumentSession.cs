using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Model;

namespace StoryPoint.Application;

public sealed record CommandOutcome(bool Success, string? Error = null)
{
    public static CommandOutcome Ok { get; } = new(true);
}

public sealed record SessionSnapshot(StoryPackage Package, string? Location, PackageKind Kind, string? Fingerprint);

public sealed class DocumentChangedException(string path)
    : IOException($"'{Path.GetFileName(path)}' was changed on disk after it was opened here.");

/// <summary>
/// An open document: the current value, its undo history, the bytes of its files and where it is saved.
/// This is the only place where the current document changes.
/// </summary>
public sealed class DocumentSession
{
    private const int HistoryLimit = 200;
    private readonly Lock gate = new();
    private readonly LinkedList<(Story Story, string Label)> undo = new();
    private readonly Stack<(Story Story, string Label)> redo = new();
    private readonly Dictionary<string, long> revisions = new(StringComparer.Ordinal);
    private readonly HashSet<string> imported = new(StringComparer.Ordinal);
    private ImmutableDictionary<string, ImmutableArray<byte>> files;
    private Story? saved;
    /// <summary>Identifies the content of the document at <see cref="Location"/> as this session last saw it.</summary>
    private string? stored;

    private DocumentSession(StoryPackage package, string? location, PackageKind kind, bool saved)
    {
        Story = package.Story;
        files = package.Files;
        Location = location;
        Kind = kind;
        this.saved = saved ? package.Story : null;
    }

    public Story Story { get; private set; }
    /// <summary>Grows with every change, including undo and redo.</summary>
    public long Version { get; private set; }
    /// <summary>Where the document was loaded from or saved to; null for a new document.</summary>
    public string? Location { get; private set; }
    public PackageKind Kind { get; private set; }
    public bool IsDirty => !ReferenceEquals(Story, saved);
    public string? UndoLabel => undo.Last?.Value.Label;
    public string? RedoLabel => redo.TryPeek(out var next) ? next.Label : null;
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public event Action? Changed;

    public static Story NewStory(string title = "Untitled") => new()
    {
        Id = Ids.New("doc"),
        Metadata = new Metadata { Title = title },
        Styles = new Styles
        {
            Colors = [new("ink", "#1B1F24"), new("paper", "#FFFFFF"), new("accent", "#0B6E99"), new("muted", "#EEF2F5")],
            Text =
            [
                new("title", new TextProps { Size = 44, Bold = true, Color = "palette:ink" }),
                new("body", new TextProps { Size = 24, Color = "palette:ink" }),
                new("caption", new TextProps { Size = 16, Italic = true, Color = "palette:ink" }),
            ],
            Shapes =
            [
                new("filled", new Paint { Fill = "palette:accent" }),
                new("card", new Paint { Fill = "palette:muted", Stroke = "palette:accent", StrokeWidth = 2, CornerRadius = 12 }),
                new("connector", new Paint { Stroke = "palette:ink", StrokeWidth = 3 }),
            ],
            SlideBorders = [new("panel", new Paint { Stroke = "palette:ink", StrokeWidth = 1.5 })],
        },
        Sections = [new Section { Id = Ids.New("section"), Slides = [new Slide { Id = Ids.New("slide"), Title = "Slide 1" }] }],
    };

    /// <param name="story">What the new document starts with; null for the usual one.</param>
    public static DocumentSession New(Story? story = null) => new(StoryPackage.Of(story ?? NewStory()), null, PackageKind.Folder, saved: true);

    /// <summary>A document of one empty sheet, for composing pages by hand: its PDF has one page per slide, at real size.</summary>
    public static Story NewPages(PageFormat format, Size size)
    {
        var story = NewStory("Pages");
        return story with
        {
            Metadata = story.Metadata with { DefaultSlideSize = size },
            Layout = new PageLayout
            {
                Page = new PageSetup { Format = format, Size = size, MarginTop = 0, MarginRight = 0, MarginBottom = 0, MarginLeft = 0, GapX = 0, GapY = 0 },
                Mode = LayoutMode.Grid, Rows = 1, Columns = 1, AlignX = TextAlign.Center, AlignY = VerticalAlign.Middle,
            },
            Sections = [story.Sections[0] with { Slides = [new Slide { Id = Ids.New("slide"), Title = "Page 1", Size = size }] }],
        };
    }

    public static DocumentSession Open(string path)
    {
        // Taken before reading: a change that arrives meanwhile is then noticed at the next save.
        var kind = Directory.Exists(path) ? PackageKind.Folder : PackageKind.Zip;
        var fingerprint = PackageStore.Fingerprint(path, kind);
        var loaded = PackageStore.Load(path);
        return new(loaded.Package, Path.GetFullPath(path), loaded.Kind, saved: !loaded.Changed)
        {
            Warnings = loaded.Warnings, stored = fingerprint,
        };
    }

    /// <summary>A document with unsaved changes that belongs to <paramref name="location"/>, if any.</summary>
    public static DocumentSession Recover(StoryPackage package, string? location, PackageKind kind, string? fingerprint) =>
        new(package, location, kind, saved: false) { stored = fingerprint };

    /// <summary>What saving now would write, with the place it belongs to.</summary>
    public SessionSnapshot Snapshot()
    {
        lock (gate)
        {
            // Files imported in this session and no longer referenced (for example after undo) are not written.
            var referenced = Story.Resources.Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
            var kept = files.Where(f => referenced.Contains(f.Key) || !imported.Contains(f.Key))
                .ToImmutableDictionary(StringComparer.Ordinal);
            return new SessionSnapshot(new StoryPackage(Story, kept), Location, Kind, stored);
        }
    }

    /// <summary>The bytes of a resource, by its id.</summary>
    public ImmutableArray<byte>? Content(string resourceId) =>
        Story.Resources.FirstOrDefault(r => r.Id == resourceId) is { } resource && files.TryGetValue(resource.Path, out var bytes) ? bytes : null;

    /// <summary>
    /// Makes bytes available to the document and describes them. The returned resource still has to be added with
    /// <see cref="AddResource"/>, in the same batch as whatever uses it. The same content is stored once.
    /// </summary>
    public Resource Import(ReadOnlySpan<byte> bytes, string fileName, ResourceKind kind, string mediaType)
    {
        var hash = StoryPackage.Hash(bytes);
        lock (gate)
        {
            if (Story.Resources.FirstOrDefault(r => r.Sha256 == hash && r.Kind == kind) is { } existing) return existing;
            var extension = new string([.. Path.GetExtension(fileName).ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '.')]);
            var stem = new string([.. Path.GetFileNameWithoutExtension(fileName).Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40)]);
            var folder = kind switch { ResourceKind.Image => "images", ResourceKind.Font => "fonts", ResourceKind.Media => "media", _ => "code" };
            var path = $"resources/{folder}/{hash[..12]}{(stem.Length > 0 ? "-" + stem : "")}{extension}";
            if (!files.ContainsKey(path)) imported.Add(path);
            files = files.SetItem(path, [.. bytes]);
            return new Resource { Id = Ids.New("res"), Kind = kind, Path = path, MediaType = mediaType, Sha256 = hash };
        }
    }

    public CommandOutcome Execute(CommandBatch batch)
    {
        lock (gate)
        {
            Story next;
            try { next = batch.Apply(Story); }
            catch (CommandException e) { return new(false, e.Message); }
            if (ReferenceEquals(next, Story)) return CommandOutcome.Ok;

            var changed = ChangeDetection.Between(Story, next);
            if (batch.BaseVersion is { } seen && changed.FirstOrDefault(id => revisions.GetValueOrDefault(id) > seen) is { } stale)
                return new(false, $"'{stale}' has changed since version {seen}; read the document again.");

            undo.AddLast((Story, batch.Label));
            if (undo.Count > HistoryLimit) undo.RemoveFirst();
            redo.Clear();
            Commit(next, changed);
        }
        Changed?.Invoke();
        return CommandOutcome.Ok;
    }

    public bool Undo()
    {
        lock (gate)
        {
            if (undo.Last is not { } last) return false;
            undo.RemoveLast();
            redo.Push((Story, last.Value.Label));
            Commit(last.Value.Story, ChangeDetection.Between(Story, last.Value.Story));
        }
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        lock (gate)
        {
            if (!redo.TryPop(out var next)) return false;
            undo.AddLast((Story, next.Label));
            Commit(next.Story, ChangeDetection.Between(Story, next.Story));
        }
        Changed?.Invoke();
        return true;
    }

    private void Commit(Story next, IReadOnlyCollection<string> changed)
    {
        Story = next;
        Version++;
        foreach (var id in changed) revisions[id] = Version;
    }

    /// <param name="overwrite">Write even if the document at this location was changed by someone else.</param>
    /// <exception cref="DocumentChangedException">It was, and <paramref name="overwrite"/> is false.</exception>
    public void Save(string path, PackageKind kind, bool overwrite = false)
    {
        lock (gate)
        {
            path = Path.GetFullPath(path);
            if (!overwrite && string.Equals(path, Location, StringComparison.OrdinalIgnoreCase)
                && PackageStore.Fingerprint(path, kind) is { } current && current != stored)
                throw new DocumentChangedException(path);
            PackageStore.Save(Snapshot().Package, path, kind);
            stored = PackageStore.Fingerprint(path, kind);
            Location = path;
            Kind = kind;
            saved = Story;
        }
        Changed?.Invoke();
    }
}

/// <summary>The elements that differ between two versions of a document, found by identity.</summary>
public static class ChangeDetection
{
    public static IReadOnlyCollection<string> Between(Story before, Story after)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);
        if (before with { Sections = after.Sections } != after) changed.Add(after.Id);

        // A section changed if its properties or its list of slides did.
        var oldSections = before.Sections.ToDictionary(s => s.Id);
        var newSections = after.Sections.ToDictionary(s => s.Id);
        if (!oldSections.Keys.SequenceEqual(newSections.Keys)) changed.Add(after.Id);
        foreach (var id in oldSections.Keys.Union(newSections.Keys))
        {
            oldSections.TryGetValue(id, out var a);
            newSections.TryGetValue(id, out var b);
            if (a is null || b is null || a with { Slides = b.Slides } != b
                || !a.Slides.Select(s => s.Id).SequenceEqual(b.Slides.Select(s => s.Id))) changed.Add(id);
        }

        var oldSlides = before.Slides.ToDictionary(s => s.Id);
        var newSlides = after.Slides.ToDictionary(s => s.Id);
        if (!before.Slides.Select(s => s.Id).SequenceEqual(after.Slides.Select(s => s.Id))) changed.Add(after.Id);
        foreach (var id in oldSlides.Keys.Union(newSlides.Keys))
        {
            oldSlides.TryGetValue(id, out var a);
            newSlides.TryGetValue(id, out var b);
            if (ReferenceEquals(a, b)) continue;
            // The slide itself changed if something other than the content of its objects differs.
            if (a is null || b is null || a with { Objects = b.Objects } != b
                || !a.Objects.Select(o => o.Id).SequenceEqual(b.Objects.Select(o => o.Id))) changed.Add(id);

            var was = (a?.Objects ?? []).Flatten().ToDictionary(o => o.Id);
            var now = (b?.Objects ?? []).Flatten().ToDictionary(o => o.Id);
            foreach (var key in was.Keys.Union(now.Keys))
                if (!ReferenceEquals(was.GetValueOrDefault(key), now.GetValueOrDefault(key))) changed.Add(key);
        }
        return changed;
    }
}
