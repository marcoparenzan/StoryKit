namespace StoryPoint.Application;

/// <summary>
/// Which open editor may write each document of this process, so that two windows cannot overwrite each other.
/// An owner holds at most one document. Changes made by other processes are detected at save time instead.
/// </summary>
public sealed class DocumentLocks
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, object> owners = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Makes <paramref name="owner"/> the writer of the document, releasing whatever it held before.</summary>
    /// <returns>False, changing nothing, when another owner holds it.</returns>
    public bool TryHold(object owner, string path)
    {
        var key = Key(path);
        lock (gate)
        {
            if (owners.TryGetValue(key, out var other) && !ReferenceEquals(other, owner)) return false;
            Remove(owner);
            owners[key] = owner;
            return true;
        }
    }

    public bool IsHeldByOther(object owner, string path)
    {
        lock (gate) return owners.TryGetValue(Key(path), out var other) && !ReferenceEquals(other, owner);
    }

    public void Release(object owner)
    {
        lock (gate) Remove(owner);
    }

    private void Remove(object owner)
    {
        foreach (var key in owners.Where(o => ReferenceEquals(o.Value, owner)).Select(o => o.Key).ToArray()) owners.Remove(key);
    }
}
