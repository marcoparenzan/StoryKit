namespace StoryWords.Tests;

public sealed class AssistantTreeTests
{
    private static WordsProject Story() => WordsProject.Start("Test")
        .Add(new Node("dinner", "scenes", NodeKind.Scene, "Dinner", "Presenti: Anna. Anna lays the table; Annabel watches."))
        .Add(new Node("gift", "scenes", NodeKind.Scene, "Gift", "Anna opens the box."))
        .Add(new Node("anna", "characters", NodeKind.Character, "Anna", "A girl."));

    private static string[] Scenes(WordsProject project) => [.. project.Children("scenes").Select(n => n.Title)];

    [Fact]
    public void Nodes_are_added_and_moved_before_a_brother()
    {
        var project = Story().Add(new Node("snow", "scenes", NodeKind.Scene, "Snow"), "gift");
        Assert.Equal(["Dinner", "Snow", "Gift"], Scenes(project));

        project = project.Move("gift", "scenes", "dinner");
        Assert.Equal(["Gift", "Dinner", "Snow"], Scenes(project));

        // Not a brother: last.
        Assert.Equal(["Dinner", "Snow", "Gift"], Scenes(project.Move("gift", "scenes", "anna")));
    }

    [Fact]
    public void A_copy_holds_a_copy_of_what_was_held_and_can_be_read_back()
    {
        var project = Story().Copy("scenes", "n-copy", null, "sprites");

        Assert.Equal(["Story", "Scenes", "Scenes", "Sprites"], project.Children(null).Select(n => n.Title));
        Assert.Equal(["Dinner", "Gift"], project.Children("n-copy").Select(n => n.Title));
        Assert.Equal(project.Nodes.Length, WordsProject.Read(WordsProject.Write(project)).Nodes.Length);
    }

    [Fact]
    public void A_name_is_replaced_where_it_is_a_whole_word()
    {
        var project = Story().ReplaceWords("Anna", "Giulia");

        Assert.Equal("Giulia", project.Find("anna")!.Title);
        Assert.Equal("Presenti: Giulia. Giulia lays the table; Annabel watches.", project.Find("dinner")!.Text);
        Assert.Equal("Anna opens the box.", Story().ReplaceWords("Anna", "Giulia", "dinner").Find("gift")!.Text);
    }

    [Fact]
    public async Task The_assistant_at_the_side_orders_the_scenes_shows_one_and_keeps_its_conversation()
    {
        var (words, assistant) = Support.Window();
        words.NewProject("Test");
        words.AddNode("scenes", NodeKind.Scene, "Dinner");
        words.AddNode("scenes", NodeKind.Scene, "Gift");
        var gift = words.Current!;
        var dinner = words.Project!.Children("scenes").First().Id;
        words.Select("story");
        assistant.Answer = async (request, cancellation) =>
        {
            await FakeAssistant.Call(request, "move_object", new() { ["id"] = gift, ["parentId"] = "scenes", ["beforeId"] = dinner }, cancellation);
            await FakeAssistant.Call(request, "open_object", new() { ["id"] = gift }, cancellation);
            return "The gift comes first.";
        };
        words.ProjectTalk.Draft = "Put the gift first";

        await words.SendAsync(words.ProjectTalk);

        Assert.Equal(["Gift", "Dinner"], Scenes(words.Project));
        Assert.Equal(gift, words.Current);
        Assert.Empty(words.Chat);
        Assert.Equal(["Put the gift first", "The gift comes first."], words.ProjectTalk.Chat.Select(m => m.Text));
        Assert.Equal(["moved “Gift”"], words.ProjectTalk.Chat[1].Changes);

        words.Undo();
        Assert.Equal(["Dinner", "Gift"], Scenes(words.Project));

        // The chat of an object knows of it and can read it; it does not move the window.
        var folder = words.Session!.Folder;
        words.Close();
        Assert.Empty(words.ProjectTalk.Chat);
        words.Open(folder);
        Assert.Equal(2, words.ProjectTalk.Chat.Length);
        var told = "";
        assistant.Answer = async (request, cancellation) =>
        {
            Assert.DoesNotContain(request.Tools, t => t.Name == "open_object");
            told = await FakeAssistant.Call(request, "read_chat", new() { ["id"] = WordsSession.ProjectChat }, cancellation);
            return "Read.";
        };
        words.Draft = "What did we say?";
        await words.SendAsync();

        Assert.Contains("Put the gift first", told);
        Assert.Contains(WordsSession.ProjectChat, assistant.Requests[^1].Instructions);
    }
}
