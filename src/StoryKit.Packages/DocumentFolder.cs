namespace StoryKit.Packages;

public sealed record WorkspaceEntry(string Name, PackageKind Kind, DateTime Modified);

/// <summary>
/// The folder where an application keeps its documents. Names are single path segments, so nothing outside the folder
/// can be reached.
/// </summary>
/// <param name="mainFile">The file that makes a folder a document.</param>
/// <param name="zipExtension">The extension of a document kept as one file.</param>
public class DocumentFolder(string root, string mainFile, string zipExtension)
{
    public string Root { get; } = Path.GetFullPath(root);

    public IReadOnlyList<WorkspaceEntry> List()
    {
        if (!Directory.Exists(Root)) return [];
        var folders = new DirectoryInfo(Root).EnumerateDirectories()
            .Where(d => File.Exists(Path.Combine(d.FullName, mainFile)))
            .Select(d => new WorkspaceEntry(d.Name, PackageKind.Folder, File.GetLastWriteTime(Path.Combine(d.FullName, mainFile))));
        var archives = new DirectoryInfo(Root).EnumerateFiles("*" + zipExtension)
            .Select(f => new WorkspaceEntry(f.Name, PackageKind.Zip, f.LastWriteTime));
        return [.. folders.Concat(archives).OrderByDescending(e => e.Modified)];
    }

    /// <summary>The full path of a document called <paramref name="name"/>, adding the ZIP extension when needed.</summary>
    public string PathOf(string name, PackageKind kind)
    {
        name = name.Trim();
        if (kind == PackageKind.Zip && !name.EndsWith(zipExtension, StringComparison.OrdinalIgnoreCase)) name += zipExtension;
        if (name.Contains('/') || !PackagePath.IsSafe(name) || name.StartsWith('.')) throw new ArgumentException($"'{name}' is not a valid document name.");
        return Path.Combine(Root, name);
    }

    public bool Exists(string name, PackageKind kind) => Path.Exists(PathOf(name, kind));
}
