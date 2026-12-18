using System.Net.Http.Json;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Embeds text with a model served by a local Ollama, through Ollama's <c>POST api/embed</c> endpoint. Each text gets nomic-embed-text's task
/// prefix, <c>search_document: </c> or <c>search_query: </c>, from the purpose the Lucene Suite sends; text without a purpose is sent as it is.
/// </summary>
/// <param name="http">A client whose base address is the Ollama server.</param>
/// <param name="model">The Ollama model name, such as <c>nomic-embed-text</c>.</param>
public sealed class OllamaEmbeddingGenerator(HttpClient http, string model) : IEmbeddingGenerator<string, Embedding<float>>
{
    /// <summary>
    /// Sends every text to Ollama in one request and returns their embeddings in the same order.
    /// Throws <see cref="HttpRequestException"/> when Ollama answers with an error status or cannot be reached, and
    /// <see cref="InvalidOperationException"/> when it returns a different number of embeddings than texts.
    /// </summary>
    /// <param name="values">The texts to embed.</param>
    /// <param name="options">Options carrying the Suite's purpose under <see cref="SuiteEmbeddingPurpose.PropertyName"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>One embedding per text.</returns>
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        string prefix = options?.AdditionalProperties?.GetValueOrDefault(SuiteEmbeddingPurpose.PropertyName) switch
        {
            SuiteEmbeddingPurpose.Document => "search_document: ",
            SuiteEmbeddingPurpose.Query => "search_query: ",
            _ => string.Empty,
        };
        string[] input = [.. values.Select(value => prefix + value)];

        using var response = await http.PostAsJsonAsync("api/embed", new EmbedRequest(model, input), cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken);
        if (body?.Embeddings is not { } embeddings || embeddings.Length != input.Length)
        {
            throw new InvalidOperationException($"Ollama returned {body?.Embeddings?.Length ?? 0} embeddings for {input.Length} texts.");
        }

        return [.. embeddings.Select(vector => new Embedding<float>(vector))];
    }

    /// <summary>
    /// Returns the generator's metadata, naming the Ollama model, when <paramref name="serviceType"/> is <see cref="EmbeddingGeneratorMetadata"/>;
    /// the Suite stores the model with each embedding, so a change of model is never mixed with embeddings of the old one. Null for anything else.
    /// </summary>
    /// <param name="serviceType">The service type asked for.</param>
    /// <param name="serviceKey">The service key asked for.</param>
    /// <returns>The metadata, or null.</returns>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata) ? new EmbeddingGeneratorMetadata("ollama", http.BaseAddress, model) : null;

    /// <summary>Does nothing: the HTTP client belongs to the client factory.</summary>
    public void Dispose()
    {
    }

    /// <summary>The body of Ollama's embed request (camel-cased by the web JSON defaults).</summary>
    /// <param name="Model">The model name.</param>
    /// <param name="Input">The texts to embed.</param>
    private sealed record EmbedRequest(string Model, string[] Input);

    /// <summary>The part of Ollama's embed response the generator reads.</summary>
    /// <param name="Embeddings">One vector per input text, in input order.</param>
    private sealed record EmbedResponse(float[][]? Embeddings);
}
