using StoryImages;
using StoryPoint.Application;
using StoryPoint.Model;
using StoryPoint.Stories;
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
            new Node("n-two", "scenes", NodeKind.Scene, "02 · Gift", "Ambientazione: New town.\nPresenti: Friends.\nOggetti: Lamp.\nAzione: A gift.\nFrase per il pubblico: «Thanks.»"),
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

    // Two friends, one of whom has no picture yet, and a lamp.
    private string Pictures()
    {
        var project = Path.Combine(folder, "pictures");
        StoryImages.StoryProject.Open(project);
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

    private static SetSession Open(string project, string id) => SetSession.Open(Path.Combine(project, StoryImages.StoryProject.Resources, id));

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
    public void Scenes_are_made_things_to_draw_with_the_pictures_of_who_is_in_them()
    {
        var project = Pictures();

        var first = StoryScenes.Bring(project, Words());

        Assert.Equal((2, 0), (first.Added, first.Updated));
        Assert.Equal(["Bob"], first.Without);
        var two = Open(project, "scene-n-two").Set;
        Assert.Equal(("02 · Gift", first.Group, 1536, 1024), (two.Name, two.Parent, two.Width, two.Height));
        Assert.Contains("Azione: A gift.", two.Description);
        Assert.Equal(["ann.png", "lamp.png"], two.References.Select(r => Path.GetFileName(r.File)));
        // The lamp of the first scene is only part of its background.
        Assert.Equal(["ann.png"], Open(project, "scene-n-one").Set.References.Select(r => Path.GetFileName(r.File)));

        var prompt = SetAssistant.Prompt(two, new PictureRequest("q", "base", "", 1536, 1024), [.. two.References.Select(r => (r.File, (ReferenceRole?)r.Role))]);
        Assert.Contains("Reference picture 2: Lamp.", prompt);
        Assert.Contains("Azione: A gift.", prompt);

        var again = StoryScenes.Bring(project, Words("«A new line.»"));

        Assert.Equal((0, 1), (again.Added, again.Updated));
        Assert.Contains("«A new line.»", Open(project, "scene-n-one").Set.Description);
    }

    [Fact]
    public void The_picture_of_a_scene_goes_behind_the_words_of_its_slide_and_is_replaced_where_it_is()
    {
        var session = DocumentSession.New();
        Assert.True(session.Execute(new("From StoryWords", [FromWords.Bring(session.Story, Words()).Command])).Success);
        var project = Pictures();
        StoryScenes.Bring(project, Words());
        Open(project, "scene-n-two").AddCandidate("base", Drawn(SkiaSharp.SKColors.Navy), 96, 64, "", null, DateTimeOffset.UnixEpoch);

        var matched = FromImages.Match(session.Story, FromImages.Read(project));
        var (batch, filled) = FromImages.Fill(session, matched);
        Assert.True(session.Execute(batch).Success);

        Assert.Equal(1, filled.Placed);
        Assert.Equal(["01 · Start"], filled.Missing);
        var objects = session.Story.FindSlide("words-n-two")!.Objects;
        Assert.Equal(["02 · Gift", "Words of the scene"], objects.Select(o => o.Name));
        Assert.Equal(new Rect(0, 0, 960, 540), objects[0].Frame);

        var moved = objects[0] with { Frame = new Rect(5, 6, 300, 200) };
        Assert.True(session.Execute(new("Move", [new Rewrite(s => s.ReplaceSlide("words-n-two", x => x with { Objects = x.Objects.SetItem(0, moved) }))])).Success);
        Open(project, "scene-n-two").AddCandidate("base", Drawn(SkiaSharp.SKColors.Green), 96, 64, "", null, DateTimeOffset.UnixEpoch.AddDays(1));
        var (again, _) = FromImages.Fill(session, FromImages.Match(session.Story, FromImages.Read(project)));
        Assert.True(session.Execute(again).Success);

        var after = session.Story.FindSlide("words-n-two")!.Objects;
        Assert.Equal(2, after.Length);
        Assert.Equal((moved.Id, new Rect(5, 6, 300, 200)), (after[0].Id, after[0].Frame));
        Assert.NotEqual(((ImageObject)moved).Resource, ((ImageObject)after[0]).Resource);
    }
}
