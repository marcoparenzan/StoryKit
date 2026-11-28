using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace StoryPoint.UI;

/// <summary>Resource bytes offered to the page by content hash. The host decides how the url is served.</summary>
public sealed class AssetStore
{
    public const string Route = "_res";

    private static readonly HashSet<string> ServedTypes = ["image/png", "image/jpeg", "image/gif", "image/webp", "image/svg+xml"];
    private readonly ConcurrentDictionary<string, (string MediaType, ImmutableArray<byte> Bytes)> assets = new(StringComparer.Ordinal);

    /// <summary>A relative url for the content, or null for types that are not shown in a page.</summary>
    public string? Publish(string sha256, string mediaType, ImmutableArray<byte> bytes)
    {
        if (!ServedTypes.Contains(mediaType)) return null;
        assets.TryAdd(sha256, (mediaType, bytes));
        return $"{Route}/{sha256}";
    }

    public (string MediaType, ImmutableArray<byte> Bytes)? Find(string sha256) => assets.TryGetValue(sha256, out var found) ? found : null;
}
