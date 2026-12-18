using Microsoft.Extensions.AI;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Passes chat requests to another client with low reasoning effort when the request sets none, so a hosted model that thinks by default
/// answers the Suite's short structured calls within their timeouts.
/// </summary>
/// <param name="inner">The client that answers.</param>
public sealed class LowEffortChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    /// <summary>Sends the request with low reasoning effort unless it sets its own, and returns the inner client's answer.</summary>
    /// <param name="messages">The conversation.</param>
    /// <param name="options">The request options; a copy gains the reasoning effort, the caller's object is left unchanged.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The inner client's answer.</returns>
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, WithLowEffort(options), cancellationToken);

    /// <summary>Streams the request with low reasoning effort unless it sets its own.</summary>
    /// <param name="messages">The conversation.</param>
    /// <param name="options">The request options; a copy gains the reasoning effort, the caller's object is left unchanged.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The inner client's answer, in parts.</returns>
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, WithLowEffort(options), cancellationToken);

    /// <summary>A copy of the options with low reasoning effort, or the options themselves when they already set a reasoning effort.</summary>
    /// <param name="options">The request options, or null.</param>
    /// <returns>The options to send.</returns>
    private static ChatOptions WithLowEffort(ChatOptions? options)
    {
        if (options?.Reasoning is not null)
        {
            return options;
        }

        var copy = options?.Clone() ?? new ChatOptions();
        copy.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low };
        return copy;
    }
}
