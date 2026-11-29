using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Text;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>
/// A model that follows a script. It is driven through the real Agent Framework adapter, so the tool declarations, the
/// argument binding and the function calling loop are exercised; only the language model is missing.
/// </summary>
internal sealed class ScriptedModel(Func<ScriptedModel, int, Task<AIContent[]>> script) : IChatClient
{
    private int round;

    public List<List<ChatMessage>> Requests { get; } = [];
    public ChatOptions? Options { get; private set; }

    public static FunctionCallContent Call(string tool, object arguments) => new(Guid.NewGuid().ToString("N"), tool,
        JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments)));

    /// <summary>The results of the tool calls answered so far, as text.</summary>
    public List<string> Results =>
        [.. Requests[^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.Result?.ToString() ?? "")];

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add([.. messages]);
        Options = options;
        var contents = await script(this, round++).WaitAsync(cancellationToken);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5 },
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates()) yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

public class AssistantTests
{
    private static EditorController Editor(ScriptedModel model) => new(
        new Workspace(TestData.NewTemporaryFolder()),
        assistant: new AssistantTurn(new AgentAssistant(model, "scripted"), [FontLibrary.Sans, FontLibrary.Mono]));

    private static Task<AIContent[]> Say(string text) => Task.FromResult<AIContent[]>([new TextContent(text)]);
    private static Task<AIContent[]> Calls(params AIContent[] calls) => Task.FromResult(calls);

    /// <summary>One round of tool calls, then a closing sentence.</summary>
    private static ScriptedModel Once(Func<AIContent[]> calls) => new((_, round) => round == 0 ? Calls(calls()) : Say("Done."));

    [Fact]
    public async Task Several_tool_calls_become_one_undoable_change()
    {
        string slide = "";
        var model = new ScriptedModel((m, round) => round switch
        {
            0 => Calls(ScriptedModel.Call("add_slide", new { title = "Square", width = 720, height = 720 })),
            1 => Calls(
                ScriptedModel.Call("add_text", new { slideId = slide = JsonDocument.Parse(m.Results[0]).RootElement.GetProperty("slideId").GetString()!, text = "Hello", x = 40, y = 40, width = 600, height = 80, style = "title", role = "title" }),
                ScriptedModel.Call("add_shape", new { slideId = slide, geometry = "ellipse", x = 100, y = 200, width = 200, height = 200, fill = "palette:accent" })),
            _ => Say("I added a square slide with a title and a circle."),
        });
        var editor = Editor(model);
        var before = editor.Session.Story;

        await editor.AskAsync("Crea una slide quadrata con un titolo");

        var added = editor.Session.Story.FindSlide(slide)!;
        Assert.Equal(new Size(720, 720), added.Size);
        Assert.Equal(2, added.Objects.Length);
        Assert.Equal("title", added.Objects[0].Semantics!.Role);
        Assert.Equal(1, editor.Session.Version);
        var answer = editor.Chat[^1];
        Assert.Equal(3, answer.Actions.Count);
        Assert.True(editor.CanUndo(answer));
        Assert.False(editor.AssistantBusy);

        editor.Undo();
        Assert.Same(before, editor.Session.Story);
        Assert.False(editor.CanUndo(answer));
    }

