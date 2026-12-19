using System.Net;
using System.Text.Json;

using Heartwood.Features.Search.Setup;

using Microsoft.Extensions.AI;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's Ollama chat client against a fake Ollama server.</summary>
public sealed class OllamaChatClientTests
{
    // Bug: the model, a message or the answer's schema is not sent (so Ollama answers free text the Suite cannot read), the options are sent
    // under names Ollama ignores, thinking stays on (so a thinking model such as qwen3 spends the time and token limit on reasoning), or the
    // answer's text or a cut-off answer is lost.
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
        Assert.Equal(("llama3.2", false, false), (root.GetProperty("model").GetString(), root.GetProperty("stream").GetBoolean(), root.GetProperty("think").GetBoolean()));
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

    // Bug: the tools are not sent, or a tool call in Ollama's answer is read as empty text, so the function invoker never runs the search.
    [Fact]
    public async Task ATool_IsSent_AndAToolCallInTheAnswer_BecomesAFunctionCall()
    {
        var ollama = new FakeOllama(HttpStatusCode.OK,
            """{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"search_store","arguments":{"text":"bowl gouge"}}}]},"done_reason":"stop"}""");
        var tool = AIFunctionFactory.Create((string text) => text, "search_store", "Searches the store.");

        var response = await Client(ollama).GetResponseAsync([new ChatMessage(ChatRole.User, "a bowl gouge")], new ChatOptions { Tools = [tool] });

        using var request = JsonDocument.Parse(ollama.Body!);
        var sent = request.RootElement.GetProperty("tools")[0];
        Assert.Equal(("function", "search_store"), (sent.GetProperty("type").GetString(), sent.GetProperty("function").GetProperty("name").GetString()));
        Assert.Equal("string", sent.GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("text").GetProperty("type").GetString());
        var call = Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal(("search_store", "bowl gouge"), (call.Name, call.Arguments!["text"]?.ToString()));
        Assert.False(string.IsNullOrEmpty(call.CallId));
    }

    // Bug: a tool result is sent as an assistant or user message, or the call it answers is dropped, so Ollama never sees the search's hits.
    [Fact]
    public async Task AToolResult_IsSentAsAToolMessage_AfterTheCallItAnswers()
    {
        var ollama = new FakeOllama(HttpStatusCode.OK, """{"message":{"role":"assistant","content":"Found one."},"done_reason":"stop"}""");
        var call = new FunctionCallContent("call-1", "search_store", new Dictionary<string, object?> { ["text"] = "gouge" });

        await Client(ollama).GetResponseAsync([
            new ChatMessage(ChatRole.User, "a gouge"),
            new ChatMessage(ChatRole.Assistant, [call]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call-1", new { total = 1 })]),
        ]);

        using var request = JsonDocument.Parse(ollama.Body!);
        var messages = request.RootElement.GetProperty("messages");
        Assert.Equal("search_store", messages[1].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.Equal(("tool", "search_store"), (messages[2].GetProperty("role").GetString(), messages[2].GetProperty("tool_name").GetString()));
        Assert.Equal(1, JsonDocument.Parse(messages[2].GetProperty("content").GetString()!).RootElement.GetProperty("total").GetInt32());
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
