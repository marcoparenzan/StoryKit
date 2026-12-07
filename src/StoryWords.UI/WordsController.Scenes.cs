namespace StoryWords.UI;

/// <summary>Telling the scenes: the words the audience reads, written with the characters.</summary>
public sealed partial class WordsController
{
    /// <summary>The scene being told, and how far the series is.</summary>
    public (int Current, int Total, string Title) Work { get; private set; }
    public bool Telling { get; private set; }

    /// <summary>The scenes at an object: itself when it is one, else those it holds.</summary>
    public IReadOnlyList<Node> ScenesAt(string id) =>
        Project is { } project ? [.. SceneText.ScenesOf(project).Where(s => project.Within(s.Id, id))] : [];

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
                if (Current == scene.Id) ObjectTalk.Chat = session.Chat(scene.Id);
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

    private static string Short(Exception e)
    {
        var text = e.Message.ReplaceLineEndings(" ");
        return text.Length > 300 ? text[..300] + "…" : text;
    }
}
