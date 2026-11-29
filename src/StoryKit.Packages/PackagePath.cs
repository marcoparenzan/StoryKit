namespace StoryKit.Packages;

/// <summary>Rules for paths inside a document package.</summary>
public static class PackagePath
{
    private static readonly string[] Reserved =
        ["con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
         "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    /// <summary>Relative, '/' separated, with no '.' or '..' segments and nothing a file system would reinterpret.</summary>
    public static bool IsSafe(string path) =>
        path.Length is > 0 and <= 240 && path.Split('/').All(segment =>
            segment.Length > 0 && segment is not "." and not ".." && !segment.EndsWith('.') && !segment.EndsWith(' ')
            && segment.All(c => !char.IsControl(c) && c is not ('\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
            && !Reserved.Contains(segment.Split('.')[0].ToLowerInvariant()));
}
