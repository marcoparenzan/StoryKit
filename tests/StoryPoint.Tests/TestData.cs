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

    /// <summary>Opens a copy of the sample document, so that tests never touch the one in the repository.</summary>
    public static void OpenSample(StoryPoint.UI.EditorController editor)
    {
        var target = Path.Combine(editor.Workspace.Root, "sample");
        foreach (var file in Directory.EnumerateFiles(SampleFolder, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(SampleFolder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        if (!editor.Open("sample", StoryPoint.Format.PackageKind.Folder)) throw new InvalidOperationException(editor.Message);
    }

    // Build output is outside the repository, so the root is found from the source path of this file.
    private static string FindRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
