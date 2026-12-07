using Microsoft.Extensions.AI;

namespace StoryImages.Tests;

public class ControllerTests
{
    private static ImagesController WithReference(out FakeAssistant assistant, out FakeMaker maker)
    {
        (var images, assistant, maker) = Support.Window();
        Assert.True(images.NewSet("Marco"), images.Message);
        Assert.True(images.AddReference("face.png", Support.Picture(), ReferenceRole.Identity), images.Message);
        images.SetProperties("Marco", "Glasses and a turtleneck.", "Black and white ink.", "A discreet moustache.", 128, 96);
        return images;
    }

    [Fact]
    public void Items_are_made_from_a_list_of_StoryWords_and_existing_ones_are_brought_up_to_date()
    {
        var images = WithReference(out _, out _);
        images.Close();
        var list = SpriteList.Write(
        [
            new Sprite("Dev Boys", "personaggio", "Six of them."),
            new Sprite("Marco P.", "personaggio", "Tells the story.\nWears glasses.", "Dev Boys"),
            new Sprite("Basement", "sfondo"),
        ]);

        var sprites = images.ReadSprites("```yaml\n" + list + "```\n")!;
        var made = images.ImportSprites([(sprites[0], null), (sprites[1], images.ItemNamed("Marco")), (sprites[2], null)]);

        Assert.Equal(3, made);
        Assert.Equal([("dev-boys", 0), ("marco", 1), ("basement", 0)], images.Library.Tree().Select(e => (e.Entry.Id, e.Depth)));
        Assert.True(images.Open(images.Library.FolderOf("marco")), images.Message);
        Assert.Equal("Tells the story.\nWears glasses.", images.Set!.Description);
        Assert.Equal("dev-boys", images.Set.Parent);
        Assert.Single(images.Set.References);
        // Nothing can be put inside what it holds.
        Assert.True(images.Open(images.Library.FolderOf("dev-boys")), images.Message);
        Assert.False(images.SetParent("marco"));
        Assert.Null(images.ReadSprites("not a list"));
    }

    [Fact]
    public void The_folder_of_the_projects_is_never_that_of_a_project()
    {
        var (images, _, _) = Support.Window();
        var home = images.Home;

        Assert.False(images.OpenProject(Path.Combine(home, "Gone")));
        Assert.Equal(home, images.Home);
        Assert.Null(images.Project);
        Assert.True(images.NewProject("Xmas"), images.Message);
        Assert.Equal(("Xmas", home), (images.Project!.Name, images.Home));
        Assert.Equal([Path.Combine(home, "Xmas")], images.Projects());

        images.LeaveProject();

        Assert.Equal((home, home), (images.Home, images.Library.Root));
    }

