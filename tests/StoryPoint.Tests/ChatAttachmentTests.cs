using Microsoft.Extensions.AI;
using StoryKit.AI.AgentFramework;
using StoryPoint.AI;
using StoryPoint.Application;
using StoryPoint.Text;
using StoryPoint.UI;
using Xunit;

namespace StoryPoint.Tests;

public sealed class ChatAttachmentTests
{
    [Fact]
    public async Task Files_go_with_the_message_and_again_with_the_next_ones()
    {
        var model = new ScriptedModel((_, _) => Task.FromResult<AIContent[]>([new TextContent("Read.")]));
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()),
            assistant: new AssistantTurn(new AgentAssistant(model, "scripted"), [FontLibrary.Sans]));

        editor.AttachToChat("programme.zip", [1, 2, 3]);
        Assert.Empty(editor.Attached);
        editor.AttachToChat("notes.txt", "The talk is at noon."u8.ToArray());
        Assert.True(editor.CanAsk);

        await editor.AskAsync("");

        Assert.Empty(editor.Attached);
        Assert.Equal(["notes.txt"], editor.Chat[0].Files.Select(f => f.Name));
        string Sent() => string.Join('\n', model.Requests[^1][^1].Contents.OfType<TextContent>().Select(c => c.Text));
        Assert.Contains("The talk is at noon.", Sent());
        Assert.Contains("[Files with this message, in order: notes.txt]", Sent());

        await editor.AskAsync("And at what time?");

        Assert.Contains("The talk is at noon.", Sent());
        Assert.Empty(editor.Chat[2].Files);

        editor.ClearChat();
        await editor.AskAsync("Again");

        Assert.DoesNotContain("noon", Sent());
    }
}
