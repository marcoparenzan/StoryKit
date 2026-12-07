using StoryImages;

namespace StoryWords.UI;

/// <summary>Telling the scenes and drawing them. The pictures are kept in a project of StoryImages.</summary>
public sealed partial class WordsController
{
    private CancellationTokenSource? drawing;
    private (string Path, DateTime Written, string Url) shown;

    /// <summary>The folder that holds the projects of StoryImages.</summary>
    public string? PicturesHome { get; init; }
    public IImageMaker? Painter { get; init; }

    public string? PainterUnavailable => Painter is null ? "No image model is set up." : Painter.Unavailable;
    public string PainterName => Painter?.Name ?? "";

    public bool Drawing => drawing is not null;
    /// <summary>The scene being told or drawn, and how far the series is.</summary>
    public (int Current, int Total, string Title) Work { get; private set; }
    public bool Telling { get; private set; }

    public IReadOnlyList<string> PictureProjects() => PicturesHome is null || !Directory.Exists(PicturesHome) ? [] :
    [
        .. Directory.EnumerateDirectories(PicturesHome).Where(StoryImages.StoryProject.Exists).Select(d => Path.GetFileName(d)!)
            .Order(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>The project of pictures of this story: the one chosen, or the only one there is.</summary>
    public string PictureProject
    {
        get
        {
            var all = PictureProjects();
            return Project is { PictureProject: { Length: > 0 } chosen } && all.Contains(chosen) ? chosen : all is [var only] ? only : "";
        }
    }

    public bool SetPictureProject(string name) => Edit(p => p with { PictureProject = name });

    /// <summary>The scenes at an object: itself when it is one, else those it holds.</summary>
    public IReadOnlyList<Node> ScenesAt(string id) =>
        Project is { } project ? [.. SceneText.ScenesOf(project).Where(s => project.Within(s.Id, id))] : [];

    private string? PicturesFolder => PictureProject is { Length: > 0 } name ? Path.Combine(PicturesHome!, name) : null;

    /// <summary>The file of the picture of a scene; null when it is not drawn.</summary>
    public string? PictureFile(string scene)
    {
        try
        {
            if (PicturesFolder is not { } folder) return null;
            var item = StoryScenes.ItemOf(scene);
            var set = StoryImages.StoryProject.Open(folder).Items.FirstOrDefault(i => i.Id == item)?.Set;
            if (set is null || StoryScenes.Picture(set) is not { } picture) return null;
            var path = Path.Combine(folder, StoryImages.StoryProject.Resources, item, picture.File);
            return File.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException)
        {
            (Message, MessageIsError) = (e.Message, true);
            return null;
        }
    }

    /// <summary>The picture of a scene, small enough to be shown in the page.</summary>
    public string? PictureUrl(string scene)
    {
        if (PictureFile(scene) is not { } path) return null;
        var written = File.GetLastWriteTimeUtc(path);
        if (shown.Path == path && shown.Written == written) return shown.Url;
        if (Pixels.Preview(File.ReadAllBytes(path), 900) is not { } small) return null;
        shown = (path, written, "data:image/jpeg;base64," + Convert.ToBase64String(small));
        return shown.Url;
    }

    /// <summary>Writes how each scene is told, with its characters, in the text of the scene.</summary>
    public async Task TellAsync(IReadOnlyList<Node> scenes)
    {
        if (Session is not { } session || Asking || scenes.Count == 0) return;
        if (assistant.Unavailable is { } reason)
        {
            Report(reason, error: true);
            return;
        }
        var cancellation = new CancellationTokenSource();
        (asking, Telling, Streamed) = (cancellation, true, "");
        var told = 0;
        try
        {
            session.Remember(time.GetUtcNow());
            foreach (var scene in scenes)
            {
                Work = (told + 1, scenes.Count, scene.Title);
                Notify();
                var text = await assistant.TellAsync(session.Project, scene.Id, session.Chat(scene.Id), cancellation.Token);
                if (!ReferenceEquals(session, Session)) return;
                if (text.Length == 0) throw new IOException("The assistant gave an empty answer.");
                if (!SetText(scene.Id, SceneText.WithTold(session.Project.Find(scene.Id)!.Text, text))) break;
                session.Add(scene.Id, new Message(WordsProject.NewId(), true, time.GetUtcNow(), "Tell the scene."));
                session.Add(scene.Id, new Message(WordsProject.NewId(), false, time.GetUtcNow(), text) { Changes = [$"told “{scene.Title}”"] });
                if (Current == scene.Id) Chat = session.Chat(scene.Id);
                told++;
            }
            Report($"{told} scene(s) told.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Report($"Stopped: {told} scene(s) told.");
        }
        // A provider can fail in many ways; none of them may end the window.
        catch (Exception e)
        {
            Report($"{told} scene(s) told. {Short(e)}", error: true);
        }
        finally
        {
            if (ReferenceEquals(asking, cancellation)) asking = null;
            Telling = false;
            Notify();
        }
    }

    /// <summary>
    /// Draws scenes, one request each. Their words and the pictures of who is in them are put in the project of
    /// pictures first.
    /// </summary>
    public async Task DrawAsync(IReadOnlyList<Node> scenes, string wanted = "")
    {
        if (Session is not { } session || Drawing || scenes.Count == 0) return;
        if (PainterUnavailable is { } reason)
        {
            Report(reason, error: true);
            return;
        }
        if (PicturesFolder is not { } folder)
        {
            Report("Choose the project of pictures first.", error: true);
            return;
        }
        // Written in the story, so that whoever reads it finds its pictures.
        SetPictureProject(Path.GetFileName(folder));
        var cancellation = new CancellationTokenSource();
        drawing = cancellation;
        var made = 0;
        var without = "";
        try
        {
            Work = (1, scenes.Count, scenes[0].Title);
            Notify();
            var brought = StoryScenes.Bring(folder, session.Project);
            if (!brought.Without.IsEmpty) without = $" No picture yet to show: {string.Join(", ", brought.Without)}.";
            foreach (var scene in scenes)
            {
                Work = (made + 1, scenes.Count, scene.Title);
                Notify();
                await ScenePainter.DrawAsync(folder, StoryScenes.ItemOf(scene.Id), wanted, Painter!, time, cancellation.Token);
                made++;
            }
            Report($"{made} scene(s) drawn.{without}");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Report($"Stopped: {made} scene(s) drawn.");
        }
        catch (Exception e)
        {
            Report($"{made} of {scenes.Count} scene(s) drawn. {Short(e)}", error: true);
        }
        finally
        {
            if (ReferenceEquals(drawing, cancellation)) drawing = null;
            Notify();
        }
    }

    public void StopDrawing() => drawing?.Cancel();

    private static string Short(Exception e)
    {
        var text = e.Message.ReplaceLineEndings(" ");
        return text.Length > 300 ? text[..300] + "…" : text;
    }
}
