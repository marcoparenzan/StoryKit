namespace StoryPoint.Application;

/// <summary>
/// The documents used lately, newest first, shared by all the editors of a process. Kept as one path per line in a
/// local file, so that they are offered again the next time.
/// </summary>
/// <param name="file">Where the list is kept; without it the list lasts as long as the process.</param>
public sealed class RecentDocuments(string? file = null)
{
    private const int Limit = 20;
    private readonly Lock gate = new();
    private List<string>? paths;

    public IReadOnlyList<string> List()
    {
        lock (gate) return [.. Load()];
    }

    public void Add(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        lock (gate)
        {
            var list = Load();
            if (list.Count > 0 && string.Equals(list[0], path, StringComparison.OrdinalIgnoreCase)) return;
            list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, path);
            if (list.Count > Limit) list.RemoveRange(Limit, list.Count - Limit);
            if (file is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
                File.WriteAllLines(file, list);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Only a convenience: it is still known until the program ends.
            }
        }
    }

    private List<string> Load()
    {
        if (paths is not null) return paths;
        try
        {
            paths = file is not null && File.Exists(file)
                ? [.. File.ReadLines(file).Where(Path.IsPathFullyQualified).Take(Limit)]
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            paths = [];
        }
        return paths;
    }
}
