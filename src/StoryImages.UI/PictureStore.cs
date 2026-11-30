using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace StoryImages.UI;

/// <summary>
/// The pictures shown by the windows, addressed by the hash of their content and served by the host. Only what a window
/// asked to show can be fetched.
/// </summary>
public sealed class PictureStore
{
    public const string Route = "_pictures";
    private const long Limit = 400L * 1024 * 1024;

    private readonly ConcurrentDictionary<string, byte[]> served = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Path, bool Small), (DateTime Written, long Length, string Hash)> known = new();
    private long held;

    /// <summary>The address of a picture file, or of its small copy; null when it cannot be shown.</summary>
    public string? Url(string path, bool small)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > SetSession.MaxFileBytes) return null;
        if (known.TryGetValue((path, small), out var entry) && entry.Written == info.LastWriteTimeUtc && entry.Length == info.Length
            && served.ContainsKey(entry.Hash)) return $"{Route}/{entry.Hash}";
        byte[]? bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        // Everything is served as PNG made here, so that nothing else in a file reaches the browser.
        var png = small ? Pixels.Thumbnail(bytes) : Pixels.Size(bytes) is var (w, h) ? Pixels.Fit(bytes, w, h) : null;
        if (png is null) return null;
        var hash = Convert.ToHexStringLower(SHA256.HashData(png));
        if (Interlocked.Add(ref held, served.TryAdd(hash, png) ? png.Length : 0) > Limit)
        {
            served.Clear();
            Interlocked.Exchange(ref held, png.Length);
            served[hash] = png;
        }
        known[(path, small)] = (info.LastWriteTimeUtc, info.Length, hash);
        return $"{Route}/{hash}";
    }

    public byte[]? Find(string hash) => served.GetValueOrDefault(hash);
}
