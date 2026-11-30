using Microsoft.Extensions.AI;

namespace StoryWords.Tests;

/// <summary>A window of the application: the tree, the conversation and the assistant.</summary>
public class TalkTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task Say(IdeaController ideas, string text)
    {
        ideas.Draft = text;
        await ideas.SendAsync();
    }

    [Fact]
    public void A_new_idea_is_a_folder_with_one_theme_saved_at_once()
    {
        var folder = Support.NewFolder();
        var (ideas, _) = Support.Window(folder);

        Assert.True(ideas.New("Museum: old/new?"), ideas.Message);

        Assert.Equal("Museum old new", ideas.Session!.Name);
        Assert.Equal("Museum: old/new?", ideas.Current!.Title);
        Assert.True(ideas.New("Museum: old/new?"));
        Assert.Equal("Museum old new 2", ideas.Session.Name);
        ideas.AddTheme(ideas.Current!.Id, "Rooms");
        ideas.Close();
        Assert.True(ideas.Open("Museum old new 2", PackageKind.Folder), ideas.Message);
        Assert.Equal(2, ideas.Idea!.Themes.Length);
        Assert.Equal(2, ideas.Folder.List().Count);
    }

    [Fact]
    public void A_document_open_in_one_window_is_refused_to_another()
    {
        var folder = Support.NewFolder();
        var locks = new DocumentLocks();
        var (first, _) = Support.Window(folder, locks);
        var (second, _) = Support.Window(folder, locks);
        Assert.True(first.New("x"));

        second.Open("x", PackageKind.Folder);

        Assert.Null(second.Session);
        Assert.Equal(first.Session!.Location, second.HeldElsewhere);
        first.Close();
        Assert.True(second.Open("x", PackageKind.Folder), second.Message);
        Assert.NotNull(second.Session);
        Assert.Null(second.HeldElsewhere);
    }

    [Fact]
    public void An_idea_can_be_taken_over_and_the_other_window_writes_no_more()
    {
        var folder = Support.NewFolder();
        var locks = new DocumentLocks();
        var (first, _) = Support.Window(folder, locks);
        var (second, _) = Support.Window(folder, locks);
        Assert.True(first.New("x"));
        first.AddTheme(first.Current!.Id, "Written in the first");
        second.Open("x", PackageKind.Folder);

        Assert.True(second.OpenHere(), second.Message);

        Assert.Equal(2, second.Idea!.Themes.Length);
        // Before the first window notices, nothing of it reaches the files.
        first.AddTheme(null, "Too late");
        Assert.Contains("another window", first.Message);
        Assert.Equal(2, IdeaSession.Open(second.Session!.Location).Idea.Themes.Length);
        first.LeaveIfTaken();
        Assert.Null(first.Session);
        Assert.Contains("go on there", first.Message);
        second.AddTheme(null, "Goes on");
        Assert.Equal(3, IdeaSession.Open(second.Session.Location).Idea.Themes.Length);
        second.LeaveIfTaken();
        Assert.NotNull(second.Session);
    }

    [Fact]
    public void A_document_that_cannot_be_read_leaves_the_open_one_held()
    {
        var folder = Support.NewFolder();
        var locks = new DocumentLocks();
        var (first, _) = Support.Window(folder, locks);
        var (second, _) = Support.Window(folder, locks);
        Assert.True(first.New("good"));

        Assert.False(first.Open("missing", PackageKind.Folder));
        second.Open("good", PackageKind.Folder);

        Assert.Equal(first.Session!.Location, second.HeldElsewhere);
    }

    [Fact]
    public async Task The_model_receives_the_themes_above_the_links_and_the_conversation_and_nothing_else()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        ideas.SetSummary(root, "A museum in a school.");
        var money = ideas.AddTheme(root, "Money")!;
        await Say(ideas, "Secret about money");
        ideas.SetSummary(money, "Little money.");
        var rooms = ideas.AddTheme(root, "Rooms")!;
        await Say(ideas, "How many rooms?");
        ideas.AddTheme(root, "Unrelated");
        await Say(ideas, "Unrelated secret");
        var lab = ideas.AddTheme(rooms, "Laboratory")!;
        ideas.Link(lab, money);
        model.Requests.Clear();

        await Say(ideas, "What do we need?");

        var request = Assert.Single(model.Requests);
        Assert.Contains("A museum in a school.", request.Instructions);
        // The theme above has no summary: the beginning of its latest answer stands for it.
        Assert.Contains("No summary yet. The latest answer begins: An answer.", request.Instructions);
        Assert.Contains("Linked theme: Money", request.Instructions);
        Assert.Contains("Little money.", request.Instructions);
        Assert.DoesNotContain("Secret about money", request.Instructions);
        Assert.DoesNotContain("Unrelated", request.Instructions);
        Assert.Equal(["What do we need?"], request.Conversation.Select(t => t.Text));
        Assert.Equal(["propose_subtheme", "propose_class", "propose_tags"], request.Tools.Select(t => t.Name));
        var answer = ideas.Current!.Messages[^1];
        Assert.Equal(("An answer.", "fake model", 15L), (answer.Text, answer.Model, answer.Tokens));

        ideas.Link(lab, money, full: true);
        await Say(ideas, "And now?");
        Assert.Contains("Secret about money", model.Requests[^1].Instructions);
        Assert.Equal(3, model.Requests[^1].Conversation.Count);
    }

    [Fact]
    public async Task Moving_a_theme_marks_its_earlier_answers_and_changes_what_is_sent()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        var money = ideas.AddTheme(root, "Money")!;
        var rooms = ideas.AddTheme(root, "Rooms")!;
        await Say(ideas, "How many?");
        var answer = ideas.Current!.Messages[^1];
        Assert.Equal(ideas.Idea!.ContextOf(rooms), answer.Context);

        ideas.MoveUnder(rooms, money);

        Assert.NotEqual(ideas.Idea!.ContextOf(rooms), ideas.Idea.Theme(rooms)!.Messages[^1].Context);
        Assert.Equal(answer.Text, ideas.Idea.Theme(rooms)!.Messages[^1].Text);
        Assert.Contains("Above: Money", ideas.Preview()!.Parts.Select(p => p.Title));
        ideas.Undo();
        Assert.Equal(ideas.Idea!.ContextOf(rooms), answer.Context);
    }

    [Fact]
    public async Task Hash_words_classify_and_tag_the_theme()
    {
        var (ideas, _) = Support.Window();
        ideas.New("Museum");

        await Say(ideas, "We cannot pay the rent #Risk #money, see C# and a#b #to-do #money");

        Assert.Equal("todo", ideas.Current!.Class);
        Assert.Equal(["money"], ideas.Current.Tags);
        ideas.Undo();
        ideas.Undo();
        Assert.Null(ideas.Current!.Class);
        Assert.Empty(ideas.Current.Messages);
    }

    [Fact]
    public async Task Files_go_with_the_message_and_again_only_when_chosen()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        ideas.Attach("list.csv", "a,b"u8);
        ideas.Attach("photo.png", new byte[] { 1, 2, 3 });
        ideas.Attach("tool.bin", new byte[] { 0 });
        var preview = ideas.Preview()!;
        Assert.Contains(preview.Parts, p => p.Title == "File: list.csv" && p.Tokens > 0);
        Assert.Contains(preview.Parts, p => p.Title == "File: photo.png" && p.Tokens is null);
        Assert.Contains(preview.Parts, p => p.Title == "File: tool.bin" && p.Detail.StartsWith("not sent"));
        Assert.Empty(ideas.Idea!.Files);

        await Say(ideas, "Look at these");

        var sent = model.Requests[^1].Conversation[^1].Files;
        Assert.Equal(2, sent.Length);
        Assert.Contains("a,b", Assert.IsType<TextContent>(sent[0]).Text);
        Assert.Equal("image/png", Assert.IsType<DataContent>(sent[1]).MediaType);
        Assert.Equal(3, ideas.Idea!.Files.Length);
        Assert.Empty(ideas.Pending);

        await Say(ideas, "And now without them");
        Assert.All(model.Requests[^1].Conversation, t => Assert.Empty(t.Files));
        Assert.Contains("[Attached then: list.csv, photo.png, tool.bin]", model.Requests[^1].Conversation[0].Text);

        ideas.SendAgain(ideas.ThemeFiles[1].Id, true);
        await Say(ideas, "The picture again");
        Assert.Equal("photo.png", Assert.IsType<DataContent>(Assert.Single(model.Requests[^1].Conversation[^1].Files)).Name);
        var reopened = IdeaSession.Open(ideas.Session!.Location);
        Assert.Equal([1, 2, 3], reopened.Content(reopened.Idea.Files[1].Id)!.Value);
    }

    [Fact]
    public async Task What_the_assistant_proposes_changes_nothing_until_accepted()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        string? refused = null;
        model.Answer = async (request, _, token) =>
        {
            await FakeAssistant.Call(request, "propose_subtheme", new { title = "Visitors", opening = "Who would come?" }, token);
            await FakeAssistant.Call(request, "propose_class", new { classId = "idea", reason = "It is new." }, token);
            refused = await FakeAssistant.Call(request, "propose_class", new { classId = "nothing", reason = "" }, token);
            await FakeAssistant.Call(request, "propose_tags", new { tags = new[] { "school", "#history" }, reason = "" }, token);
            return "";
        };

        await Say(ideas, "A museum");

        Assert.Contains("There is no class 'nothing'", refused);
        var answer = ideas.Current!.Messages[^1];
        Assert.Equal("Here are some proposals.", answer.Text);
        var proposals = ideas.ProposalsOf(answer.Id).ToList();
        Assert.Equal([ProposalKind.Theme, ProposalKind.Class, ProposalKind.Tags], proposals.Select(p => p.Kind));
        Assert.Single(ideas.Idea!.Themes);
        Assert.Null(ideas.Current.Class);

        foreach (var proposal in proposals) ideas.Accept(answer.Id, proposal);

        Assert.Equal(root, ideas.Current!.Id);
        Assert.Equal("idea", ideas.Current.Class);
        Assert.Equal(["school", "history"], ideas.Current.Tags);
        var child = ideas.Idea!.Children(root).Single();
        Assert.Equal(("Visitors", answer.Id), (child.Title, child.From));
        Assert.Empty(ideas.ProposalsOf(answer.Id));
        ideas.Select(child.Id);
        Assert.Equal("Who would come?", ideas.Draft);
        Assert.Contains("started from this message", ideas.Preview()!.Instructions);
    }

    [Fact]
    public async Task A_sub_theme_starts_from_a_message_or_from_selected_words()
    {
        var (ideas, model) = Support.Window();
        model.Answer = (_, _, _) => Task.FromResult("Open on weekends\nand charge a small fee.");
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        await Say(ideas, "When?");
        var answer = ideas.Current!.Messages[^1];

        ideas.Branch(answer.Id);

        Assert.Equal(("Open on weekends", root, answer.Id), (ideas.Current!.Title, ideas.Current.Parent, ideas.Current.From));
        Assert.Contains("charge a small fee", ideas.Preview()!.Instructions);
        ideas.Select(root);
        ideas.Branch(answer.Id, "a small fee");
        Assert.Equal("a small fee", ideas.Current!.Title);
        Assert.Equal("About \"a small fee\": ", ideas.Draft);
    }

    [Fact]
    public async Task The_answer_is_seen_while_written_stays_in_its_theme_and_can_be_stopped()
    {
        var (ideas, model) = Support.Window();
        var wait = new TaskCompletionSource<string>();
        model.Answer = (_, events, token) =>
        {
            events!(new ReplyText("Half"));
            return wait.Task.WaitAsync(token);
        };
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        var other = ideas.AddTheme(root, "Other")!;
        ideas.Select(root);

        var asking = Say(ideas, "Question");

        Assert.Equal(("Half", root), (ideas.Streamed, ideas.BusyTheme));
        ideas.Select(other);
        Assert.False(ideas.CanSend);
        wait.SetResult("Whole answer");
        await asking;
        Assert.Equal("Whole answer", ideas.Idea!.Theme(root)!.Messages[^1].Text);
        Assert.Empty(ideas.Current!.Messages);
        Assert.False(ideas.Busy);

        ideas.Select(root);
        wait = new TaskCompletionSource<string>();
        asking = Say(ideas, "Another");
        ideas.Stop();
        await asking;
        Assert.Contains("Stopped", ideas.Message);
        Assert.Equal("Another", ideas.Current!.Messages[^1].Text);
        Assert.True(ideas.CanAskAgain);
        model.Answer = (_, _, _) => Task.FromResult("At last");
        await ideas.AskAgainAsync();
        Assert.Equal(["Another", "At last"], ideas.Current!.Messages.TakeLast(2).Select(m => m.Text));
    }

    [Fact]
    public async Task A_failure_is_reported_and_without_an_assistant_messages_are_notes()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        model.Answer = (_, _, _) => throw new InvalidOperationException("The service said no.");

        await Say(ideas, "Hello");

        Assert.True(ideas.MessageIsError);
        Assert.Contains("The service said no.", ideas.Message);
        Assert.Single(ideas.Current!.Messages);

        model.Unavailable = "The assistant is not configured.";
        await Say(ideas, "A note");
        Assert.Contains("Kept as a note", ideas.Message);
        Assert.Equal(2, ideas.Current!.Messages.Length);
        Assert.False(ideas.CanAskAgain);
    }

    [Fact]
    public async Task A_summary_is_asked_stored_and_marked_when_the_conversation_goes_on()
    {
        var (ideas, model) = Support.Window();
        ideas.New("Museum");
        await Say(ideas, "Opening hours");
        model.Answer = (request, _, _) => Task.FromResult(request.Tools.Count == 0 ? "Open on weekends." : "Yes.");

        await ideas.SummarizeAsync();

        Assert.Equal("Open on weekends.", ideas.Current!.Summary);
        Assert.False(ideas.Current.SummaryIsOld);
        Assert.Contains("Opening hours", model.Requests[^1].Conversation.Single().Text);
        await Say(ideas, "And in summer?");
        Assert.True(ideas.Current!.SummaryIsOld);
    }

    [Fact]
    public void The_tree_is_filtered_by_words_and_class_keeping_the_way_to_what_is_found()
    {
        var (ideas, _) = Support.Window();
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        var rooms = ideas.AddTheme(root, "Rooms")!;
        var lab = ideas.AddTheme(rooms, "Laboratory")!;
        var money = ideas.AddTheme(root, "Money")!;
        ideas.SetClass(money, "risk");
        ideas.SetTags(lab, "soldering, tools");

        ideas.Filter("#solder", null);

        Assert.Equal([true, true, true, false], new[] { root, rooms, lab, money }.Select(id => ideas.IsListed(ideas.Idea!.Theme(id)!)));
        Assert.False(ideas.Matches(ideas.Idea!.Theme(rooms)!));
        ideas.Filter("", "risk");
        Assert.Equal([true, false, false, true], new[] { root, rooms, lab, money }.Select(id => ideas.IsListed(ideas.Idea!.Theme(id)!)));
    }

    [Fact]
    public void Themes_are_moved_in_the_tree_and_deleted_with_what_is_below()
    {
        var (ideas, _) = Support.Window();
        ideas.New("Museum");
        var root = ideas.Current!.Id;
        var a = ideas.AddTheme(root, "A")!;
        var b = ideas.AddSibling(a)!;
        var c = ideas.AddSibling(b)!;
        string[] Under(string? id) => [.. ideas.Idea!.Children(id).Select(t => t.Id)];

        ideas.MoveUp(c);
        Assert.Equal([a, c, b], Under(root));
        ideas.Indent(c);
        Assert.Equal([c], Under(a));
        ideas.Outdent(c);
        Assert.Equal([a, c, b], Under(root));
        ideas.MoveDown(a);
        Assert.Equal([c, a, b], Under(root));
        ideas.Indent(b);
        ideas.Select(b);
        ideas.Delete(a);
        Assert.Equal([c], Under(root));
        Assert.Equal(root, ideas.Current!.Id);
        ideas.Undo();
        Assert.Equal([b], Under(a));
    }
}
