using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace StoryKit.Packages;

public enum PackageKind { Folder, Zip }

public sealed record PackageLimits(long MaxTotalBytes = 512L * 1024 * 1024, int MaxFiles = 5000);

/// <summary>
/// The files of a document, kept in a folder or as the entries of a ZIP archive. One of them, the main file, describes
/// the others. Names are relative paths with '/' that cannot leave the document; links are not followed.
/// </summary>
public static class PackageFiles
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The text of a UTF-8 file, with or without a byte order mark.</summary>
    public static string Text(byte[] bytes, string file)
    {
        try { return Utf8.GetString(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes); }
        catch (DecoderFallbackException) { throw new DocumentFormatException($"{file} is not valid UTF-8."); }
    }

    public static byte[] Bytes(string text) => Utf8.GetBytes(text);

    /// <exception cref="DocumentFormatException">A name is not acceptable or the package is too large.</exception>
    public static (PackageKind Kind, Dictionary<string, byte[]> Files) Read(string path, PackageLimits? limits = null)
    {
        limits ??= new();
        if (Directory.Exists(path)) return (PackageKind.Folder, ReadFolder(path, limits));
        if (File.Exists(path)) return (PackageKind.Zip, ReadZip(path, limits));
        throw new FileNotFoundException($"'{path}' does not exist.", path);
    }

    /// <summary>
    /// Identifies the stored version of a document: the content of the archive, or of the main file of a folder.
    /// Null when there is no document at the path.
    /// </summary>
    public static string? Fingerprint(string path, PackageKind kind, string mainFile)
    {
        var file = kind == PackageKind.Zip ? path : Path.Combine(path, mainFile);
        if (!File.Exists(file)) return null;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Writes the files. A failed save keeps the previous version of the document.</summary>
    /// <param name="files">All the files other than the main one.</param>
    /// <param name="application">Named when a folder that is not a document would be written into.</param>
    public static void Save(string path, PackageKind kind, string mainFile, byte[] main,
        IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>> files, string application)
    {
        var others = files.ToList();
        foreach (var (name, _) in others)
            if (!PackagePath.IsSafe(name) || string.Equals(name, mainFile, StringComparison.OrdinalIgnoreCase))
                throw new DocumentFormatException($"'{name}' is not a valid file name in a package.");
        path = Path.GetFullPath(path);
        if (kind == PackageKind.Zip) SaveZip(path, mainFile, main, others);
        else SaveFolder(path, mainFile, main, others, application);
    }

    private static void SaveZip(string path, string mainFile, byte[] main, List<KeyValuePair<string, ReadOnlyMemory<byte>>> files)
    {
        if (Directory.Exists(path)) throw new IOException($"'{path}' is a folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Path.GetRandomFileName() + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Write(zip, mainFile, main);
                foreach (var (name, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal)) Write(zip, name, bytes.Span);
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

    private static void SaveFolder(string path, string mainFile, byte[] mainBytes, List<KeyValuePair<string, ReadOnlyMemory<byte>>> files, string application)
    {
        if (File.Exists(path)) throw new IOException($"'{path}' is a file.");
        var main = Path.Combine(path, mainFile);
        if (Directory.Exists(path) && !File.Exists(main) && Directory.EnumerateFileSystemEntries(path).Any())
            throw new IOException($"'{path}' is not empty and is not a {application} document.");
        Directory.CreateDirectory(path);

        // Other files first, the main one last: until it is replaced the folder still describes the previous version.
        // Files that are no longer listed are left in place.
        foreach (var (name, bytes) in files)
        {
            var target = Path.Combine(path, name.Replace('/', Path.DirectorySeparatorChar));
            RejectLinks(path, target);
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes.Span)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Replace(target, bytes.Span);
        }
        Replace(main, mainBytes);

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
            if (!PackagePath.IsSafe(name)) throw new DocumentFormatException($"'{name}' is not a valid file name in a package.");
            total += file.Length;
            if (total > limits.MaxTotalBytes || files.Count >= limits.MaxFiles) throw new DocumentFormatException("The package is too large.");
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
                if (!PackagePath.IsSafe(entry.FullName)) throw new DocumentFormatException($"'{entry.FullName}' is not a valid file name in a package.");
                if (!names.Add(entry.FullName)) throw new DocumentFormatException($"'{entry.FullName}' appears twice in the archive.");
                if (files.Count >= limits.MaxFiles) throw new DocumentFormatException("The package has too many files.");
                using var source = entry.Open();
                using var copy = new MemoryStream();
                // The declared length is not trusted: the limit applies to what actually comes out.
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    total += read;
                    if (total > limits.MaxTotalBytes) throw new DocumentFormatException("The package is too large.");
                    copy.Write(buffer, 0, read);
                }
                files.Add(entry.FullName, copy.ToArray());
            }
        }
        catch (InvalidDataException e)
        {
            throw new DocumentFormatException("The file is not a readable ZIP archive: " + e.Message);
        }
        return files;
    }
}
