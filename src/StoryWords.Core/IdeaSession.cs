using System.Text;

namespace StoryWords;

/// <summary>The folder of the ideas of a person.</summary>
public sealed class IdeaFolder(string root) : DocumentFolder(root, IdeaFormat.FileName, IdeaFormat.ZipExtension);

public sealed class DocumentChangedException(string path)
    : IOException($"'{Path.GetFileName(path)}' was changed on disk after it was read here.");

/// <summary>
/// An open document: the current value, its undo history, the bytes of its files and where it is kept. This is the only
/// place where the current document changes.
/// </summary>
public sealed class IdeaSession
{
    private const int HistoryLimit = 200;
    private readonly LinkedList<(Idea Idea, string Label)> undo = new();
    private readonly Stack<(Idea Idea, string Label)> redo = new();
    private ImmutableDictionary<string, ImmutableArray<byte>> files;
    private string? stored;
    private Idea? saved;

    private IdeaSession(Idea idea, ImmutableDictionary<string, ImmutableArray<byte>> files, string location, PackageKind kind)
    {
        (Idea, this.files, Location, Kind) = (idea, files, location, kind);
    }

    public Idea Idea { get; private set; }
    public string Location { get; }
    public PackageKind Kind { get; }
    /// <summary>The name shown for the document.</summary>
    public string Name => Path.GetFileName(Location);
    public bool IsSaved => ReferenceEquals(Idea, saved);
    public string? UndoLabel => undo.Last?.Value.Label;
    public string? RedoLabel => redo.TryPeek(out var next) ? next.Label : null;
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>Writes a new document and opens it.</summary>
    /// <exception cref="IOException">Something is already at the path.</exception>
    public static IdeaSession Create(string path, Idea idea)
    {
        if (Path.Exists(path)) throw new IOException($"'{Path.GetFileName(path)}' already exists.");
        var session = new IdeaSession(idea, ImmutableDictionary<string, ImmutableArray<byte>>.Empty.WithComparers(StringComparer.Ordinal),
            Path.GetFullPath(path), PackageKind.Folder);
        session.Save();
        return session;
    }

    /// <exception cref="DocumentFormatException">The document cannot be read.</exception>
    public static IdeaSession Open(string path, PackageLimits? limits = null)
    {
        path = Path.GetFullPath(path);
        var kind = Directory.Exists(path) ? PackageKind.Folder : PackageKind.Zip;
        // Taken before reading: a change that arrives meanwhile is then noticed at the next save.
        var fingerprint = Fingerprint(path, kind);
        var (_, read) = PackageFiles.Read(path, limits);
        if (!read.Remove(IdeaFormat.FileName, out var structure)) throw new DocumentFormatException($"The document has no {IdeaFormat.FileName}.");
        var idea = IdeaFormat.Read(PackageFiles.Text(structure, IdeaFormat.FileName), id =>
        {
            var name = IdeaFormat.ThemeFile(id);
            return read.TryGetValue(name, out var bytes) ? PackageFiles.Text(bytes, name) : null;
        });

        var warnings = new List<string>();
        var attached = idea.Files.Select(file =>
        {
            if (!read.TryGetValue(file.Path, out var bytes)) throw new DocumentFormatException($"{file.Id}: the file '{file.Path}' is missing.");
            var hash = PackageFiles.Hash(bytes);
            if (hash == file.Sha256) return file;
            warnings.Add($"'{file.Name}' was changed outside StoryWords.");
            return file with { Sha256 = hash, Size = bytes.Length };
        }).ToImmutableArray();
        idea = idea with { Files = attached };

        var session = new IdeaSession(idea,
            read.ToImmutableDictionary(f => f.Key, f => ImmutableArray.Create(f.Value), StringComparer.Ordinal), path, kind)
        {
            stored = fingerprint, Warnings = warnings,
        };
        if (warnings.Count == 0) session.saved = idea;
        return session;
    }

