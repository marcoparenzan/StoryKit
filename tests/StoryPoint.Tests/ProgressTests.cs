using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpenAI.Responses;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Text;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>What the person sees while the assistant works.</summary>
public class ProgressTests
{
    /// <summary>A model that sends the given pieces and then waits until it is told to finish.</summary>
    private sealed class Streaming(params ChatResponseUpdate[] pieces) : IChatClient
    {
        public TaskCompletionSource Finish { get; } = new();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var piece in pieces) yield return piece;
            await Finish.Task.WaitAsync(cancellationToken);
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static EditorController Editor(IChatClient model) => new(new Workspace(TestData.NewTemporaryFolder()),
        assistant: new AssistantTurn(new AgentAssistant(model, "scripted"), [FontLibrary.Sans]));

    private static ChatResponseUpdate Words(string text) => new(ChatRole.Assistant, text);

    [Fact]
    public async Task The_answer_is_seen_while_it_is_written()
    {
        var model = new Streaming(Words("Hel"), Words("lo"));
        var editor = Editor(model);
        var told = 0;
        editor.Progressed += () => told++;

        var asking = editor.AskAsync("Say hello");

        Assert.Equal("Hello", editor.AssistantDraftText);
        Assert.Equal("Writing the answer", editor.AssistantActivity);
        Assert.True(editor.AssistantElapsed > TimeSpan.Zero);
        Assert.True(told >= 1);
        model.Finish.SetResult();
        await asking;
        Assert.Equal("Hello", editor.Chat[^1].Text);
        Assert.Equal(("", TimeSpan.Zero), (editor.AssistantDraftText, editor.AssistantElapsed));
    }

    [Fact]
    public async Task The_things_done_are_listed_while_the_model_goes_on()
    {
        var wait = new TaskCompletionSource<AIContent[]>();
        var model = new ScriptedModel((_, round) => round == 0
            ? Task.FromResult<AIContent[]>([ScriptedModel.Call("add_slide", new { title = "One" }), ScriptedModel.Call("add_slide", new { title = "Two" })])
            : wait.Task);
        var editor = Editor(model);

        var asking = editor.AskAsync("Add two slides");

        Assert.Equal(["Add slide 'One'", "Add slide 'Two'"], editor.AssistantSteps);
        Assert.Equal("Thinking", editor.AssistantActivity);
        Assert.Equal(1, editor.SlideCount);
        wait.SetResult([new TextContent("Done.")]);
        await asking;
        Assert.Empty(editor.AssistantSteps);
        Assert.Equal(3, editor.SlideCount);
    }

    /// <summary>The pieces the Responses interface sends while the model writes a request to a tool.</summary>
#pragma warning disable OPENAI001
    private static ChatResponseUpdate Raw(string json) => new()
    {
        Role = ChatRole.Assistant,
        RawRepresentation = ModelReaderWriter.Read<StreamingResponseUpdate>(BinaryData.FromString(json)),
    };
#pragma warning restore OPENAI001

    [Fact]
    public async Task A_long_request_to_a_tool_shows_how_much_has_been_written()
    {
        var model = new Streaming(
            Raw("""{"type":"response.output_item.added","sequence_number":1,"output_index":0,"item":{"type":"function_call","id":"item1","call_id":"call1","name":"request_pictures","arguments":"","status":"in_progress"}}"""),
            Raw("""{"type":"response.function_call_arguments.delta","sequence_number":2,"item_id":"item1","output_index":0,"delta":"{\"pictures\""}"""));
        var editor = Editor(model);

        var asking = editor.AskAsync("Draw the story");
        // The second piece may have come too soon after the first to be shown: it is in the state all the same.
        Assert.Equal("Writing the picture descriptions (11 characters)", editor.AssistantActivity);
        editor.StopAssistant();
        await asking;

        Assert.Null(editor.AssistantActivity);
    }
}
