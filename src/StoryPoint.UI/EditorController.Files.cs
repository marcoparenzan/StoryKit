using StoryPoint.Application;
using StoryPoint.Format;

namespace StoryPoint.UI;

/// <summary>Opening and saving: by name in the workspace, or at any place chosen with the dialogs of the system.</summary>
public sealed partial class EditorController
{
    /// <summary>Opens a document of the workspace.</summary>
    public bool Open(string name, PackageKind kind) => Try(() => Read(Workspace.PathOf(name, kind)));

    /// <summary>Opens a <c>.storypoint</c> file, a document folder or the <c>story.yaml</c> of one.</summary>
    public bool OpenPath(string path) => Try(() => Read(path));

    /// <summary>The document a chosen file stands for.</summary>
    private static string DocumentPath(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) return path;
        // A folder document is chosen by its main file.
        if (string.Equals(Path.GetFileName(path), StoryYaml.FileName, StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(path)!;
        if (Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml")
            throw new DocumentFormatException($"Open a {PackageStore.ZipExtension} file, or the {StoryYaml.FileName} of a folder document.");
        return path;
    }

    private void Read(string path)
    {
        path = DocumentPath(path);
        var session = DocumentSession.Open(path);
        var name = NameOf(path);
        Load(session, name);
        recent.Add(path);
        var note = OpenElsewhere ? " It is open in another window: you can look and try changes, but save under another name." : "";
        Report($"Opened {name}.{note} {string.Join(" ", session.Warnings)}".TrimEnd(), error: OpenElsewhere);
    }

    /// <summary>Saves where the document is, or under a name in the workspace.</summary>
    /// <param name="overwrite">Replace the stored document even if somebody else changed it.</param>
    public bool Save(string? name = null, PackageKind? kind = null, bool overwrite = false)
    {
        var format = kind ?? Session.Kind;
        return Write(() => name is null && format == Session.Kind
            ? Session.Location ?? throw new ArgumentException("The document has no name yet.")
            : Workspace.PathOf(name ?? DocumentName ?? throw new ArgumentException("The document has no name yet."), format),
            format, overwrite);
    }

    /// <summary>Saves at a place chosen by the person.</summary>
    public bool SaveTo(string path, PackageKind kind, bool overwrite = false) =>
        Write(() => Path.GetFullPath(path), kind, overwrite);

    private bool Write(Func<string> target, PackageKind kind, bool overwrite)
    {
        ChangedOnDisk = false;
        return Try(() =>
        {
            var path = target();
            if (locks?.IsHeldByOther(this, path) == true)
                throw new IOException($"'{Path.GetFileName(path)}' is open in another window. Close it there or save under another name.");
            Session.Save(path, kind, overwrite);
            locks?.TryHold(this, path);
            OpenElsewhere = false;
            DocumentName = NameOf(path);
            recent.Add(path);
            Report($"Saved {path}");
        });
    }

    private static string NameOf(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    /// <summary>Whether saving under this name writes where the document already is.</summary>
    /// <exception cref="ArgumentException">The name is not valid.</exception>
    public bool IsWhereItIs(string name, PackageKind kind) =>
        string.Equals(Workspace.PathOf(name, kind), Session.Location, StringComparison.OrdinalIgnoreCase);

    /// <summary>The place a name in the workspace stands for; null while the name is not valid.</summary>
    public string? PlaceOf(string name, PackageKind kind)
    {
        try { return Workspace.PathOf(name, kind); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Whether a folder holds a document other than this one, which saving there would replace.</summary>
    public bool HoldsAnotherDocument(string folder) =>
        File.Exists(Path.Combine(folder, StoryYaml.FileName))
        && !string.Equals(Path.GetFullPath(folder), Session.Location, StringComparison.OrdinalIgnoreCase);

    // ───── the dialogs of the system ─────

    /// <summary>Where the dialogs start: beside the document, or in the workspace.</summary>
    public string StartFolder()
    {
        if (Session.Location is { } at && Path.GetDirectoryName(at) is { } parent && Directory.Exists(parent)) return parent;
        try { return Directory.CreateDirectory(Workspace.Root).FullName; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }

    /// <summary>The name a dialog proposes for the document.</summary>
    public string SuggestedFileName() => DocumentName is null
        ? FileNames.Of(Session.Story.Metadata.Title, FileType.Document)
        : DocumentName.EndsWith(PackageStore.ZipExtension, StringComparison.OrdinalIgnoreCase)
            ? DocumentName : DocumentName + PackageStore.ZipExtension;

    /// <summary>Shows a dialog of the system, reporting when it cannot be shown.</summary>
    /// <returns>The chosen path, or null.</returns>
    public async Task<string?> Choose(Func<Task<string?>> dialog)
    {
        try { return await dialog(); }
        catch (IOException e)
        {
            Report(e.Message, error: true);
            return null;
        }
    }

    /// <summary>Asks where to keep an exported file, and writes it there.</summary>
    public async Task SaveExport(IFileDialogs dialogs, byte[] bytes, FileType type)
    {
        var name = FileNames.Of(Session.Story.Metadata.Title, type);
        if (await Choose(() => dialogs.SaveFile(StartFolder(), name, type)) is not { } path) return;
        Try(() =>
        {
            File.WriteAllBytes(path, bytes);
            Report($"Saved {path}");
        });
    }
}
