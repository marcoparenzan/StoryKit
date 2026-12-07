using StoryImages;
using StoryPoint.Application;
using StoryPoint.Model;
using StoryPoint.Stories;
using StoryPoint.UI;
using StoryWords;
using Xunit;

namespace StoryPoint.Tests;

public sealed class StoriesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("stories-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static WordsProject Words(string line = "«Ci vediamo.»") => new()
    {
        Name = "Tale",
        Nodes =
        [
            new Node("story", null, NodeKind.Story, "Story", "Titolo di lavoro: The tale"),
            new Node("scenes", null, NodeKind.Scene, "Scenes"),
            new Node("n-one", "scenes", NodeKind.Scene, "01 · Start", $"Ambientazione: Old town, today.\nPresenti: Friends; people.\nOggetti: nessuno indispensabile; the lamp nello sfondo.\nAzione: They meet.\nFrase per il pubblico: {line}"),
            new Node("n-two", "scenes", NodeKind.Scene, "02 · Gift", "Ambientazione: New town.\nPresenti: Friends.\nOggetti: Lamp.\nAzione: A gift.\nFrase per il pubblico: «Thanks.»\nRacconto: Ann gives the lamp."),
            new Node("settings", null, NodeKind.Setting, "Settings"),
            new Node("n-old", "settings", NodeKind.Setting, "Old town"),
            new Node("n-new", "settings", NodeKind.Setting, "New town"),
        ],
    };

    private static byte[] Drawn(SkiaSharp.SKColor color)
    {
        using var bitmap = new SkiaSharp.SKBitmap(96, 64);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap)) canvas.Clear(color);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // Two friends, one of whom has no picture yet, and a lamp; the rules for cut-out subjects are not for scenes.
    private string Assets()
    {
        var project = Path.Combine(folder, "assets", "Drawings");
        StoryImages.StoryProject.Open(project);
        StoryImages.StoryProject.Change(project, p => p with { Style = "Pixel art.", Rules = "Personaggi: on a white background.\nAlways cheerful." });
        void Item(string id, string name, string kind, string parent, bool drawn)
        {
            var session = SetSession.Create(Path.Combine(project, StoryImages.StoryProject.Resources, id),
                new ImageSet { Name = name, Tags = [kind], Parent = parent });
            if (drawn) session.AddCandidate("base", Drawn(SkiaSharp.SKColors.DarkRed), 96, 64, "", null, DateTimeOffset.UnixEpoch);
        }
        Item("friends", "Friends", "personaggio", "", false);
        Item("ann", "Ann", "personaggio", "friends", true);
        Item("bob", "Bob", "personaggio", "friends", false);
        Item("lamp", "Lamp", "oggetto", "", true);
        return project;
    }

    private sealed class Painter : IImageMaker
    {
        public List<(string Prompt, IReadOnlyList<ReferenceImage> References)> Requests { get; } = [];
        public string? Unavailable => null;
        public string Name => "fake painter";

        public Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken)
        {
            Requests.Add((prompt, references));
            return Task.FromResult(Drawn(Requests.Count == 1 ? SkiaSharp.SKColors.Navy : SkiaSharp.SKColors.Green));
        }
    }

    [Fact]
    public void A_story_becomes_slides_and_bringing_it_again_changes_only_its_words()
    {
        var session = DocumentSession.New();
        var (command, first) = FromWords.Bring(session.Story, Words());
        Assert.True(session.Execute(new("From StoryWords", [command])).Success);

        Assert.Equal(new Brought(2, 0, 0), first);
        Assert.Equal(["Old town", "New town"], session.Story.Sections.Select(s => s.Name));
        Assert.Equal(["words-title", "words-n-one", "words-n-two", "words-end"], session.Story.Slides.Select(s => s.Id));
        Assert.Equal("The tale", session.Story.Metadata.Title);
        var slide = session.Story.FindSlide("words-n-one")!;
        Assert.Equal("They meet.", slide.Notes!.PlainText);
        var line = (TextObject)slide.Objects.Single();
        Assert.Equal("«Ci vediamo.»", line.Body.PlainText);

        var moved = line with { Frame = new Rect(1, 2, 300, 50) };
        Assert.True(session.Execute(new("Move", [new Rewrite(s => s.ReplaceSlide("words-n-one", x => x with { Objects = [moved] }))])).Success);
        var (again, second) = FromWords.Bring(session.Story, Words("«A new line.»"));
        Assert.True(session.Execute(new("From StoryWords", [again])).Success);

        Assert.Equal(new Brought(0, 2, 0), second);
        Assert.Equal(4, session.Story.Slides.Count());
        line = (TextObject)session.Story.FindSlide("words-n-one")!.Objects.Single();
        Assert.Equal(("«A new line.»", new Rect(1, 2, 300, 50)), (line.Body.PlainText, line.Frame));
    }

    [Fact]
    public async Task A_scene_is_drawn_from_its_slide_with_the_pictures_of_who_is_in_it_and_the_assets_are_not_changed()
    {
        var assets = Assets();
        var words = Path.Combine(folder, "words", "Tale");
        Directory.CreateDirectory(words);
        File.WriteAllText(Path.Combine(words, WordsProject.FileName), WordsProject.Write(Words()));
        var before = File.ReadAllText(Path.Combine(assets, StoryImages.StoryProject.FileName));
        var painter = new Painter();
        var editor = new EditorController(new Workspace(Path.Combine(folder, "documents")), pictures: painter,
            stories: new StoryFolders(Path.Combine(folder, "words"), Path.Combine(folder, "assets")));
        Assert.True(editor.BringStory(words));
        Assert.Equal(assets, editor.AssetsOfDocument());

        await editor.DrawScenes(assets, ["words-n-two"], "at night");

        var (prompt, references) = painter.Requests.Single();
        Assert.Contains("Ann gives the lamp.", prompt);
        Assert.Contains("What happens: A gift.", prompt);
        Assert.Contains("at night", prompt);
        Assert.Contains("Reference picture 2: Lamp.", prompt);
        Assert.Contains("Always cheerful.", prompt);
        Assert.DoesNotContain("white background", prompt);
        Assert.Equal(2, references.Count);
        Assert.Equal(["Bob"], editor.PlanScenes(assets, ["words-n-two"]).Single().Without);
        var slide = editor.Session.Story.FindSlide("words-n-two")!;
        Assert.Equal(["Picture of the scene", "Words of the scene"], slide.Objects.Select(o => o.Name));
        Assert.Equal(new Rect(0, 0, 960, 540), slide.Objects[0].Frame);
        var first = (ImageObject)slide.Objects[0];

        await editor.DrawScenes(assets, ["words-n-two"]);

        var again = (ImageObject)editor.Session.Story.FindSlide("words-n-two")!.Objects[0];
        Assert.Equal(first.Id, again.Id);
        Assert.NotEqual(first.Resource, again.Resource);
        Assert.Equal(before, File.ReadAllText(Path.Combine(assets, StoryImages.StoryProject.FileName)));
    }
}
