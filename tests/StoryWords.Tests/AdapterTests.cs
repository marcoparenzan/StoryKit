using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using StoryKit.AI.AgentFramework;

namespace StoryWords.Tests;

/// <summary>The shared adapter between a request of an application and a chat client.</summary>
public class AdapterTests
{
    private sealed class Recording : IChatClient
    {
        public List<ChatMessage> Received { get; } = [];

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Received.AddRange(messages);
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Seen.");
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task Files_travel_with_their_message()
    {
        var client = new Recording();
        var assistant = new AgentAssistant(client, "model", "StoryWords");
        var picture = Attachments.Content("p.png", new byte[] { 1, 2 })!;

        var reply = await assistant.ReplyAsync("instructions",
            [new ChatTurn(true, "first"), new ChatTurn(false, "answer"), new ChatTurn(true, "look") { Files = [picture] }],
            [], null, TestContext.Current.CancellationToken);

        Assert.Equal("Seen.", reply.Text);
        var spoken = client.Received.Where(m => m.Role != ChatRole.System).ToList();
        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], spoken.Select(m => m.Role));
        Assert.Equal("first", spoken[0].Text);
        Assert.Collection(spoken[^1].Contents,
            words => Assert.Equal("look", Assert.IsType<TextContent>(words).Text),
            file => Assert.Same(picture, file));
    }
}
