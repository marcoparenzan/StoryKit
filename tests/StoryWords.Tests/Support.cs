using Microsoft.Extensions.AI;

namespace StoryWords.Tests;

internal static class Support
{
    public static string NewFolder()
    {
        var path = Path.Combine(Path.Combine(AppContext.BaseDirectory, "scratch", "storywords-tests"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static (IdeaController Ideas, FakeAssistant Model) Window(string? folder = null, DocumentLocks? locks = null)
    {
        var model = new FakeAssistant();
        return (new IdeaController(new IdeaFolder(folder ?? NewFolder()), new IdeaAssistant(model), locks), model);
    }
}

/// <summary>A model that records what it receives and answers what the test says.</summary>
internal sealed class FakeAssistant : IAssistant
{
    public sealed record Request(string Instructions, IReadOnlyList<ChatTurn> Conversation, IReadOnlyList<AITool> Tools);

    public List<Request> Requests { get; } = [];
    public string? Unavailable { get; set; }
    public string Name => "fake model";

    public Func<Request, Action<ReplyEvent>?, CancellationToken, Task<string>> Answer { get; set; } = (_, _, _) => Task.FromResult("An answer.");

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var request = new Request(instructions, conversation, tools);
        Requests.Add(request);
        return new AssistantReply(await Answer(request, events, cancellationToken), 10, 5);
    }

    /// <summary>Calls a tool as the model would.</summary>
    public static async Task<string> Call(Request request, string tool, object arguments, CancellationToken cancellationToken)
    {
        var values = new AIFunctionArguments();
        foreach (var property in arguments.GetType().GetProperties()) values[property.Name] = property.GetValue(arguments);
        var function = request.Tools.OfType<AIFunction>().Single(t => t.Name == tool);
        return (await function.InvokeAsync(values, cancellationToken))?.ToString() ?? "";
    }
}
