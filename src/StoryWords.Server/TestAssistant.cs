using Microsoft.Extensions.AI;

namespace StoryWords.Server;

/// <summary>
/// Answers without any model, for the browser check: it says back what it received, slowly enough to be watched, and
/// proposes a sub-theme. Used only in development, when <c>StoryWords:TestAssistant</c> is true.
/// </summary>
internal sealed class TestAssistant : IAssistant
{
    public string? Unavailable => null;
    public string Name => "test assistant";

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var last = conversation[^1];
        var answer = tools.Count == 0
            ? "Test summary of the conversation."
            : $"Test answer to: {last.Text}\nMessages received: {conversation.Count}. Files received: {last.Files.Length}.";
        foreach (var word in answer.Split(' '))
        {
            events?.Invoke(new ReplyText(word + " "));
            await Task.Delay(40, cancellationToken);
        }
        if (tools.OfType<AIFunction>().FirstOrDefault(t => t.Name == "propose_subtheme") is { } propose)
            await propose.InvokeAsync(new AIFunctionArguments
            {
                ["title"] = "Proposed by the test", ["opening"] = "Develop what the test proposed.",
            }, cancellationToken);
        return new AssistantReply(answer, 100, 20);
    }
}
