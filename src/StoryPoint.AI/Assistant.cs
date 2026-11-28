using Microsoft.Extensions.AI;

namespace StoryPoint.AI;

/// <summary>One message of the conversation. Tool calls are not kept between turns.</summary>
public sealed record ChatTurn(bool FromUser, string Text);

public sealed record AssistantReply(string Text, long InputTokens = 0, long OutputTokens = 0);

/// <summary>
/// A language model that can call tools. Implemented by an orchestration adapter; the tools and the document do not
/// know which framework or provider is behind it.
/// </summary>
public interface IAssistant
{
    /// <summary>Why it cannot be used; null when it can.</summary>
    string? Unavailable { get; }

    /// <summary>The model in use, for display.</summary>
    string Name { get; }

    /// <summary>Answers the last message of the conversation, calling tools as needed.</summary>
    Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        CancellationToken cancellationToken);
}

/// <summary>Used when no provider is configured: it explains what is missing.</summary>
public sealed class UnavailableAssistant(string reason) : IAssistant
{
    public string? Unavailable => reason;
    public string Name => "none";

    public Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        CancellationToken cancellationToken) => throw new InvalidOperationException(reason);
}
