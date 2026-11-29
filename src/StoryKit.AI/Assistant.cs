using System.Collections.Immutable;
using Microsoft.Extensions.AI;

namespace StoryKit.AI;

/// <summary>One message of the conversation. Tool calls are not kept between turns.</summary>
public sealed record ChatTurn(bool FromUser, string Text)
{
    /// <summary>Files sent with the message; see <see cref="Attachments"/>.</summary>
    public ImmutableArray<AIContent> Files { get; init; } = [];
}

public sealed record AssistantReply(string Text, long InputTokens = 0, long OutputTokens = 0);

/// <summary>Something that arrived while the model was still answering.</summary>
public abstract record ReplyEvent;

/// <summary>More words of the answer.</summary>
public sealed record ReplyText(string Added) : ReplyEvent;

/// <summary>The model is writing a request to a tool, which can take long when there is much to write.</summary>
/// <param name="Characters">How much of the request has arrived.</param>
public sealed record ReplyToolRequest(string Tool, int Characters) : ReplyEvent;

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
    /// <param name="events">Told what arrives while answering; it may be called from any thread.</param>
    Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken);
}

/// <summary>Used when no provider is configured: it explains what is missing.</summary>
public sealed class UnavailableAssistant(string reason) : IAssistant
{
    public string? Unavailable => reason;
    public string Name => "none";

    public Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken) => throw new InvalidOperationException(reason);
}
