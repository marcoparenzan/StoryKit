using StoryPoint.Commands;
using StoryPoint.Stories;
using StoryWords;

namespace StoryPoint.UI;

/// <summary>Where the projects of StoryWords and of StoryImages are.</summary>
public sealed record StoryFolders(string Words, string Images);

/// <summary>Making the presentation from a story and filling it with its pictures.</summary>
public sealed partial class EditorController
{
    private readonly StoryFolders? stories;

    public IReadOnlyList<string> WordsProjects() => Projects(stories?.Words, WordsProject.FileName);
    public IReadOnlyList<string> PictureProjects() => Projects(stories?.Images, StoryImages.StoryProject.FileName);

    private static string[] Projects(string? folder, string file) => folder is null || !Directory.Exists(folder) ? [] :
        [.. Directory.EnumerateDirectories(folder).Where(d => File.Exists(Path.Combine(d, file))).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>One slide for each scene; again, only the texts of the story are brought up to date.</summary>
    public bool BringStory(string folder) => Reading(() =>
    {
        var words = WordsProject.Read(File.ReadAllText(Path.Combine(folder, WordsProject.FileName)));
        var (command, result) = FromWords.Bring(Session.Story, words);
        if (!Execute("From StoryWords", command)) return false;
        Report($"{result.Added} slide(s) added, {result.Updated} brought up to date."
            + (result.Gone > 0 ? $" {result.Gone} slide(s) have no scene any more and were left." : "") + " Save it to keep it.");
        return true;
    });

    /// <summary>What a project has for each slide, to be looked at and corrected before filling.</summary>
    public (IReadOnlyList<Drawing> All, IReadOnlyList<SlidePictures> Slides) ProposePictures(string folder)
    {
        IReadOnlyList<Drawing> all = [];
        IReadOnlyList<SlidePictures> slides = [];
        Reading(() =>
        {
            all = FromImages.Read(folder);
            slides = FromImages.Propose(Session.Story, all);
            return true;
        });
        return (all, slides);
    }

    public bool FillPictures(IReadOnlyList<Drawing> all, IReadOnlyList<SlidePictures> chosen) => Reading(() =>
    {
        var (batch, result) = FromImages.Fill(Session, all, chosen);
        if (!Execute(batch)) return false;
        Report($"{result.Placed} picture(s) on {result.Slides} slide(s)."
            + (result.Missing.IsEmpty ? "" : $" No picture yet for: {string.Join(", ", result.Missing)}."));
        return true;
    });

    private bool Reading(Func<bool> action)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (e is DocumentFormatException or CommandException or IOException or UnauthorizedAccessException)
        {
            Report(e.Message, error: true);
            Notify();
            return false;
        }
    }
}
