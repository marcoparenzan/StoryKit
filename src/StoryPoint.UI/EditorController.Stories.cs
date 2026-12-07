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
        var drawn = "";
        // The story says where its pictures are, or there is only one place: they come with it.
        var projects = PictureProjects();
        if ((projects.FirstOrDefault(p => Path.GetFileName(p) == words.PictureProject) ?? (projects is [var only] ? only : null)) is { } pictures)
        {
            var (batch, filled) = FromImages.Fill(Session, FromImages.Match(Session.Story, FromImages.Read(pictures)));
            if (filled.Placed > 0 && Execute(batch)) drawn = $" {filled.Placed} picture(s) placed.";
        }
        Report($"{result.Added} slide(s) added, {result.Updated} brought up to date.{drawn}"
            + (result.Gone > 0 ? $" {result.Gone} slide(s) have no scene any more and were left." : "") + " Save it to keep it.");
        return true;
    });

    /// <summary>The illustration a project has for each slide of a scene, to be looked at before placing.</summary>
    public IReadOnlyList<SlidePicture> ScenePictures(string folder)
    {
        IReadOnlyList<SlidePicture> slides = [];
        Reading(() =>
        {
            slides = FromImages.Match(Session.Story, FromImages.Read(folder));
            return true;
        });
        return slides;
    }

    public bool FillPictures(IReadOnlyList<SlidePicture> chosen) => Reading(() =>
    {
        var (batch, result) = FromImages.Fill(Session, chosen);
        if (!Execute(batch)) return false;
        Report($"{result.Placed} picture(s) placed."
            + (result.Missing.IsEmpty ? "" : $" Not drawn yet: {string.Join(", ", result.Missing)}."));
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
