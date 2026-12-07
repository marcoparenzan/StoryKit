namespace StoryWords.Tests;

public class WordsTests
{
    [Fact]
    public void A_project_is_read_back_as_it_was_written()
    {
        var project = WordsProject.Start("Xmas").Change("story", n => n with { Text = "Once:\n  \"upon\" # a time" });

        var back = WordsProject.Read(WordsProject.Write(project));

        Assert.Equal(project.Nodes, back.Nodes);
        Assert.Equal("Xmas", back.Name);
    }

    [Fact]
    public void The_tree_is_never_made_into_a_loop()
    {
        var project = WordsProject.Start("X");

        Assert.Equal(project.Nodes, project.Move("sprites", "characters").Nodes);
        Assert.Equal("scenes", project.Move("characters", "scenes").Find("characters")!.Parent);
        Assert.Equal(2, project.Remove("sprites").Nodes.Length);
        var text = WordsProject.Write(project).Replace("parent: sprites", "parent: nowhere");
        Assert.Contains("missing parent", Assert.Throws<DocumentFormatException>(() => WordsProject.Read(text)).Message);
    }

    [Fact]
    public async Task The_chat_creates_and_writes_objects_and_the_change_can_be_undone()
    {
        var (words, assistant) = Support.Window();
        Assert.True(words.NewProject("Xmas"), words.Message);
        words.Select("scenes");
        assistant.Answer = async (request, token) =>
        {
            var created = await FakeAssistant.Call(request, "create_object",
                new() { ["kind"] = "scene", ["title"] = "1. The attack", ["parentId"] = "scenes", ["text"] = "" }, token);
            var id = created.Split(' ')[^1].TrimEnd('.');
            await FakeAssistant.Call(request, "write_object", new() { ["id"] = id, ["text"] = "A control room." }, token);
            await FakeAssistant.Call(request, "write_object", new() { ["id"] = "story", ["text"] = "A story." }, token);
            return "";
        };
        words.Draft = "make the first scene";

        await words.SendAsync();

        var scene = Assert.Single(words.Project!.Children("scenes"));
        Assert.Equal(("1. The attack", "A control room.", NodeKind.Scene), (scene.Title, scene.Text, scene.Kind));
        Assert.Equal("A story.", words.Project.Find("story")!.Text);
        Assert.Equal(3, words.Chat[^1].Changes.Length);
        Assert.Contains("Open object: Scenes", assistant.Requests.Single().Instructions);
        Assert.Single(Directory.GetFiles(Path.Combine(words.Session!.Folder, ".storywords", "history")));
        Assert.Equal(WordsProject.Write(words.Project), WordsProject.Write(WordsSession.Open(words.Session.Folder).Project));

        words.Undo();

        Assert.Empty(words.Project.Children("scenes"));
        Assert.Equal("", words.Project.Find("story")!.Text);
    }

    [Fact]
    public async Task A_failed_answer_changes_nothing_and_each_object_has_its_own_chat()
    {
        var (words, assistant) = Support.Window();
        words.NewProject("Xmas");
        assistant.Answer = async (request, token) =>
        {
            await FakeAssistant.Call(request, "remove_object", new() { ["id"] = "sprites" }, token);
            throw new InvalidOperationException("no service");
        };
        words.Draft = "remove the sprites";

        await words.SendAsync();

        Assert.True(words.MessageIsError);
        Assert.NotNull(words.Project!.Find("sprites"));
        Assert.Single(words.Chat);
        words.Select("scenes");
        Assert.Empty(words.Chat);
    }

    [Fact]
    public async Task The_chat_of_one_object_can_read_what_was_said_about_another()
    {
        var (words, assistant) = Support.Window();
        words.NewProject("Xmas");
        words.Select("story");
        words.Draft = "the hero is a lighthouse keeper";
        await words.SendAsync();
        words.Select("scenes");
        var read = "";
        assistant.Answer = async (request, token) =>
        {
            read = await FakeAssistant.Call(request, "read_chat", new() { ["id"] = "story" }, token);
            return "Read.";
        };
        words.Draft = "make the scenes";

        await words.SendAsync();

        Assert.Contains("- Story [id: story], messages: 2", assistant.Requests[^1].Instructions);
        Assert.Contains("lighthouse keeper", read);
        Assert.Contains("An answer.", read);
        Assert.Single(assistant.Requests[^1].Conversation);
    }

    [Fact]
    public void What_to_draw_is_taken_from_a_branch_with_what_holds_each_one()
    {
        var project = WordsProject.Start("Xmas")
            .Add(new Node("boys", "characters", NodeKind.Character, "Dev Boys", "Six of them."))
            .Add(new Node("marco", "boys", NodeKind.Character, "Marco"))
            .Add(new Node("pc", "objects", NodeKind.Object, "Computer"));

        var all = Sprites.Of(project, "sprites").Select(f => f.Sprite).ToList();

        Assert.Equal([("Dev Boys", "personaggio", ""), ("Marco", "personaggio", "Dev Boys"), ("Computer", "oggetto", "")],
            all.Select(s => (s.Name, s.Kind, s.Inside)));
        Assert.Equal(all, SpriteList.Read(SpriteList.Write(all)));
        Assert.Equal("Dev Boys", Assert.Single(Sprites.Of(project, "marco")).Sprite.Inside);
        Assert.Empty(Sprites.Of(project, "scenes"));
    }

    [Fact]
    public void A_project_changed_outside_is_not_written_over()
    {
        var (words, _) = Support.Window();
        words.NewProject("Xmas");
        var file = Path.Combine(words.Session!.Folder, WordsProject.FileName);
        File.WriteAllText(file, File.ReadAllText(file).Replace("title: Story", "title: Elsewhere"));

        Assert.False(words.SetText("story", "mine"));

        Assert.Contains("changed on disk", words.Message);
        Assert.Contains("title: Elsewhere", File.ReadAllText(file));
    }
}
