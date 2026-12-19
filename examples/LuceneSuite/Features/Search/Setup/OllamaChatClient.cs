using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.AI;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Answers chat requests with a model served by a local Ollama, through Ollama's <c>POST api/chat</c> endpoint without streaming. A JSON response
/// format with a schema becomes Ollama's <c>format</c> schema, plain JSON becomes <c>"json"</c>; temperature and the output token limit are passed on.
/// Function tools are sent as Ollama <c>tools</c>, the model's <c>tool_calls</c> come back as <see cref="FunctionCallContent"/>, and function results
/// are sent back as <c>tool</c> messages. Other messages are sent as role and text only: no images. Thinking is always off.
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
    /// <param name="options">The response format, temperature, output token limit, model and function tools, when set.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The assistant's message, with its text and any function calls, the model and why it stopped.</returns>
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var tools = options?.Tools?.OfType<AIFunctionDeclaration>().Select(tool => new Tool("function", new ToolFunction(tool.Name, tool.Description, tool.JsonSchema))).ToArray();
        var request = new ChatRequest(
            options?.ModelId ?? model,
            [.. ToOllama(messages)],
            false,
            false,
            options?.ResponseFormat switch
            {
                ChatResponseFormatJson { Schema: { } schema } => schema,
                ChatResponseFormatJson => "json",
                _ => null,
            },
            options?.Temperature is null && options?.MaxOutputTokens is null ? null : new Options(options.Temperature, options.MaxOutputTokens),
            tools is { Length: > 0 } ? tools : null);

        using var response = await http.PostAsJsonAsync("api/chat", request, Json, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ChatAnswer>(Json, cancellationToken);
        if (body?.Message is not { } message)
        {
            throw new InvalidOperationException("Ollama returned no message.");
        }

        if (message.ToolCalls is not { Length: > 0 } calls)
        {
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, message.Content))
            {
                ModelId = body.Model,
                FinishReason = body.DoneReason == "length" ? ChatFinishReason.Length : ChatFinishReason.Stop,
            };
        }

        // Older Ollama versions send no call id; the function invoker pairs each result with its call by id, so one is made up.
        List<AIContent> contents = [.. calls.Select(call => new FunctionCallContent(call.Id ?? Guid.NewGuid().ToString("N"), call.Function.Name, call.Function.Arguments))];
        if (!string.IsNullOrEmpty(message.Content))
        {
            contents.Insert(0, new TextContent(message.Content));
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents)) { ModelId = body.Model, FinishReason = ChatFinishReason.ToolCalls };
    }

    /// <summary>
    /// The conversation as Ollama reads it: each function result becomes a <c>tool</c> message named after its call, an assistant message keeps
    /// its function calls as <c>tool_calls</c>, and every other message is its role and text.
    /// </summary>
    /// <param name="messages">The conversation.</param>
    /// <returns>Ollama's messages, in order.</returns>
    private static IEnumerable<Message> ToOllama(IEnumerable<ChatMessage> messages)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            var calls = message.Contents.OfType<FunctionCallContent>().ToArray();
            foreach (var call in calls)
            {
                names[call.CallId] = call.Name;
            }

            var results = message.Contents.OfType<FunctionResultContent>().ToArray();
            if (results.Length > 0)
            {
                foreach (var result in results)
                {
                    string content = result.Result as string ?? JsonSerializer.Serialize(result.Result, AIJsonUtilities.DefaultOptions);
                    yield return new Message("tool", content, ToolName: names.GetValueOrDefault(result.CallId));
                }

                continue;
            }

            yield return new Message(message.Role.Value, message.Text,
                calls.Length > 0 ? [.. calls.Select(call => new ToolCall(call.CallId, new ToolCallFunction(call.Name, call.Arguments)))] : null);
        }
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
    /// <param name="Think">
    /// Always false: the chat features want the answer, not reasoning text, and thinking makes a local model much slower. Ollama accepts it for
    /// models that do not think too.
    /// </param>
    /// <param name="Format">A JSON schema, <c>"json"</c>, or null for free text.</param>
    /// <param name="Options">Temperature and output token limit; null when neither is set.</param>
    /// <param name="Tools">The functions the model may call; null when there are none.</param>
    private sealed record ChatRequest(string Model, Message[] Messages, bool Stream, bool Think, object? Format, Options? Options, Tool[]? Tools);

    /// <summary>One message as Ollama reads and writes it.</summary>
    /// <param name="Role"><c>system</c>, <c>user</c>, <c>assistant</c> or <c>tool</c>.</param>
    /// <param name="Content">The message text, or a function's result in a <c>tool</c> message.</param>
    /// <param name="ToolCalls">The functions an assistant message calls; null for none.</param>
    /// <param name="ToolName">The function whose result a <c>tool</c> message holds; null for other messages.</param>
    private sealed record Message(string Role, string Content, [property: JsonPropertyName("tool_calls")] ToolCall[]? ToolCalls = null,
        [property: JsonPropertyName("tool_name")] string? ToolName = null);

    /// <summary>One function call of an assistant message.</summary>
    /// <param name="Id">The call's id; null from Ollama versions that send none.</param>
    /// <param name="Function">The function and its arguments.</param>
    private sealed record ToolCall(string? Id, ToolCallFunction Function);

    /// <summary>The function a call names, with its arguments as a JSON object.</summary>
    /// <param name="Name">The function's name.</param>
    /// <param name="Arguments">The arguments by parameter name; null for none.</param>
    private sealed record ToolCallFunction(string Name, IDictionary<string, object?>? Arguments);

    /// <summary>A function tool as Ollama reads it.</summary>
    /// <param name="Type">Always <c>function</c>.</param>
    /// <param name="Function">The function's name, description and parameter schema.</param>
    private sealed record Tool(string Type, ToolFunction Function);

    /// <summary>A function the model may call.</summary>
    /// <param name="Name">The function's name.</param>
    /// <param name="Description">What the function does, for the model.</param>
    /// <param name="Parameters">The JSON schema of its arguments.</param>
    private sealed record ToolFunction(string Name, string Description, JsonElement Parameters);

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
