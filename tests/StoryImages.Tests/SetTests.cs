using SkiaSharp;

namespace StoryImages.Tests;

public class SetTests
{
    private static ImageSet Full() => new()
    {
        Name = "Marco", Description = "Glasses,\nturtleneck.", Style = "Ink: black and white", Rules = "- discreet moustache", Width = 512, Height = 768,
        Poses = ["saluta", "al-computer"],
        References = [new Reference("r-1", "references/marco.png", ReferenceRole.Identity), new Reference("r-2", "references/body.png", ReferenceRole.Body, false)],
        Pictures =
        [
            new Picture
            {
                Id = "p-1", Pose = "saluta", File = "poses/marco-saluta.png", State = PictureState.Approved, Width = 512, Height = 768,
                Prompt = "Draw: #1\n  indented", Model = "a model", Created = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
            },
        ],
        Chat =
        [
            new ChatMessage
            {
                Id = "m-1", FromUser = true, Text = "yes: \"no\"", At = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)),
                Files = ["attachments/x.png"],
                Requests = [new PictureRequest("q-1", "saluta", "waving", 512, 768, true)],
                Similar = [new SimilarSet("Anna", "a colleague")],
            },
        ],
    };

    [Fact]
    public void A_set_is_read_back_as_it_was_written()
    {
        var text = SetFormat.Write(Full());

        Assert.Equal(text, SetFormat.Write(SetFormat.Read(text)));
        var back = SetFormat.Read(text);
        Assert.Equal("Draw: #1\n  indented", back.Pictures[0].Prompt);
        Assert.False(back.References[1].Used);
        Assert.True(back.Chat[0].Requests[0].Done);
    }

    [Theory]
    [InlineData("file: references/marco.png", "file: ../outside.png", "not a path inside the set")]
    [InlineData("file: poses/marco-saluta.png", "file: \"C:/windows/x.png\"", "not a path inside the set")]
    [InlineData("pose: saluta", "pose: \"Saluta Tutti\"", "not a pose name")]
    [InlineData("formatVersion: 1", "formatVersion: 3", "reads version 1")]
    [InlineData("size: [512, 768]", "size: [1, 768]", "between")]
    public void A_wrong_set_is_refused(string from, string to, string message)
    {
        var text = SetFormat.Write(Full());
        Assert.Contains(from, text);

        var problem = Assert.Throws<DocumentFormatException>(() => SetFormat.Read(text.Replace(from, to)));

        Assert.Contains(message, problem.Message);
    }

    [Fact]
    public void Names_of_poses_and_sets_become_file_names()
    {
        Assert.Equal("signor-rossi", Names.Slug("Signor Rossi"));
        Assert.Equal("e-citta-2", Names.Slug("  È Città! 2 "));
        Assert.Equal("con-x", Names.Slug("../con/x"));
        Assert.Equal("con-x", Names.Slug("con"));
        Assert.Equal("", Names.Slug("…"));
    }

    private static string Item(string id = "marco") => Path.Combine(Support.NewFolder(), "resources", id);

    [Fact]
    public void A_pose_keeps_several_approved_pictures_and_rejected_ones_are_not_lost()
    {
        var folder = Item();
        var session = SetSession.Create(folder, new ImageSet { Name = "Marco" });
        var first = session.AddCandidate("saluta", Support.Picture(), 64, 64, "one", "m", DateTimeOffset.UnixEpoch);
        var second = session.AddCandidate("saluta", Support.Picture(80, 80), 80, 80, "two", "m", DateTimeOffset.UnixEpoch);
        int Files() => Directory.EnumerateFiles(folder, "*.png", SearchOption.AllDirectories).Count();

        session.Approve(first.Id);
        session.Approve(second.Id);

        var approved = Path.Combine(folder, "poses", "marco-saluta.png");
        Assert.Equal((64, 64), Pixels.Size(File.ReadAllBytes(approved)));
        Assert.Equal((80, 80), Pixels.Size(File.ReadAllBytes(Path.Combine(folder, "poses", "marco-saluta-2.png"))));
        session.Reject(first.Id);
        Assert.False(File.Exists(approved));
        session.Restore(first.Id);
        session.Approve(first.Id);
        Assert.Equal(2, Files());
        var back = SetSession.Open(folder);
        Assert.Equal(["saluta"], back.Set.Poses);
        Assert.All(back.Set.Pictures, p => Assert.NotNull(back.Content(p.File)));
    }

    [Fact]
    public void An_item_changed_outside_is_not_written_over_but_other_items_can_change()
    {
        var folder = Item("x");
        var session = SetSession.Create(folder, new ImageSet { Name = "X" });
        var other = SetSession.Create(Path.Combine(session.Project, "resources", "other"), new ImageSet { Name = "Other" });
        other.Save(other.Set with { Description = "changed" });
        session.Save(session.Set with { Description = "first" });
        var file = Path.Combine(session.Project, StoryProject.FileName);
        File.WriteAllText(file, File.ReadAllText(file).Replace("name: X", "name: Y"));

        Assert.Throws<SetChangedException>(() => session.Save(session.Set with { Description = "mine" }));

        Assert.Contains("name: Y", File.ReadAllText(file));
        Assert.Equal("changed", SetSession.Open(other.Folder).Set.Description);
        Assert.Throws<IOException>(() => SetSession.Create(folder, new ImageSet { Name = "Z" }));
    }

    [Fact]
    public void Sprite_sheets_place_the_approved_pictures_in_cells()
    {
        var session = SetSession.Create(Item(), new ImageSet { Name = "Marco" });
        foreach (var pose in new[] { "a", "b", "c", "d", "e" })
            session.Approve(session.AddCandidate(pose, Support.Picture(64, 64, 0, 0, 1, 1), 64, 64, "", null, DateTimeOffset.UnixEpoch).Id);
        var project = StoryProject.Open(session.Project) with { SheetWidth = 64, SheetHeight = 64, CellWidth = 32, CellHeight = 32 };

        var first = session.WriteSpriteSheets(project);
        var again = session.WriteSpriteSheets(project);

        Assert.Equal(["sheets/marco-01.png", "sheets/marco-02.png"], first);
        Assert.Equal(first, again);
        using var second = SKBitmap.Decode(session.Content(again[1]));
        Assert.Equal((64, 64), (second.Width, second.Height));
        Assert.Equal(SKColors.Black, second.GetPixel(16, 16));
        Assert.Equal(0, second.GetPixel(48, 48).Alpha);
        Assert.Contains("pose: e", File.ReadAllText(session.PathOf("sheets/marco.yaml")));
    }

    [Fact]
    public void A_picture_is_fitted_to_the_wanted_size_without_cutting_it()
    {
        var fitted = Pixels.Fit(Support.Picture(100, 100, 0, 0, 1, 1, SKColors.White), 200, 100)!;

        Assert.Equal((200, 100), Pixels.Size(fitted));
        using var bitmap = SKBitmap.Decode(fitted);
        Assert.Equal(SKColors.Black, bitmap.GetPixel(100, 50));
        // The corner colour fills what the picture does not cover.
        using var white = SKBitmap.Decode(Pixels.Fit(Support.Picture(100, 100), 200, 100)!);
        Assert.Equal(SKColors.White, white.GetPixel(5, 50));
        Assert.Null(Pixels.Fit("not a picture"u8, 10, 10));
        Assert.Equal((ImageShape.Landscape, ImageShape.Portrait, ImageShape.Square),
            (Pixels.ShapeFor(1536, 1024), Pixels.ShapeFor(600, 900), Pixels.ShapeFor(512, 500)));
        var small = Pixels.Thumbnail(Support.Picture(800, 400))!;
        Assert.Equal((220, 110), Pixels.Size(small));
    }

    [Fact]
    public void A_drawing_that_reaches_an_edge_and_a_coloured_background_are_noticed()
    {
        Assert.Empty(Pixels.Look(Support.Picture(200, 200))!.TouchesEdges);
        var cut = Pixels.Look(Support.Picture(200, 200, 0.3f, 0.3f, 1f, 1f))!;
        Assert.Equal(["right", "bottom"], cut.TouchesEdges);
        Assert.True(cut.White);
        var edge = Pixels.Look(Support.Picture(200, 200, 0.3f, 0.3f, 1f, 0.7f))!;
        Assert.True(edge.White);
        Assert.Equal(["right"], edge.TouchesEdges);
        Assert.False(Pixels.Look(Support.Picture(paper: SKColors.Beige, left: 0.4f, right: 0.5f))!.White);
    }

    [Fact]
    public void A_folder_made_earlier_is_read_and_not_touched()
    {
        var source = Support.Source();
        var before = Support.Snapshot(source);

        var found = SourceFolder.Read(source);

        Assert.Equal(["marco", "piero-angela"], found.Characters.Select(c => c.Name));
        var marco = found.Characters[0];
        Assert.Equal("marco-in-piedi-neutro.png", Path.GetFileName(marco.Pictures[0]));
        Assert.Equal("marco-spritesheet-01.png", Path.GetFileName(marco.Pictures[^1]));
        Assert.Equal(["in-piedi-neutro", "saluta", "pensa", "al-computer"], marco.Poses);
        Assert.Equal(["in-piedi-neutro"], found.Characters[1].Poses);
        Assert.Equal("Inchiostro in bianco e nero, retini.", found.Rules);
        Assert.Equal(before, Support.Snapshot(source));
        // The folder of one character is a source too.
        Assert.Equal(2, SourceFolder.Read(Path.Combine(source, "poses", "marco", "v5")).Characters.Single().Pictures.Count);
    }

    [Fact]
    public void An_index_sheet_is_made_from_the_files()
    {
        var sheet = Pixels.IndexSheet("Marco", [("saluta", Support.Picture()), ("pensa", Support.Picture())], null);

        var (width, height) = Pixels.Size(sheet)!.Value;
        Assert.True(width > 600 && height > 300);
    }
}