    [Fact]
    public async Task The_chat_takes_off_poses_and_references_when_asked_and_keeps_the_files()
    {
        var images = WithReference(out var assistant, out _);
        Assert.True(images.AddPose("waves"), images.Message);
        Assert.True(images.AddPose("sits"), images.Message);
        var candidate = images.Session!.AddCandidate("waves", Support.Picture(), 128, 96, "", null, DateTimeOffset.UnixEpoch);
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "remove_poses", new() { ["names"] = Array.Empty<string>(), ["all"] = true }, token);
            await FakeAssistant.Call(request, "remove_references", new() { ["files"] = new[] { "face.png" } }, token);
            return "";
        };
        images.Draft = "elimina tutte le pose e la foto";

        await images.SendAsync();

        Assert.Empty(images.Set!.Poses);
        Assert.Empty(images.Set.Pictures);
        Assert.Empty(images.Set.References);
        Assert.Contains("[Poses removed: 2]", images.Set.Chat[^1].Text);
        Assert.False(File.Exists(images.Session.PathOf(candidate.File)));
        Assert.True(File.Exists(images.Session.PathOf(".storyimages/removed/waves.png")));
        Assert.True(File.Exists(images.Session.PathOf("references/face.png")));
    }

    [Fact]
    public async Task The_assistant_is_not_reminded_of_the_pictures_of_removed_poses()
    {
        var images = WithReference(out var assistant, out _);
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = "juggles", ["description"] = "Juggling." }, token);
            return "Ready.";
        };
        images.Draft = "make one";
        await images.SendAsync();
        Assert.Equal(1, images.RemovePoses(["juggles"]));
        assistant.Answer = (_, _) => Task.FromResult("Which ones?");
        images.Draft = "make the poses";

        await images.SendAsync();

        var asked = assistant.Requests[^1];
        Assert.Contains("Poses: none yet.", asked.Instructions);
        Assert.DoesNotContain(asked.Conversation, turn => turn.Text.Contains("juggles"));
    }

    [Fact]
    public void Poses_are_copied_from_another_set_and_asked_for_in_the_chat()
    {
        var images = WithReference(out _, out var maker);
        Assert.True(images.AddPose("waves"), images.Message);
        Assert.True(images.AddPose("sits"), images.Message);
        var source = images.Session!.Folder;
        var before = SetFormat.Write(SetSession.Open(source).Set);
        Assert.True(images.NewSet("Piero"), images.Message);
        Assert.True(images.AddPose("sits"), images.Message);

        Assert.Equal(["waves", "sits"], images.PosesOf(source));
        Assert.True(images.CopyPoses(source, ["waves", "sits"]), images.Message);

        Assert.Equal(["sits", "waves"], images.Set!.Poses);
        Assert.Equal(["waves", "sits"], images.Set.Chat.Single().Requests.Select(r => r.Pose));
        Assert.Equal(before, SetFormat.Write(SetSession.Open(source).Set));
        Assert.Empty(maker.Requests);
    }

    [Fact]
    public void Tags_are_stored_with_the_set_and_listed_in_the_library()
    {
        var images = WithReference(out _, out _);

        Assert.True(images.SetTags(" Character, speaker,character, "), images.Message);

        Assert.Equal(["character", "speaker"], images.Library.List().Single().Tags);
    }

    [Fact]
    public void A_picture_of_the_project_is_taken_as_a_reference_once()
    {
        var images = WithReference(out _, out _);
        var made = images.Session!.AddCandidate("waves", Support.Picture(96, 96), 96, 96, "", null, DateTimeOffset.UnixEpoch);
        Assert.Equal(["waves"], images.ProjectPictures().Select(p => p.Label));
        Assert.True(images.NewSet("Other", "personaggio"), images.Message);

        var found = images.ProjectPictures();
        images.AddReferencesFrom([.. found.Select(p => p.Path)]);
        images.AddReferencesFrom([.. found.Select(p => p.Path)]);

        Assert.Equal(["waves", "face"], found.Select(p => p.Label));
        Assert.Equal(2, images.Set!.References.Length);
        Assert.Equal(ReferenceRole.Identity, images.Set.References[0].Role);
        Assert.NotNull(made);
    }

    [Fact]
    public async Task The_pictures_of_the_style_are_not_shown_to_the_chat()
    {
        var images = WithReference(out var assistant, out _);
        Assert.True(images.AddStyleImage("ink.png", Support.Picture()), images.Message);
        images.Draft = "make the poses";

        await images.SendAsync();

        var asked = assistant.Requests.Single();
        Assert.DoesNotContain("ink.png", asked.Instructions);
        Assert.DoesNotContain("ink.png", asked.Conversation[^1].Text);
        Assert.Single(asked.Conversation[^1].Files);
    }

    [Fact]
    public void A_project_gives_its_style_and_style_pictures_without_changing_the_item()
    {
        var images = WithReference(out _, out _);
        Assert.True(images.ChangeProject(p => p with { Style = "Watercolour.", Rules = "No words.", Width = 200, Height = 200 }), images.Message);
        Assert.True(images.AddStyleImage("ink.png", Support.Picture()), images.Message);

        images.Draft = "waves";
        images.PlanFromDraft("waves", 128, 96);

        var planned = images.Waiting!.Single();
        Assert.Contains("Watercolour.", planned.Prompt);
        Assert.DoesNotContain("Black and white ink.", planned.Prompt);
        Assert.Contains("No words.", planned.Prompt);
        Assert.Contains("A discreet moustache.", planned.Prompt);
        Assert.Equal(["references/face.png", "$style/ink.png"], planned.References.Select(r => r.File));
        Assert.NotNull(images.Session!.Content("$style/ink.png"));
        Assert.Equal("Black and white ink.", images.Set!.Style);
        Assert.Single(images.Set.References);
        images.CancelPlan();
        Assert.True(images.NewSet("New one", "sfondo"), images.Message);
        Assert.Equal((200, 200), (images.Set!.Width, images.Set.Height));
        Assert.Equal(["sfondo"], images.Set.Tags);
    }

    [Fact]
    public async Task A_pose_is_discussed_with_its_picture_and_several_can_be_made_at_once()
    {
        var images = WithReference(out var assistant, out var maker);
        images.Draft = "waving";
        images.PlanFromDraft("waves", 128, 96);
        images.Copies = 3;
        await images.MakeAsync();
        Assert.Equal(3, maker.Requests.Count);
        Assert.Equal(3, images.Set!.Pictures.Length);
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = "waves", ["description"] = "Arm higher." }, token);
            return "Like this?";
        };

        images.Discuss("waves");
        images.Draft = "arm higher";
        await images.SendAsync();

        var asked = assistant.Requests.Single();
        Assert.Contains("discussing the pose 'waves'", asked.Instructions);
        Assert.Contains("current-waves", asked.Conversation[^1].Text);
        Assert.Equal("arm higher", Assert.Single(asked.Conversation).Text.Split('\n')[0]);
        Assert.All(images.Set.Chat.TakeLast(2), m => Assert.Equal("waves", m.Pose));
        images.Plan([images.Set.Chat[^1].Requests.Single().Id]);
        Assert.Contains("the picture as it is now", images.Waiting!.Single().Prompt);
    }

    [Fact]
    public async Task The_chat_asks_for_pictures_which_are_made_only_after_confirmation()
    {
        var images = WithReference(out var assistant, out var maker);
        string? refused = null;
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = "Waves hello", ["description"] = "Waving.", ["width"] = 200, ["height"] = 120 }, token);
            await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = "thinks", ["description"] = "Hand on chin." }, token);
            refused = await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = "huge", ["description"] = "", ["width"] = 100000 }, token);
            await FakeAssistant.Call(request, "add_poses", new() { ["names"] = new[] { "Sits", "thinks" } }, token);
            return "";
        };
        images.Attach("how.png", Support.Picture(40, 40));
        images.Attach("notes.txt", "wave with the right hand"u8.ToArray());
        images.Draft = "Two poses, the first 200 by 120";

        await images.SendAsync();

        var asked = assistant.Requests.Single();
        Assert.Contains("Black and white ink.", asked.Instructions);
        Assert.Contains("128 x 96", asked.Instructions);
        // The two attached files, then the reference picture of the set.
        Assert.Equal(3, asked.Conversation[^1].Files.Length);
        Assert.Contains("(reference of the set)", asked.Conversation[^1].Text);
        Assert.Contains("Sides go from", refused);
        Assert.Empty(maker.Requests);
        var reply = images.Set!.Chat[^1];
        Assert.Equal([("waves-hello", 200, 120), ("thinks", 128, 96)], reply.Requests.Select(r => (r.Pose, r.Width, r.Height)));
        Assert.Equal(["sits", "thinks", "waves-hello"], images.Set.Poses.Order());

        images.Plan([.. reply.Requests.Select(r => r.Id)]);

        Assert.Equal(2, images.Waiting!.Count);
        // The references of the set come first, then the picture attached to the question; the text file is not a reference.
        Assert.Equal([ReferenceRole.Identity, null], images.Waiting[0].References.Select(r => r.Role));
        Assert.Contains("Reference picture 1: who the character is", images.Waiting[0].Prompt);
        Assert.Contains("A discreet moustache.", images.Waiting[0].Prompt);
        Assert.Empty(maker.Requests);

        await images.MakeAsync();

        Assert.Equal([ImageShape.Landscape, ImageShape.Landscape], maker.Requests.Select(r => r.Shape));
        Assert.All(maker.Requests, r => Assert.Equal(["face.png", "how.png"], r.References.Select(x => x.Name)));
        var candidates = images.Set!.Pictures;
        Assert.Equal([(200, 120), (128, 96)], candidates.Select(p => Pixels.Size(images.Session!.Content(p.File))!.Value));
        Assert.All(candidates, p => Assert.Equal((PictureState.Candidate, "fake image model"), (p.State, p.Model)));
        Assert.All(images.Set.Chat[^1].Requests, r => Assert.True(r.Done));
        Assert.Contains("2 of 2", images.Message);

        Assert.True(images.Approve(candidates[0].Id), images.Message);
        Assert.True(File.Exists(Path.Combine(images.Session!.Folder, "poses", "marco-waves-hello.png")));
    }

    [Fact]
    public async Task What_was_attached_before_goes_with_the_next_message_too()
    {
        var images = WithReference(out var assistant, out _);
        images.Attach("poses.png", Support.Picture(40, 40));
        images.Draft = "These are the poses";
        await images.SendAsync();

        images.Draft = "Make them all";
        await images.SendAsync();

        var last = assistant.Requests[^1].Conversation[^1];
        Assert.Equal(2, last.Files.Length);
        Assert.Contains("(attached earlier)", last.Text);
        Assert.DoesNotContain("[Files with this message", images.Set!.Chat[^2].Text);
    }

    [Fact]
    public async Task A_picture_can_be_asked_directly_and_again_with_a_correction()
    {
        var images = WithReference(out var assistant, out var maker);
        assistant.Unavailable = "No assistant.";
        images.Draft = "Explaining at a whiteboard";

        images.PlanFromDraft("At the whiteboard", 300, 300);
        await images.MakeAsync();

        var picture = Assert.Single(images.Set!.Pictures);
        Assert.Equal("at-the-whiteboard", picture.Pose);
        Assert.Empty(assistant.Requests);
        images.PlanAgain(picture, "no marker in the hand");
        Assert.Contains("Explaining at a whiteboard\nCorrection: no marker in the hand", images.Waiting!.Single().Prompt);
        images.CancelPlan();
        Assert.Single(maker.Requests);
    }

    [Fact]
    public async Task A_refusal_stops_a_series_only_when_the_next_would_fail_too()
    {
        var images = WithReference(out var assistant, out var maker);
        assistant.Answer = async (request, token) =>
        {
            foreach (var pose in new[] { "a", "b", "c" })
                await FakeAssistant.Call(request, "request_picture", new() { ["pose"] = pose, ["description"] = pose }, token);
            return "Three.";
        };
        images.Draft = "three";
        await images.SendAsync();
        maker.Answer = (n, _) => n switch
        {
            0 => throw new ImageException("Refused this subject."),
            _ => throw new ImageException("The service refused the key.", stopsSeries: true),
        };

        images.Plan([.. images.Set!.Chat[^1].Requests.Select(r => r.Id)]);
        await images.MakeAsync();

        Assert.Equal(2, maker.Requests.Count);
        Assert.True(images.MessageIsError);
        Assert.Contains("a: Refused this subject.", images.Message);
        Assert.Contains("b: The service refused the key.", images.Message);
        Assert.Empty(images.Set.Pictures);
        Assert.All(images.Set.Chat[^1].Requests, r => Assert.False(r.Done));
    }

    [Fact]
    public async Task What_is_missing_is_made_in_every_item_that_holds_no_other()
    {
        var images = WithReference(out _, out var maker);
        Assert.True(images.AddPose("waves"), images.Message);
        Assert.True(images.NewItem("Scenery", ""), images.Message);
        Assert.True(images.SetKind("sfondo"), images.Message);
        Assert.True(images.NewItem("Street", "scenery"), images.Message);
        Assert.True(images.ChangeProject(p => p with { PixelGrid = 16 }), images.Message);

        var missing = images.Missing();
        await images.MakeBatchAsync(missing);

        Assert.Equal(["marco/waves", "street/base"], missing.Select(e => $"{e.Id}/{e.Pose}"));
        Assert.Equal(["street/base"], images.Missing("scenery", redo: true).Select(e => $"{e.Id}/{e.Pose}"));
        Assert.Empty(images.Missing());
        Assert.Equal(2, maker.Requests.Count);
        Assert.Contains("wide view", maker.Requests[1].Prompt);
        Assert.Equal("street", images.Session!.Slug);
        Assert.Equal("base", images.Set!.Pictures.Single().Pose);
        Assert.True(images.Set.Chat.Single().Requests.Single().Done);
    }

    [Fact]
    public async Task Making_can_be_stopped_keeping_what_arrived()
    {
        var images = WithReference(out _, out var maker);
        var wait = new TaskCompletionSource<byte[]>();
        maker.Answer = (n, token) => n == 0 ? Task.FromResult(Support.Picture()) : wait.Task.WaitAsync(token);
        images.Draft = "x";
        images.PlanFromDraft("one", 64, 64);
        images.Draft = "y";
        images.PlanFromDraft("two", 64, 64);
        images.Plan([.. images.Set!.Chat.SelectMany(m => m.Requests).Select(r => r.Id)]);

        var making = images.MakeAsync();
        Assert.True(images.Making);
        images.StopMaking();
        await making;

        Assert.False(images.Making);
        Assert.Equal("one", Assert.Single(images.Set!.Pictures).Pose);
        Assert.Contains("1 of 2", images.Message);
    }

    [Fact]
    public async Task A_similar_set_takes_the_style_and_uses_the_pictures_for_the_style_only()
    {
        var images = WithReference(out var assistant, out _);
        images.AddPose("saluta");
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "propose_similar_set", new() { ["name"] = "Anna", ["description"] = "Short hair." }, token);
            return "A colleague.";
        };
        images.Draft = "a colleague";
        await images.SendAsync();
        var proposal = images.Set!.Chat[^1].Similar.Single();
        var original = images.Session!.Folder;

        Assert.True(images.CreateSimilar(proposal.Name, proposal.Description), images.Message);

        var set = images.Set!;
        Assert.Equal(("Anna", "Short hair.", "Black and white ink.", 128), (set.Name, set.Description, set.Style, set.Width));
        Assert.Equal(ReferenceRole.Style, set.References.Single().Role);
        Assert.Equal(["saluta"], set.Poses);
        Assert.Empty(set.Chat);
        Assert.NotEqual(original, images.Session!.Folder);
        Assert.Contains("Do not copy who is drawn", SetAssistant.Prompt(set, new PictureRequest("q", "saluta", "", 64, 64), [("a.png", ReferenceRole.Style)]));
        Assert.Contains("There is no picture of", SetAssistant.Prompt(set, new PictureRequest("q", "saluta", "", 64, 64), [("a.png", ReferenceRole.Style)]));
        Assert.False(SetAssistant.ShowsSubject([ReferenceRole.Style, ReferenceRole.Pose]));
        Assert.True(SetAssistant.ShowsSubject([ReferenceRole.Style, ReferenceRole.Identity]));
    }

    [Fact]
    public void Without_an_image_model_nothing_is_planned_and_references_stay_as_files()
    {
        var images = WithReference(out _, out var maker);
        maker.Unavailable = "Pictures cannot be generated.";
        images.Draft = "x";
        images.PlanFromDraft("one", 64, 64);
        Assert.Null(images.Waiting);
        Assert.Contains("cannot be generated", images.Message);

        var reference = images.Set!.References[0];
        Assert.True(images.RemoveReference(reference.Id));
        Assert.True(File.Exists(images.Session!.PathOf(reference.File)));
        Assert.False(images.AddReference("bad.png", [1, 2, 3], ReferenceRole.Body));
    }

    [Fact]
    public void A_set_open_in_another_window_can_be_taken_over()
    {
        var library = Support.NewFolder();
        var locks = new DocumentLocks();
        var (first, _, _) = Support.Window(library, locks);
        var (second, _, _) = Support.Window(library, locks);
        Assert.True(first.NewSet("X"));
        second.Open(first.Session!.Folder);
        Assert.Null(second.Session);

        Assert.True(second.OpenHere(), second.Message);
        Assert.False(first.AddPose("late"));
        first.LeaveIfTaken();

        Assert.Null(first.Session);
        Assert.Empty(second.Set!.Poses);
        Assert.True(second.AddPose("mine"));
    }
}