    /// <summary>Identifies what is stored: the archive, or the structure and the conversations of a folder.</summary>
    private static string? Fingerprint(string path, PackageKind kind)
    {
        if (kind == PackageKind.Zip) return PackageFiles.Fingerprint(path, kind, IdeaFormat.FileName);
        if (PackageFiles.Fingerprint(path, kind, IdeaFormat.FileName) is not { } main) return null;
        var all = new StringBuilder(main);
        var themes = Path.Combine(path, "themes");
        if (Directory.Exists(themes))
            foreach (var file in Directory.EnumerateFiles(themes, "*.md").Order(StringComparer.OrdinalIgnoreCase))
                all.Append('\n').Append(Path.GetFileName(file)).Append(' ').Append(PackageFiles.Hash(File.ReadAllBytes(file)));
        return PackageFiles.Hash(Encoding.UTF8.GetBytes(all.ToString()));
    }

    /// <returns>Why the change was refused; null when it was made.</returns>
    public string? Execute(string label, params IEnumerable<ICommand> commands)
    {
        var next = Idea;
        try
        {
            foreach (var command in commands) next = command.Apply(next);
        }
        catch (CommandException e) { return e.Message; }
        if (ReferenceEquals(next, Idea)) return null;
        var problems = IdeaValidator.Validate(next);
        if (problems.Count > 0) return problems[0];
        undo.AddLast((Idea, label));
        if (undo.Count > HistoryLimit) undo.RemoveFirst();
        redo.Clear();
        Idea = next;
        return null;
    }

    public bool Undo()
    {
        if (undo.Last is not { } last) return false;
        undo.RemoveLast();
        redo.Push((Idea, last.Value.Label));
        Idea = last.Value.Idea;
        return true;
    }

    public bool Redo()
    {
        if (!redo.TryPop(out var next)) return false;
        undo.AddLast((Idea, next.Label));
        Idea = next.Idea;
        return true;
    }

    /// <summary>
    /// Makes the bytes of a file available to the document and describes it. It still has to be added with
    /// <see cref="AddFile"/>. The same content is kept once.
    /// </summary>
    public AttachedFile Import(ReadOnlySpan<byte> bytes, string name)
    {
        var hash = PackageFiles.Hash(bytes);
        name = Texts.Line(Path.GetFileName(name));
        if (name.Length == 0) name = "file";
        if (Idea.Files.FirstOrDefault(f => f.Sha256 == hash && f.Name == name) is { } existing) return existing;
        var extension = new string([.. Path.GetExtension(name).ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '.')]);
        var stem = new string([.. Path.GetFileNameWithoutExtension(name).Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40)]);
        var path = $"attachments/{hash[..12]}{(stem.Length > 0 ? "-" + stem : "")}{extension}";
        files = files.SetItem(path, [.. bytes]);
        return new AttachedFile(Ids.New("f"), name, path, hash, bytes.Length);
    }

    public ImmutableArray<byte>? Content(string fileId) =>
        Idea.Files.FirstOrDefault(f => f.Id == fileId) is { } file && files.TryGetValue(file.Path, out var bytes) ? bytes : null;

    /// <param name="overwrite">Write even if the stored document was changed by someone else.</param>
    /// <exception cref="DocumentChangedException">It was, and <paramref name="overwrite"/> is false.</exception>
    public void Save(bool overwrite = false)
    {
        if (!overwrite && Fingerprint(Location, Kind) is { } current && current != stored) throw new DocumentChangedException(Location);
        // Files that nothing refers to any more stay in a folder: a conversation that was deleted can still be found there.
        var write = files.ToDictionary(f => f.Key, f => (ReadOnlyMemory<byte>)f.Value.AsMemory(), StringComparer.Ordinal);
        foreach (var theme in Idea.Themes)
            if (IdeaFormat.WriteTheme(theme) is { } text) write[IdeaFormat.ThemeFile(theme.Id)] = PackageFiles.Bytes(text);
            else if (write.ContainsKey(IdeaFormat.ThemeFile(theme.Id)))
                // The theme lost its conversation (undo): the file must not bring it back when read.
                write[IdeaFormat.ThemeFile(theme.Id)] = Array.Empty<byte>();
        PackageFiles.Save(Location, Kind, IdeaFormat.FileName, PackageFiles.Bytes(IdeaFormat.WriteStructure(Idea)), write, "StoryWords");
        files = write.ToImmutableDictionary(f => f.Key, f => ImmutableArray.Create(f.Value.ToArray()), StringComparer.Ordinal);
        stored = Fingerprint(Location, Kind);
        saved = Idea;
    }
}
