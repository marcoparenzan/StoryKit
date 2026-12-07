namespace StoryWords.Tests;

public sealed class SceneTests
{
    [Fact]
    public async Task A_scene_is_told_at_the_end_of_its_text()
    {
        var (words, assistant) = Support.Window();
        assistant.Answer = (_, _) => Task.FromResult("Ann opens the door and smiles.");
        Assert.True(words.NewProject("Tale"));
        words.AddNode("scenes", NodeKind.Scene, "01 · Door");
        var scene = words.Current!;
        words.SetText(scene, "Ambientazione: a house.\nAzione: Ann arrives.\nFrase per il pubblico: «Home.»");

        await words.TellAsync(words.ScenesAt("scenes"));

        var read = SceneText.Read(words.Project!.Find(scene)!.Text);
        Assert.Equal(("Ann arrives.", "Ann opens the door and smiles."), (read.Action, read.Told));
        var asked = assistant.Requests.Single().Conversation.Single().Text;
        Assert.Contains("Ann arrives.", asked);
        Assert.DoesNotContain("Racconto", asked);
        Assert.False(words.Telling);
    }
}
