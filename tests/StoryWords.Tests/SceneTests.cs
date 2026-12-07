namespace StoryWords.Tests;

public sealed class SceneTests
{
    private sealed class Painter : IImageMaker
    {
        public List<(string Prompt, IReadOnlyList<ReferenceImage> References)> Requests { get; } = [];
        public string? Unavailable => null;
        public string Name => "fake painter";

        public Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken)
        {
            Requests.Add((prompt, references));
            using var bitmap = new SkiaSharp.SKBitmap(96, 64);
            using (var canvas = new SkiaSharp.SKCanvas(bitmap)) canvas.Clear(SkiaSharp.SKColors.Navy);
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return Task.FromResult(data.ToArray());
        }
    }

    [Fact]
    public async Task A_scene_is_told_in_its_text_and_drawn_from_it_into_the_project_of_pictures()
    {
        var home = Support.NewFolder();
        var pictures = Support.NewFolder();
        StoryImages.StoryProject.Open(Path.Combine(pictures, "Drawings"));
        var assistant = new FakeAssistant { Answer = (_, _) => Task.FromResult("Ann opens the door and smiles.") };
        var painter = new Painter();
        var words = new WordsController(home, new WordsAssistant(assistant), new DocumentLocks())
        {
            PicturesHome = pictures, Painter = painter,
        };
        Assert.True(words.NewProject("Tale"));
        words.AddNode("scenes", NodeKind.Scene, "01 · Door");
        var scene = words.Current!;
        words.SetText(scene, "Ambientazione: a house.\nAzione: Ann arrives.\nFrase per il pubblico: «Home.»");

        await words.TellAsync(words.ScenesAt("scenes"));

        var read = SceneText.Read(words.Project!.Find(scene)!.Text);
        Assert.Equal(("Ann arrives.", "Ann opens the door and smiles."), (read.Action, read.Told));
        Assert.Contains("Ann arrives.", assistant.Requests.Single().Conversation.Single().Text);
        Assert.DoesNotContain("Racconto", assistant.Requests.Single().Conversation.Single().Text);

        // The only project of pictures is used without being chosen.
        Assert.Equal("Drawings", words.PictureProject);
        await words.DrawAsync(words.ScenesAt(scene), "at night");

        var (prompt, _) = painter.Requests.Single();
        Assert.Contains("Ann opens the door and smiles.", prompt);
        Assert.Contains("at night", prompt);
        Assert.Equal("Drawings", words.Project!.PictureProject);
        Assert.NotNull(words.PictureFile(scene));
        Assert.StartsWith("data:image/jpeg;base64,", words.PictureUrl(scene));
        Assert.False(words.Drawing);
    }

    [Fact]
    public void A_story_remembers_its_project_of_pictures()
    {
        var project = WordsProject.Start("Tale") with { PictureProject = "Drawings" };

        Assert.Equal("Drawings", WordsProject.Read(WordsProject.Write(project)).PictureProject);
        Assert.Equal("", WordsProject.Read(WordsProject.Write(WordsProject.Start("Tale"))).PictureProject);
    }
}
