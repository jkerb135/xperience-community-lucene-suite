using Heartwood.Features.Search.Setup;

using Microsoft.Extensions.AI;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's low-effort wrapper of its Claude chat client, against a fake inner client.</summary>
public sealed class LowEffortChatClientTests
{
    // Bug: the Suite's requests reach Claude at its default effort and time out, the answer format is dropped on the way, or the caller's
    // options object is changed for its next request.
    [Fact]
    public async Task RequestWithoutEffort_IsSentAtLowEffort_WithItsFormat_AndTheCallersOptionsUnchanged()
    {
        var inner = new FakeChatClient();
        var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };

        await new LowEffortChatClient(inner).GetResponseAsync([new ChatMessage(ChatRole.User, "lathe")], options);

        Assert.Equal(ReasoningEffort.Low, inner.Options?.Reasoning?.Effort);
        Assert.Same(ChatResponseFormat.Json, inner.Options?.ResponseFormat);
        Assert.Null(options.Reasoning);
    }

    // Bug: a request that asks for its own effort is overridden.
    [Fact]
    public async Task RequestWithEffort_KeepsIt()
    {
        var inner = new FakeChatClient();

        await new LowEffortChatClient(inner).GetResponseAsync([new ChatMessage(ChatRole.User, "lathe")],
            new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High } });

        Assert.Equal(ReasoningEffort.High, inner.Options?.Reasoning?.Effort);
    }

    /// <summary>Records the options of the last request and answers with an empty message.</summary>
    private sealed class FakeChatClient : IChatClient
    {
        /// <summary>The options of the last request.</summary>
        public ChatOptions? Options { get; private set; }

        /// <summary>Records the options and answers with an empty assistant message.</summary>
        /// <param name="messages">The conversation.</param>
        /// <param name="options">The options to record.</param>
        /// <param name="cancellationToken">Not used.</param>
        /// <returns>An empty assistant message.</returns>
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Options = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "")));
        }

        /// <summary>Not used by these tests.</summary>
        /// <param name="messages">The conversation.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">Not used.</param>
        /// <returns>Never returns.</returns>
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <summary>Returns no services.</summary>
        /// <param name="serviceType">The service type.</param>
        /// <param name="serviceKey">The service key.</param>
        /// <returns>Null.</returns>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <summary>Holds nothing to release.</summary>
        public void Dispose()
        {
        }
    }
}
