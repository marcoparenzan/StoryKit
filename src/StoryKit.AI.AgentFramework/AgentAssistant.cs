using System.ClientModel;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;
using OpenAI.Responses;

namespace StoryKit.AI.AgentFramework;

/// <summary>The conversation is run by Microsoft Agent Framework over any chat client.</summary>
public sealed class AgentAssistant : IAssistant
{
    /// <summary>How many times the model may come back after calling tools within one turn.</summary>
    public const int MaxRounds = 30;

    private readonly IChatClient client;
    private readonly string agentName;

    /// <param name="name">The model, for display.</param>
    /// <param name="agentName">What the assistant of the application is called.</param>
    public AgentAssistant(IChatClient client, string name, string agentName = "Assistant")
    {
        this.agentName = agentName;
        // Tools run one at a time: they share the draft of the turn.
        this.client = client.AsBuilder()
            .UseFunctionInvocation(configure: f =>
            {
                f.MaximumIterationsPerRequest = MaxRounds;
                f.AllowConcurrentInvocation = false;
            })
            .Build();
        Name = name;
    }

    public string? Unavailable => null;
    public string Name { get; }

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var agent = new ChatClientAgent(client, instructions: instructions, name: agentName, tools: [.. tools]);
        var messages = conversation.Select(Message).ToList();
        // Streamed, so that the person sees something while the model writes.
        var updates = new List<AgentResponseUpdate>();
        var requests = new ToolRequests();
        await foreach (var update in agent.RunStreamingAsync(messages, cancellationToken: cancellationToken))
        {
            updates.Add(update);
            if (events is null) continue;
            if (update.Text is { Length: > 0 } words) events(new ReplyText(words));
            if (requests.Read(update) is { } writing) events(writing);
        }
        var response = updates.ToAgentResponse();
        return new AssistantReply(response.Text, response.Usage?.InputTokenCount ?? 0, response.Usage?.OutputTokenCount ?? 0);
    }

    private static ChatMessage Message(ChatTurn turn)
    {
        var role = turn.FromUser ? ChatRole.User : ChatRole.Assistant;
        return turn.Files.IsEmpty ? new ChatMessage(role, turn.Text) : new ChatMessage(role, [new TextContent(turn.Text), .. turn.Files]);
    }

    /// <summary>
    /// Follows the requests to tools while they are written. Only the Responses interface tells about them before they
    /// are complete; with any other, nothing is reported.
    /// </summary>
    private sealed class ToolRequests
    {
        private readonly Dictionary<string, (string Tool, int Characters)> written = new(StringComparer.Ordinal);

        public ReplyToolRequest? Read(AgentResponseUpdate update)
        {
            var raw = (update.RawRepresentation as ChatResponseUpdate)?.RawRepresentation;
#pragma warning disable OPENAI001
            switch (raw)
            {
                case StreamingResponseOutputItemAddedUpdate { Item: FunctionCallResponseItem call }:
                    written[call.Id] = (call.FunctionName, 0);
                    return new ReplyToolRequest(call.FunctionName, 0);
                case StreamingResponseFunctionCallArgumentsDeltaUpdate more when written.TryGetValue(more.ItemId, out var so):
                    var now = (so.Tool, so.Characters + Encoding.UTF8.GetCharCount(more.Delta.ToMemory().Span));
                    written[more.ItemId] = now;
                    return new ReplyToolRequest(now.Tool, now.Item2);
                default:
                    return null;
            }
#pragma warning restore OPENAI001
        }
    }
}

/// <summary>
/// Models deployed on Azure AI Foundry, through its OpenAI-compatible interface. Settings, all outside the document
/// and the repository: <c>AzureAIFoundry:Endpoint</c>, <c>AzureAIFoundry:ApiKey</c>, <c>AzureAIFoundry:ModelId</c>
/// and optionally <c>AzureAIFoundry:Api</c> ("responses", the default, or "chat").
/// </summary>
public static class FoundryAssistant
{
    public const string Section = "AzureAIFoundry";

    public static IAssistant Create(IConfiguration configuration, string agentName = "Assistant")
    {
        var settings = configuration.GetSection(Section);
        var (endpoint, key, model) = (settings["Endpoint"], settings["ApiKey"], settings["ModelId"]);
        var missing = new[] { ("Endpoint", endpoint), ("ApiKey", key), ("ModelId", model) }
            .Where(s => string.IsNullOrWhiteSpace(s.Item2)).Select(s => $"{Section}:{s.Item1}").ToList();
        if (missing.Count > 0)
            return new UnavailableAssistant($"The assistant is not configured. Missing: {string.Join(", ", missing)}. See USAGE.md.");
        if (!Uri.TryCreate(endpoint!.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return new UnavailableAssistant($"{Section}:Endpoint must be an https address.");

        var openAi = new OpenAIClient(new ApiKeyCredential(key!),
            new OpenAIClientOptions { Endpoint = OpenAiEndpoint(uri), NetworkTimeout = TimeSpan.FromMinutes(5) });
        // Recent GPT deployments accept tools only on the Responses interface.
#pragma warning disable OPENAI001
        var chat = string.Equals(settings["Api"], "chat", StringComparison.OrdinalIgnoreCase)
            ? openAi.GetChatClient(model).AsIChatClient()
            : openAi.GetResponsesClient().AsIChatClient(model);
#pragma warning restore OPENAI001
        return new AgentAssistant(chat, model!, agentName);
    }

    /// <summary>
    /// A project address (…/api/projects/name) has no model routes under it: they are on the resource, at /openai/v1/.
    /// </summary>
    public static Uri OpenAiEndpoint(Uri uri)
    {
        if (uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith("/api/projects/", StringComparison.OrdinalIgnoreCase))
            return new Uri($"{uri.Scheme}://{uri.Authority}/openai/v1/");
        var address = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (!address.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase)) address += "/openai/v1";
        return new Uri(address + "/");
    }
}
