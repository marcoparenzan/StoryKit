using Microsoft.Extensions.AI;

namespace StoryWords.Tests;

internal static class Support
{
    public static string NewFolder()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "scratch", "storywords-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static (WordsController Words, FakeAssistant Assistant) Window()
    {
        var assistant = new FakeAssistant();
        return (new WordsController(NewFolder(), new WordsAssistant(assistant), new DocumentLocks()), assistant);
    }
}

internal sealed class FakeAssistant : IAssistant
{
    public sealed record Request(string Instructions, IReadOnlyList<ChatTurn> Conversation, IReadOnlyList<AITool> Tools);

    public List<Request> Requests { get; } = [];
    public string? Unavailable { get; set; }
    public string Name => "fake assistant";
    public Func<Request, CancellationToken, Task<string>> Answer { get; set; } = (_, _) => Task.FromResult("An answer.");

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var request = new Request(instructions, conversation, tools);
        Requests.Add(request);
        return new AssistantReply(await Answer(request, cancellationToken));
    }

    public static async Task<string> Call(Request request, string tool, Dictionary<string, object?> values, CancellationToken cancellationToken)
    {
        var arguments = new AIFunctionArguments();
        foreach (var (name, value) in values) arguments[name] = value;
        return (await request.Tools.OfType<AIFunction>().Single(t => t.Name == tool).InvokeAsync(arguments, cancellationToken))?.ToString() ?? "";
    }
}
