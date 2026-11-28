using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using StoryPoint.Model;

namespace StoryPoint.Format;

public enum PackageKind { Folder, Zip }

/// <summary>A document with the bytes of every other file of its package, by relative path.</summary>
public sealed record StoryPackage(Story Story, ImmutableDictionary<string, ImmutableArray<byte>> Files)
{
    public static StoryPackage Of(Story story) => new(story, ImmutableDictionary<string, ImmutableArray<byte>>.Empty);

    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

/// <summary><see cref="Warnings"/> lists what was accepted but changed or suspicious; <see cref="Changed"/> means saving would write something different.</summary>
public sealed record LoadedPackage(StoryPackage Package, PackageKind Kind, IReadOnlyList<string> Warnings, bool Changed);

public sealed record PackageLimits(long MaxTotalBytes = 512L * 1024 * 1024, int MaxFiles = 5000);

/// <summary>Reads and writes a document as a folder or as a ZIP archive with the same entries.</summary>
public static class PackageStore
{
    public const string ZipExtension = ".storypoint";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static PackageKind KindOf(string path) =>
        path.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase) ? PackageKind.Zip : PackageKind.Folder;

    /// <summary>
    /// Identifies the stored version of a document: the content of the archive, or of the main file of a folder.
    /// Null when there is no document at the path.
    /// </summary>
    public static string? Fingerprint(string path, PackageKind kind)
    {
        var file = kind == PackageKind.Zip ? path : Path.Combine(path, StoryYaml.FileName);
        if (!File.Exists(file)) return null;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static LoadedPackage Load(string path, IEnumerable<IStoryMigration>? migrations = null, PackageLimits? limits = null)
    {
        limits ??= new();
        PackageKind kind;
        Dictionary<string, byte[]> files;
        if (Directory.Exists(path)) { kind = PackageKind.Folder; files = ReadFolder(path, limits); }
        else if (File.Exists(path)) { kind = PackageKind.Zip; files = ReadZip(path, limits); }
        else throw new FileNotFoundException($"'{path}' does not exist.", path);

        if (!files.Remove(StoryYaml.FileName, out var yaml)) throw new StoryFormatException($"The package has no {StoryYaml.FileName}.");
        string text;
        try { text = Utf8.GetString(yaml.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? yaml.AsSpan(3) : yaml); }
        catch (DecoderFallbackException) { throw new StoryFormatException($"{StoryYaml.FileName} is not valid UTF-8."); }

        var read = StoryYaml.Read(text, migrations);
        var warnings = new List<string>();
        var changed = read.Migrated;
        if (read.Migrated) warnings.Add($"Converted from format version {read.OriginalVersion}.");

        var resources = read.Story.Resources.Select(resource =>
        {
            if (!files.TryGetValue(resource.Path, out var bytes))
                throw new StoryFormatException($"{resource.Id}: the file '{resource.Path}' is missing from the package.");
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
        if (problems.Count > 0) throw new StoryFormatException("The document is not valid: " + problems[0]);
        foreach (var resource in package.Story.Resources)
            if (!package.Files.TryGetValue(resource.Path, out var bytes) || StoryPackage.Hash(bytes.AsSpan()) != resource.Sha256)
                throw new StoryFormatException($"{resource.Id}: the content of '{resource.Path}' is not available.");
        foreach (var name in package.Files.Keys)
            if (!PackagePath.IsSafe(name) || string.Equals(name, StoryYaml.FileName, StringComparison.OrdinalIgnoreCase))
                throw new StoryFormatException($"'{name}' is not a valid file name in a package.");

        var yaml = Utf8.GetBytes(StoryYaml.Write(package.Story));
        path = Path.GetFullPath(path);
        if (kind == PackageKind.Zip) SaveZip(package, yaml, path);
        else SaveFolder(package, yaml, path);
    }

    private static void SaveZip(StoryPackage package, byte[] yaml, string path)
    {
        if (Directory.Exists(path)) throw new IOException($"'{path}' is a folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Path.GetRandomFileName() + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Write(zip, StoryYaml.FileName, yaml);
                foreach (var (name, bytes) in package.Files.OrderBy(f => f.Key, StringComparer.Ordinal)) Write(zip, name, bytes.AsSpan());
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        static void Write(ZipArchive zip, string name, ReadOnlySpan<byte> bytes)
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            entry.Write(bytes);
        }
    }

    private static void SaveFolder(StoryPackage package, byte[] yaml, string path)
    {
        if (File.Exists(path)) throw new IOException($"'{path}' is a file.");
        var main = Path.Combine(path, StoryYaml.FileName);
        if (Directory.Exists(path) && !File.Exists(main) && Directory.EnumerateFileSystemEntries(path).Any())
            throw new IOException($"'{path}' is not empty and is not a StoryPoint document.");
        Directory.CreateDirectory(path);

        // Other files first, story.yaml last: until it is replaced the folder still describes the previous version.
        // Files that are no longer listed are left in place.
        foreach (var (name, bytes) in package.Files)
        {
            var target = Path.Combine(path, name.Replace('/', Path.DirectorySeparatorChar));
            RejectLinks(path, target);
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes.AsSpan())) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Replace(target, bytes.AsSpan());
        }
        Replace(main, yaml);

        static void Replace(string target, ReadOnlySpan<byte> bytes)
        {
            var temporary = target + "." + Path.GetRandomFileName() + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew)) stream.Write(bytes);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>A link inside the document folder could make a save write somewhere else.</summary>
    private static void RejectLinks(string root, string target)
    {
        for (var current = target; current is not null && current.Length > root.Length; current = Path.GetDirectoryName(current))
            if (Path.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"'{current}' is a link; links are not followed.");
    }

    private static Dictionary<string, byte[]> ReadFolder(string root, PackageLimits limits)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options))
        {
            var name = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            // Version control data and half-written files are not part of the document.
            if (name.StartsWith(".git/", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
            if (!PackagePath.IsSafe(name)) throw new StoryFormatException($"'{name}' is not a valid file name in a package.");
            total += file.Length;
            if (total > limits.MaxTotalBytes || files.Count >= limits.MaxFiles) throw new StoryFormatException("The package is too large.");
            files.Add(name, File.ReadAllBytes(file.FullName));
        }
        return files;
    }

    private static Dictionary<string, byte[]> ReadZip(string path, PackageLimits limits)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var buffer = new byte[81920];
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue;
                if (!PackagePath.IsSafe(entry.FullName)) throw new StoryFormatException($"'{entry.FullName}' is not a valid file name in a package.");
                if (!names.Add(entry.FullName)) throw new StoryFormatException($"'{entry.FullName}' appears twice in the archive.");
                if (files.Count >= limits.MaxFiles) throw new StoryFormatException("The package has too many files.");
                using var source = entry.Open();
                using var copy = new MemoryStream();
                // The declared length is not trusted: the limit applies to what actually comes out.
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    total += read;
                    if (total > limits.MaxTotalBytes) throw new StoryFormatException("The package is too large.");
                    copy.Write(buffer, 0, read);
                }
                files.Add(entry.FullName, copy.ToArray());
            }
        }
        catch (InvalidDataException e)
        {
            throw new StoryFormatException("The file is not a readable ZIP archive: " + e.Message);
        }
        return files;
    }
}
