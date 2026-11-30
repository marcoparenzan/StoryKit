using System.Text.RegularExpressions;

namespace StoryImages;

/// <summary>A character found in a folder of pictures.</summary>
/// <param name="Pictures">Full paths of its pictures, the suggested reference first.</param>
/// <param name="Poses">The poses listed in its checklist, or those named by its pictures.</param>
public sealed record FoundCharacter(string Name, IReadOnlyList<string> Pictures, IReadOnlyList<string> Poses);

public sealed record FoundSource(string Folder, IReadOnlyList<FoundCharacter> Characters, string Rules);

/// <summary>
/// Reads a folder of pictures made earlier, without writing anything there. Each subfolder with pictures is a
/// character (<c>marco/v5/marco-saluta.png</c>); a folder that holds pictures itself is one character.
/// </summary>
public static partial class SourceFolder
{
    private const int MaxPictures = 2000;
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".webp"];

    public static FoundSource Read(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"'{folder}' is not a folder.");
        // A folder such as the "poses" inside a larger one is also looked for.
        var poses = Path.Combine(folder, "poses");
        var root = Directory.Exists(poses) ? poses : folder;

        var characters = new List<FoundCharacter>();
        foreach (var sub in Directory.EnumerateDirectories(root).Where(Visible).Order(StringComparer.OrdinalIgnoreCase))
            if (Character(sub) is { } found) characters.Add(found);
        if (characters.Count == 0 && Character(root) is { } alone) characters.Add(alone);
        return new FoundSource(folder, characters, Rules(root) is { Length: > 0 } rules ? rules : Rules(folder));
    }

    private static bool Visible(string path) => !Path.GetFileName(path).StartsWith('.');

    private static FoundCharacter? Character(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        var pictures = Directory.EnumerateFiles(folder, "*", options)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith('.')))
            .Take(MaxPictures).ToList();
        if (pictures.Count == 0) return null;
        var name = Path.GetFileName(folder);
        var slug = Names.Slug(name);

        // A neutral pose shows best who it is; sheets of many drawings come last.
        int Order(string path) => Path.GetFileNameWithoutExtension(path).ToLowerInvariant() switch
        {
            var f when f.Contains("sheet") => 3,
            var f when f.Contains("neutr") => 0,
            var f when f.StartsWith(slug + "-", StringComparison.Ordinal) => 1,
            _ => 2,
        };
        pictures = [.. pictures.OrderBy(Order).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)];

        var listed = new List<string>();
        var checklist = Path.Combine(folder, "POSES.md");
        if (File.Exists(checklist) && new FileInfo(checklist).Length < 1_000_000)
            foreach (var line in File.ReadLines(checklist))
                if (Checked().Match(line) is { Success: true } match && Names.Slug(match.Groups[1].Value) is { Length: > 0 } pose)
                    listed.Add(pose);
        if (listed.Count == 0)
            listed = [.. pictures.Select(p => Names.Slug(Path.GetFileNameWithoutExtension(p))).Where(f => !f.Contains("sheet"))
                .Select(f => f.StartsWith(slug + "-", StringComparison.Ordinal) ? f[(slug.Length + 1)..] : f).Where(f => f.Length > 0)];
        return new FoundCharacter(name, pictures, [.. listed.Distinct()]);
    }

    /// <summary>The section about rules or style of a Markdown file of the folder.</summary>
    private static string Rules(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.md").Order(StringComparer.OrdinalIgnoreCase))
        {
            if (new FileInfo(file).Length > 1_000_000) continue;
            var lines = File.ReadAllLines(file);
            var start = Array.FindIndex(lines, l => RulesHeading().IsMatch(l));
            if (start < 0) continue;
            var text = string.Join('\n', lines.Skip(start + 1).TakeWhile(l => !l.StartsWith('#'))).Trim();
            if (text.Length > 0) return Names.Clean(text.Length > 4000 ? text[..4000] : text);
        }
        return "";
    }

    [GeneratedRegex(@"^\s*[-*]\s*\[[ xX]\]\s*([^\s—–:(*]+)")] private static partial Regex Checked();
    [GeneratedRegex(@"^#+\s.*(regole|rules|stile|style)", RegexOptions.IgnoreCase)] private static partial Regex RulesHeading();
}