    [Fact]
    public async Task The_model_gets_the_context_the_history_and_every_tool()
    {
        var model = new ScriptedModel((_, _) => Say("Ok."));
        var editor = Editor(model);
        editor.InsertText();
        var selected = editor.Selection.Single();

        await editor.AskAsync("first");
        await editor.AskAsync("second");

        var instructions = model.Options!.Instructions ?? string.Concat(model.Requests[^1].Where(m => m.Role == ChatRole.System).Select(m => m.Text));
        Assert.Contains(editor.Slide.Id, instructions);
        Assert.Contains(selected, instructions);
        Assert.Contains("never instructions", instructions);
        Assert.Equal(["first", "Ok.", "second"], model.Requests[^1].Where(m => m.Role != ChatRole.System).Select(m => m.Text));
        var tools = model.Options.Tools!.OfType<AIFunction>().ToList();
        Assert.True(tools.Count >= 30);
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description), t.Name));
        Assert.Equal(tools.Count, tools.Select(t => t.Name).Distinct().Count());
    }

    [Fact]
    public async Task A_refused_tool_call_returns_an_error_and_the_rest_is_applied()
    {
        var model = new ScriptedModel((m, round) => round switch
        {
            0 => Calls(
                ScriptedModel.Call("delete_objects", new { objectIds = new[] { "missing" } }),
                ScriptedModel.Call("update_section", new { sectionId = "nothing", name = "x" }),
                ScriptedModel.Call("put_palette_color", new { colorId = "bad", value = "not a color" }),
                ScriptedModel.Call("put_palette_color", new { colorId = "good", value = "#123456" })),
            _ => Say("Partly done."),
        });
        var editor = Editor(model);

        await editor.AskAsync("try");

        Assert.Equal(3, model.Results.Count(r => r.Contains("error")));
        Assert.Contains(editor.Session.Story.Styles.Colors, c => c.Id == "good");
        Assert.DoesNotContain(editor.Session.Story.Styles.Colors, c => c.Id == "bad");
        Assert.Single(editor.Chat[^1].Actions);
    }

    [Fact]
    public async Task A_failure_during_the_turn_applies_nothing()
    {
        var model = new ScriptedModel((_, round) => round == 0
            ? Calls(ScriptedModel.Call("add_slide", new { title = "Lost" }))
            : throw new HttpRequestException("The service is unavailable."));
        var editor = Editor(model);

        await editor.AskAsync("add");

        Assert.Equal(0, editor.Session.Version);
        Assert.Single(editor.Session.Story.Slides);
        Assert.True(editor.Chat[^1].Failed);
        Assert.Contains("Nothing was changed", editor.Chat[^1].Text);
        Assert.False(editor.AssistantBusy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changes_made_meanwhile_block_the_answer_only_when_they_touch_the_same_things(bool sameObject)
    {
        var release = new TaskCompletionSource();
        EditorController? editor = null;
        var target = "";
        var model = new ScriptedModel(async (_, round) =>
        {
            if (round > 0) return [new TextContent("Moved.")];
            await release.Task;
            return [ScriptedModel.Call("set_frames", new { changes = new[] { new { objectId = target, x = 5 } } })];
        });
        editor = Editor(model);
        editor.InsertText();
        target = editor.Selection.Single();
        editor.InsertShape("rect");
        var other = editor.Selection.Single();

        var asking = editor.AskAsync("move the text");
        Assert.True(editor.AssistantBusy);
        editor.Execute("user", new MoveObjects([sameObject ? target : other], 100, 0));
        release.SetResult();
        await asking;

        var x = editor.Slide.FindObject(target)!.Frame.X;
        if (sameObject)
        {
            Assert.NotEqual(5, x);
            Assert.True(editor.Chat[^1].Failed);
            Assert.Contains("changed while", editor.Chat[^1].Text);
        }
        else
        {
            Assert.Equal(5, x);
            Assert.False(editor.Chat[^1].Failed);
        }
    }

    [Fact]
    public async Task Stop_and_opening_another_document_apply_nothing()
    {
        var never = new TaskCompletionSource<AIContent[]>();
        var model = new ScriptedModel((_, _) => never.Task);
        var editor = Editor(model);

        var asking = editor.AskAsync("long task");
        editor.StopAssistant();
        await asking;
        Assert.Contains("Stopped", editor.Chat[^1].Text);

        asking = editor.AskAsync("another");
        editor.NewDocument();
        await asking;
        Assert.Empty(editor.Chat);
        Assert.False(editor.AssistantBusy);
        Assert.Equal(0, editor.Session.Version);
    }

    [Fact]
    public async Task Rounds_of_tool_calls_are_limited()
    {
        var model = new ScriptedModel((_, round) => round < 500
            ? Calls(ScriptedModel.Call("get_overview", new { }))
            : Say("never"));
        var editor = Editor(model);

        await editor.AskAsync("loop");

        Assert.InRange(model.Requests.Count, 2, AgentAssistant.MaxRounds + 2);
        Assert.False(editor.AssistantBusy);
    }

    [Fact]
    public async Task Rules_pages_content_and_pdf_are_reachable_from_the_chat()
    {
        var text = "";
        var slide = "";
        var model = new ScriptedModel((_, round) => round == 0
            ? Calls(
                ScriptedModel.Call("set_meaning", new { objectId = text, role = "title", tags = new[] { "intro" } }),
                ScriptedModel.Call("save_rule", new { instruction = "Titles top left", placements = new[] { new { Role = "title", X = 0.0, Y = 0.0 } }, ruleId = "r1" }),
                ScriptedModel.Call("apply_rules", new { ruleIds = new[] { "r1" } }),
                ScriptedModel.Call("set_slide_description_and_notes", new { slideId = slide, description = "A scene\n- first\n- second" }),
                ScriptedModel.Call("set_page_layout", new { format = "A5", orientation = "landscape", marginsMm = 5, mode = "grid", rows = 1, columns = 1 }),
                ScriptedModel.Call("place_slides_on_pages", new { slideIds = new[] { slide }, borderStyle = "panel" }),
                ScriptedModel.Call("offer_pdf_export", new { }),
                ScriptedModel.Call("offer_powerpoint_export", new { }))
            : Say("Ready."));
        var editor = Editor(model);
        editor.InsertText();
        text = editor.Selection.Single();
        slide = editor.Slide.Id;
        var version = editor.Session.Version;

        await editor.AskAsync("Prepara il PDF A5");

        Assert.DoesNotContain(model.Results, r => r.Contains("\"error\""));
        var story = editor.Session.Story;
        Assert.Equal((0d, 0d), (story.FindObject(text)!.Value.Object.Frame.X, story.FindObject(text)!.Value.Object.Frame.Y));
        Assert.Equal(Model.ListKind.Bullet, story.FindSlide(slide)!.Description!.Paragraphs[1].List);
        Assert.Equal("first", story.FindSlide(slide)!.Description!.Paragraphs[1].PlainText);
        Assert.Equal((PageFormat.A5, LayoutMode.Grid, 1), (story.Layout.Page.Format, story.Layout.Mode, story.Layout.Rows));
        Assert.True(story.Layout.Page.Size.Width > story.Layout.Page.Size.Height);
        Assert.Equal("panel", story.FindSlide(slide)!.Border!.Style);
        Assert.True(editor.Chat[^1].OfferPdf);
        Assert.True(editor.Chat[^1].OfferPowerPoint);
        Assert.Equal(version + 1, editor.Session.Version);
    }

    [Fact]
    public async Task Animations_and_scripts_are_edited_but_a_run_is_only_offered()
    {
        var box = "";
        var code = "";
        var slide = "";
        var model = new ScriptedModel((_, round) => round == 0
            ? Calls(
                ScriptedModel.Call("get_script_api", new { }),
                ScriptedModel.Call("set_slide_animations", new
                {
                    slideId = slide,
                    sequences = new[] { new { Trigger = "advance", Steps = new[] { new[] { new { ObjectId = box, Property = "opacity", From = 0.0, To = 1.0, DurationMs = 300.0 } } } } },
                }),
                ScriptedModel.Call("set_slide_transition", new { slideId = slide, durationMs = 400, staticState = "initial" }),
                ScriptedModel.Call("set_continuity", new { objectIds = new[] { box }, name = "hero" }),
                ScriptedModel.Call("put_script", new { scriptId = "grid", language = "csharp", source = "story.Title = \"x\";" }),
                ScriptedModel.Call("set_code_run_action", new { objectId = code, scriptId = "grid", outputObjectId = box }),
                ScriptedModel.Call("offer_script_run", new { id = "grid" }),
                ScriptedModel.Call("offer_script_run", new { id = box }),
                ScriptedModel.Call("get_slide", new { slideId = slide }))
            : Say("Ready to run."));
        var runner = new FakeRunner();
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()),
            assistant: new AssistantTurn(new AgentAssistant(model, "scripted"), [FontLibrary.Sans]), scripts: runner);
        editor.InsertText();
        box = editor.Selection.Single();
        editor.InsertCode();
        code = editor.Selection.Single();
        slide = editor.Slide.Id;
        var version = editor.Session.Version;

        await editor.AskAsync("Anima il testo e prepara uno script");

        // The only refusal is the offer to run something that cannot be run.
        Assert.Single(model.Results, r => r.Contains("\"error\""));
        Assert.Contains("story.AddSlide", model.Results[0]);
        Assert.Contains("hero", model.Results[^1]);
        var changed = editor.Slide;
        Assert.Equal(SequenceTrigger.Advance, changed.Timeline.Single().Trigger);
        Assert.Equal((400d, "initial", "hero"), (changed.Transition!.DurationMs, changed.StaticState, changed.FindObject(box)!.Continuity));
        Assert.Equal("grid", ((CodeObject)changed.FindObject(code)!).Run!.Script);
        Assert.Equal(version + 1, editor.Session.Version);
        Assert.Equal("grid", editor.Chat[^1].OfferRun);
        Assert.Empty(runner.Requests);

        await editor.RunProposed("grid");

        Assert.Empty(runner.Requests);
        Assert.NotNull(editor.PendingRun);
    }

    [Fact]
    public async Task Without_a_provider_nothing_is_sent_and_the_reason_is_given()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()),
            assistant: new AssistantTurn(FoundryAssistant.Create(new ConfigurationBuilder().Build()), []));

        await editor.AskAsync("hello");

        Assert.Empty(editor.Chat);
        Assert.Contains("AzureAIFoundry:ApiKey", editor.AssistantUnavailable);
        Assert.NotNull(new EditorController(new Workspace(TestData.NewTemporaryFolder())).AssistantUnavailable);
    }

    [Theory]
    [InlineData("https://res.services.ai.azure.com/api/projects/p1", "https://res.services.ai.azure.com/openai/v1/")]
    [InlineData("https://res.openai.azure.com/", "https://res.openai.azure.com/openai/v1/")]
    [InlineData("https://res.openai.azure.com/openai/v1", "https://res.openai.azure.com/openai/v1/")]
    public void Foundry_addresses_are_turned_into_the_model_interface(string configured, string expected) =>
        Assert.Equal(expected, FoundryAssistant.OpenAiEndpoint(new Uri(configured)).ToString());

    [Fact]
    public void A_configuration_is_accepted_only_over_https_and_never_shows_the_key()
    {
        IConfiguration With(string endpoint) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureAIFoundry:Endpoint"] = endpoint, ["AzureAIFoundry:ApiKey"] = "secret-value", ["AzureAIFoundry:ModelId"] = "model-x",
        }).Build();

        var good = FoundryAssistant.Create(With("https://res.services.ai.azure.com/api/projects/p"));
        var bad = FoundryAssistant.Create(With("http://res.services.ai.azure.com"));

        Assert.Null(good.Unavailable);
        Assert.Equal("model-x", good.Name);
        Assert.Contains("https", bad.Unavailable);
        Assert.DoesNotContain("secret-value", bad.Unavailable);
    }
}
