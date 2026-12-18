using System.Net;
using System.Text.Json;

using Heartwood.Features.Search.Setup;

using Microsoft.Extensions.AI;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's Ollama chat client against a fake Ollama server.</summary>
public sealed class OllamaChatClientTests
{
    // Bug: the model, a message or the answer's schema is not sent (so Ollama answers free text the Suite cannot read), the options are sent
    // under names Ollama ignores, or the answer's text or a cut-off answer is lost.
    [Fact]
    public async Task SendsTheModelMessagesSchemaAndOptions_AndReadsTheAnswer()
    {
        var ollama = new FakeOllama(HttpStatusCode.OK, """{"model":"llama3.2","message":{"role":"assistant","content":"{\"grade\": 2}"},"done":true,"done_reason":"length"}""");
        var schema = JsonSerializer.SerializeToElement(new { type = "object", properties = new { grade = new { type = "integer" } } });

        var response = await Client(ollama).GetResponseAsync(
            [new ChatMessage(ChatRole.System, "Grade it."), new ChatMessage(ChatRole.User, "lathe")],
            new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "grades"), Temperature = 0, MaxOutputTokens = 50 });

        using var request = JsonDocument.Parse(ollama.Body!);
        var root = request.RootElement;
        Assert.Equal("http://ollama.test/api/chat", ollama.Uri?.ToString());
        Assert.Equal(("llama3.2", false), (root.GetProperty("model").GetString(), root.GetProperty("stream").GetBoolean()));
        Assert.Equal(["system:Grade it.", "user:lathe"], root.GetProperty("messages").EnumerateArray().Select(m => $"{m.GetProperty("role").GetString()}:{m.GetProperty("content").GetString()}"));
        Assert.Equal("integer", root.GetProperty("format").GetProperty("properties").GetProperty("grade").GetProperty("type").GetString());
        Assert.Equal((0, 50), (root.GetProperty("options").GetProperty("temperature").GetDouble(), root.GetProperty("options").GetProperty("num_predict").GetInt32()));
        Assert.Equal(("{\"grade\": 2}", ChatFinishReason.Length), (response.Text, response.FinishReason));
    }

    // Bug: a plain JSON request gets a free-text answer, or a free-text request sends a format Ollama would enforce.
    [Theory]
    [InlineData(true, "json")]
    [InlineData(false, null)]
    public async Task PlainJsonBecomesJsonFormat_AndTextSendsNone(bool json, string? format)
    {
        var ollama = new FakeOllama(HttpStatusCode.OK, """{"message":{"role":"assistant","content":"ok"},"done_reason":"stop"}""");

        await Client(ollama).GetResponseAsync([new ChatMessage(ChatRole.User, "lathe")], json ? new ChatOptions { ResponseFormat = ChatResponseFormat.Json } : null);

        using var request = JsonDocument.Parse(ollama.Body!);
        Assert.Equal(format, request.RootElement.TryGetProperty("format", out var sent) ? sent.GetString() : null);
        Assert.False(request.RootElement.TryGetProperty("options", out _));
    }

    // Bug: an error answer is returned as an empty reply, so the Suite shows no filters or drafts instead of failing open and saying so.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error":"model \"llama3.2\" not found"}""")]
    [InlineData(HttpStatusCode.InternalServerError, """{"message":{"role":"assistant","content":"partial"}}""")]
    [InlineData(HttpStatusCode.OK, """{"done":true}""")]
    public async Task ErrorOrMissingMessage_Throws(HttpStatusCode status, string body)
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Client(new FakeOllama(status, body)).GetResponseAsync([new ChatMessage(ChatRole.User, "lathe")]));
    }

    // Bug: the Suite's timeout does not stop the HTTP call, so a slow model holds the search or review.
    [Fact]
    public async Task Cancellation_ReachesTheHttpCall()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var ollama = new FakeOllama(HttpStatusCode.OK, "{}", hang: true);

        var call = Client(ollama).GetResponseAsync([new ChatMessage(ChatRole.User, "lathe")], null, timeout.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>The client for llama3.2 over <paramref name="ollama"/>.</summary>
    private static OllamaChatClient Client(FakeOllama ollama) => new(new HttpClient(ollama) { BaseAddress = new Uri("http://ollama.test/") }, "llama3.2");

    /// <summary>
    /// Answers every request with <paramref name="status"/> and <paramref name="body"/>, keeping the request's address and body; with
    /// <paramref name="hang"/>, never answers until the request is canceled.
    /// </summary>
    private sealed class FakeOllama(HttpStatusCode status, string body, bool hang = false) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (hang)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            Uri = request.RequestUri;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
