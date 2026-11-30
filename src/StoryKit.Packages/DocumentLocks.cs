namespace StoryKit.Packages;

/// <summary>An owner of a document that wants to know when another one takes it over.</summary>
public interface IDocumentOwner
{
    /// <summary>Called from the thread of the one who takes the document.</summary>
    void DocumentTaken(string path);
}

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

    /// <summary>Makes <paramref name="owner"/> the writer even if another owner holds the document, and tells that one.</summary>
    public void Take(object owner, string path)
    {
        var key = Key(path);
        object? other;
        lock (gate)
        {
            other = owners.GetValueOrDefault(key);
            Remove(owner);
            owners[key] = owner;
        }
        if (other is IDocumentOwner losing && !ReferenceEquals(other, owner)) losing.DocumentTaken(key);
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
