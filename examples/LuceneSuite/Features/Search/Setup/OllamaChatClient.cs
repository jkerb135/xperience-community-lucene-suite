using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.AI;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Answers chat requests with a model served by a local Ollama, through Ollama's <c>POST api/chat</c> endpoint without streaming. A JSON response
/// format with a schema becomes Ollama's <c>format</c> schema, plain JSON becomes <c>"json"</c>; temperature and the output token limit are passed on.
/// Messages are sent as role and text only: no images and no tool calls.
/// </summary>
/// <param name="http">A client whose base address is the Ollama server.</param>
/// <param name="model">The Ollama model name, such as <c>llama3.2</c>; <see cref="ChatOptions.ModelId"/> overrides it per request.</param>
public sealed class OllamaChatClient(HttpClient http, string model) : IChatClient
{
    // Ollama reads snake_case option names and rejects nothing it does not know, so unset values are left out.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>
    /// Sends the messages to Ollama in one request and returns its answer.
    /// Throws <see cref="HttpRequestException"/> when Ollama answers with an error status or cannot be reached, and
    /// <see cref="InvalidOperationException"/> when the answer holds no message.
    /// </summary>
    /// <param name="messages">The conversation.</param>
    /// <param name="options">The response format, temperature, output token limit and model, when set.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The assistant's message, with the model and why it stopped.</returns>
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest(
            options?.ModelId ?? model,
            [.. messages.Select(message => new Message(message.Role.Value, message.Text))],
            false,
            options?.ResponseFormat switch
            {
                ChatResponseFormatJson { Schema: { } schema } => schema,
                ChatResponseFormatJson => "json",
                _ => null,
            },
            options?.Temperature is null && options?.MaxOutputTokens is null ? null : new Options(options.Temperature, options.MaxOutputTokens));

        using var response = await http.PostAsJsonAsync("api/chat", request, Json, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ChatAnswer>(Json, cancellationToken);
        if (body?.Message is not { } message)
        {
            throw new InvalidOperationException("Ollama returned no message.");
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, message.Content))
        {
            ModelId = body.Model,
            FinishReason = body.DoneReason == "length" ? ChatFinishReason.Length : ChatFinishReason.Stop,
        };
    }

    /// <summary>Answers without streaming, as <see cref="GetResponseAsync"/> does, and yields the whole answer as its updates.</summary>
    /// <param name="messages">The conversation.</param>
    /// <param name="options">As for <see cref="GetResponseAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The answer's updates, available once it is complete.</returns>
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <summary>Returns null: the client offers no services.</summary>
    /// <param name="serviceType">The service type asked for.</param>
    /// <param name="serviceKey">The service key asked for.</param>
    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    /// <summary>Does nothing: the HTTP client belongs to the client factory.</summary>
    public void Dispose()
    {
    }

    /// <summary>The body of Ollama's chat request.</summary>
    /// <param name="Model">The model name.</param>
    /// <param name="Messages">The conversation.</param>
    /// <param name="Stream">Always false: the answer comes in one response.</param>
    /// <param name="Format">A JSON schema, <c>"json"</c>, or null for free text.</param>
    /// <param name="Options">Temperature and output token limit; null when neither is set.</param>
    private sealed record ChatRequest(string Model, Message[] Messages, bool Stream, object? Format, Options? Options);

    /// <summary>One message as Ollama reads it.</summary>
    /// <param name="Role"><c>system</c>, <c>user</c>, <c>assistant</c> or <c>tool</c>.</param>
    /// <param name="Content">The message text.</param>
    private sealed record Message(string Role, string Content);

    /// <summary>The model options the client passes on.</summary>
    /// <param name="Temperature">The sampling temperature.</param>
    /// <param name="NumPredict">Most tokens to generate.</param>
    private sealed record Options(float? Temperature, [property: JsonPropertyName("num_predict")] int? NumPredict);

    /// <summary>The part of Ollama's chat response the client reads.</summary>
    /// <param name="Model">The model that answered.</param>
    /// <param name="Message">The assistant's message.</param>
    /// <param name="DoneReason">Why the answer ended: <c>stop</c>, or <c>length</c> at the token limit.</param>
    private sealed record ChatAnswer(string? Model, Message? Message, [property: JsonPropertyName("done_reason")] string? DoneReason);
}
