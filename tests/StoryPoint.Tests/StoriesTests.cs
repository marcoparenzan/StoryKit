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

    // A drawing on a light background, as the pictures of figures are.
    private static byte[] Drawn()
    {
        using var bitmap = new SkiaSharp.SKBitmap(40, 40);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            canvas.Clear(new SkiaSharp.SKColor(247, 247, 247));
            using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.DarkRed, IsAntialias = false };
            canvas.DrawRect(10, 5, 10, 30, paint);
        }
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private string Pictures()
    {
        var project = Path.Combine(folder, "pictures");
        StoryImages.StoryProject.Open(project);
        void Item(string id, string name, string kind, string parent, string description, bool drawn)
        {
            var session = SetSession.Create(Path.Combine(project, StoryImages.StoryProject.Resources, id),
                new ImageSet { Name = name, Tags = [kind], Parent = parent, Description = description });
            if (drawn) session.AddCandidate("base", Drawn(), 64, 64, "", null, DateTimeOffset.UnixEpoch);
        }
        Item("friends", "Friends", "personaggio", "", "", false);
        Item("ann", "Ann", "personaggio", "friends", "", true);
        Item("bob", "Bob", "personaggio", "friends", "", false);
        Item("lamp", "Lamp", "oggetto", "", "", true);
        Item("square", "Square", "sfondo", "", "Uso: scene 01–02.", true);
        Item("shop", "Shop", "sfondo", "", "Backdrop for scena 02.", true);
        return project;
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
    public void Pictures_are_matched_with_the_scenes_placed_and_replaced_where_they_are()
    {
        var session = DocumentSession.New();
        Assert.True(session.Execute(new("From StoryWords", [FromWords.Bring(session.Story, Words()).Command])).Success);
        var all = FromImages.Read(Pictures());

        var proposed = FromImages.Propose(session.Story, all);

        Assert.Equal(["square", "shop"], proposed.Select(p => p.Background));
        Assert.Equal(["ann", "bob"], proposed[0].Figures);
        Assert.Equal(["ann", "bob", "lamp"], proposed[1].Figures);

        var (batch, filled) = FromImages.Fill(session, all, proposed);
        Assert.True(session.Execute(batch).Success);

        Assert.Equal(5, filled.Placed);
        Assert.Equal(["Bob"], filled.Missing);
        var objects = session.Story.FindSlide("words-n-two")!.Objects;
        Assert.Equal(["Shop", "Ann", "Lamp", "Line for the audience"], objects.Select(o => o.Name));
        Assert.Equal(new Rect(0, 0, 960, 540), objects[0].Frame);
        // The light background is gone and the figure is as narrow as what is drawn.
        Assert.Equal(3, Math.Round(objects[1].Frame.Height / objects[1].Frame.Width));

        var moved = objects[1] with { Frame = new Rect(5, 6, 30, 90) };
        Assert.True(session.Execute(new("Move", [new Rewrite(s => s.ReplaceSlide("words-n-two", x => x with { Objects = x.Objects.SetItem(1, moved) }))])).Success);
        var (again, _) = FromImages.Fill(session, all, proposed);
        Assert.True(session.Execute(again).Success);

        var after = session.Story.FindSlide("words-n-two")!.Objects;
        Assert.Equal(4, after.Length);
        Assert.Equal((moved.Id, new Rect(5, 6, 30, 90)), (after[1].Id, after[1].Frame));
    }
}
