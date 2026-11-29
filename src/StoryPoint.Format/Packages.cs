using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Format;

/// <summary>A document with the bytes of every other file of its package, by relative path.</summary>
public sealed record StoryPackage(Story Story, ImmutableDictionary<string, ImmutableArray<byte>> Files)
{
    public static StoryPackage Of(Story story) => new(story, ImmutableDictionary<string, ImmutableArray<byte>>.Empty);

    public static string Hash(ReadOnlySpan<byte> bytes) => PackageFiles.Hash(bytes);
}

/// <summary><see cref="Warnings"/> lists what was accepted but changed or suspicious; <see cref="Changed"/> means saving would write something different.</summary>
public sealed record LoadedPackage(StoryPackage Package, PackageKind Kind, IReadOnlyList<string> Warnings, bool Changed);

/// <summary>Reads and writes a document as a folder or as a ZIP archive with the same entries.</summary>
public static class PackageStore
{
    public const string ZipExtension = ".storypoint";
    public static PackageKind KindOf(string path) =>
        path.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase) ? PackageKind.Zip : PackageKind.Folder;

    /// <summary>
    /// Identifies the stored version of a document: the content of the archive, or of the main file of a folder.
    /// Null when there is no document at the path.
    /// </summary>
    public static string? Fingerprint(string path, PackageKind kind) => PackageFiles.Fingerprint(path, kind, StoryYaml.FileName);

    public static LoadedPackage Load(string path, IEnumerable<IStoryMigration>? migrations = null, PackageLimits? limits = null)
    {
        var (kind, files) = PackageFiles.Read(path, limits);
        if (!files.Remove(StoryYaml.FileName, out var yaml)) throw new DocumentFormatException($"The package has no {StoryYaml.FileName}.");
        var text = PackageFiles.Text(yaml, StoryYaml.FileName);

        var read = StoryYaml.Read(text, migrations);
        var warnings = new List<string>();
        var changed = read.Migrated;
        if (read.Migrated) warnings.Add($"Converted from format version {read.OriginalVersion}.");

        var resources = read.Story.Resources.Select(resource =>
        {
            if (!files.TryGetValue(resource.Path, out var bytes))
                throw new DocumentFormatException($"{resource.Id}: the file '{resource.Path}' is missing from the package.");
            var hash = StoryPackage.Hash(bytes);
            if (hash == resource.Sha256) return resource;
            warnings.Add($"'{resource.Path}' was changed outside StoryPoint.");
            changed = true;
            return resource with { Sha256 = hash };
        }).ToImmutableArray();

        var package = new StoryPackage(
            read.Story with { Resources = resources },
            files.ToImmutableDictionary(f => f.Key, f => ImmutableArray.Create(f.Value), StringComparer.Ordinal));
        return new LoadedPackage(package, kind, warnings, changed);
    }

    /// <summary>Writes the package. A failed save keeps the previous version of the document.</summary>
    public static void Save(StoryPackage package, string path, PackageKind kind)
    {
        var problems = StoryValidator.Validate(package.Story);
        if (problems.Count > 0) throw new DocumentFormatException("The document is not valid: " + problems[0]);
        foreach (var resource in package.Story.Resources)
            if (!package.Files.TryGetValue(resource.Path, out var bytes) || StoryPackage.Hash(bytes.AsSpan()) != resource.Sha256)
                throw new DocumentFormatException($"{resource.Id}: the content of '{resource.Path}' is not available.");
        PackageFiles.Save(path, kind, StoryYaml.FileName, PackageFiles.Bytes(StoryYaml.Write(package.Story)),
            package.Files.Select(f => KeyValuePair.Create(f.Key, (ReadOnlyMemory<byte>)f.Value.AsMemory())), "StoryPoint");
    }
}
