using System.Diagnostics;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Stories;
using StoryWords;

namespace StoryPoint.UI;

/// <summary>Where the projects of StoryWords and of StoryImages are.</summary>
public sealed record StoryFolders(string Words, string Images);

/// <summary>
/// Making the presentation from a story and drawing its scenes, with the characters and objects of a StoryImages
/// project. Neither project is changed: the pictures belong to the presentation.
/// </summary>
public sealed partial class EditorController
{
    private readonly StoryFolders? stories;

    public IReadOnlyList<string> WordsProjects() => Projects(stories?.Words, WordsProject.FileName);
    public IReadOnlyList<string> AssetProjects() => Projects(stories?.Images, StoryImages.StoryProject.FileName);

    private static string[] Projects(string? folder, string file) => folder is null || !Directory.Exists(folder) ? [] :
        [.. Directory.EnumerateDirectories(folder).Where(d => File.Exists(Path.Combine(d, file))).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The asset project to propose: the one already used by the document, or the only one.</summary>
    public string AssetsOfDocument()
    {
        var all = AssetProjects();
        var used = SceneDrawing.AssetsUsed(Session.Story);
        return all.FirstOrDefault(p => Path.GetFileName(p) == used) ?? (all is [var only] ? only : "");
    }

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

    /// <summary>What would be sent to draw these slides; nothing is sent.</summary>
    public IReadOnlyList<ScenePlan> PlanScenes(string assets, IReadOnlyList<string> slides, string wanted = "")
    {
        var plans = new List<ScenePlan>();
        if (assets.Length > 0)
            Reading(() =>
            {
                var project = AssetProject.Read(assets);
                plans.AddRange(slides.Select(Session.Story.FindSlide).OfType<Model.Slide>().Select(s => SceneDrawing.Plan(s, project, wanted)));
                return true;
            });
        return plans;
    }

    /// <summary>
    /// Draws the scenes of these slides, one paid request each. Every picture is placed as it arrives, as one step that
    /// can be undone.
    /// </summary>
    public async Task DrawScenes(string assets, IReadOnlyList<string> slides, string wanted = "")
    {
        if (IsDrawing || slides.Count == 0) return;
        if (PicturesUnavailable is { } reason)
        {
            Report(reason, error: true);
            Notify();
            return;
        }
        var session = Session;
        var made = 0;
        var problems = new List<string>();
        using var cancellation = drawing = new CancellationTokenSource();
        DrawingSeries = [.. slides.Select(id => new PictureProgress(id, PictureStatus.Waiting))];
        seriesStartedAt = pictureStartedAt = Stopwatch.GetTimestamp();

        void Mark(int i, PictureStatus status, string? problem = null)
        {
            // The series may have been replaced when another document was opened.
            if (!ReferenceEquals(drawing, cancellation)) return;
            var took = status is PictureStatus.Done or PictureStatus.Failed ? Stopwatch.GetElapsedTime(pictureStartedAt) : (TimeSpan?)null;
            DrawingSeries = DrawingSeries.SetItem(i, DrawingSeries[i] with { Status = status, Problem = problem, Took = took });
            Notify();
        }

        try
        {
            var project = AssetProject.Read(assets);
            for (var i = 0; i < slides.Count; i++)
            {
                DrawingProgress = (i + 1, slides.Count);
                pictureStartedAt = Stopwatch.GetTimestamp();
                Mark(i, PictureStatus.Drawing);
                if (session.Story.FindSlide(slides[i]) is not { } slide) continue;
                var plan = SceneDrawing.Plan(slide, project, wanted);
                try
                {
                    var references = plan.References.Select(f => new ReferenceImage(Path.GetFileName(f),
                        Attachments.MediaType(f), File.ReadAllBytes(f))).ToList();
                    var aspect = slide.Size.Width / slide.Size.Height;
                    var shape = aspect > 1.2 ? ImageShape.Landscape : aspect < 1 / 1.2 ? ImageShape.Portrait : ImageShape.Square;
                    var bytes = await pictures!.MakeAsync(plan.Prompt, shape, references, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(session, Session)) return;
                    if (SceneDrawing.Place(session, plan, bytes, project) is not { } batch || !Execute(batch))
                    {
                        problems.Add($"{plan.Title}: the picture could not be placed.");
                        Mark(i, PictureStatus.Failed, "it could not be placed.");
                        continue;
                    }
                    made++;
                    Mark(i, PictureStatus.Done);
                }
                catch (ImageException e)
                {
                    PictureFailed?.Invoke(e);
                    problems.Add($"{plan.Title}: {e.Message}");
                    Mark(i, PictureStatus.Failed, e.Message);
                    if (e.StopsSeries) break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            problems.Add("Stopped.");
        }
        // The files and the service can fail in ways of their own; none may end the editor.
        catch (Exception e)
        {
            PictureFailed?.Invoke(e);
            problems.Add(e.Message.ReplaceLineEndings(" "));
        }
        finally
        {
            if (ReferenceEquals(drawing, cancellation)) (drawing, DrawingSeries) = (null, []);
            if (ReferenceEquals(session, Session))
                Report($"{made} of {slides.Count} scene(s) drawn. {string.Join(" ", problems.Take(3))}".TrimEnd(), problems.Count > 0);
            Notify();
        }
    }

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
