using System.Runtime.CompilerServices;

namespace StoryPoint.Tests;

/// <summary>Locations used by the tests. Temporary files go to the shared build artifacts folder.</summary>
internal static class TestData
{
    public static string RepositoryRoot { get; } = FindRoot();
    public static string SampleFolder => Path.Combine(RepositoryRoot, "docs", "format", "sample");
    public static string FontFolder => Path.Combine(RepositoryRoot, "assets", "fonts");

    public static string NewTemporaryFolder()
    {
        var path = Path.Combine(@"D:\Dev\BuildArtifacts\tmp\storypoint-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    // Build output is outside the repository, so the root is found from the source path of this file.
    private static string FindRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
