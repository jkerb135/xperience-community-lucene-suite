using System.Net;
using System.Text.Json;

using Heartwood.Features.Search.Setup;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's Ollama embedding generator against a fake Ollama server.</summary>
public sealed class OllamaEmbeddingGeneratorTests
{
    // Bug: the model is not sent, a document is embedded as a query (or with no prefix), or vectors come back in another order than the texts.
    [Theory]
    [InlineData(SuiteEmbeddingPurpose.Document, "search_document: ")]
    [InlineData(SuiteEmbeddingPurpose.Query, "search_query: ")]
    [InlineData(null, "")]
    public async Task SendsTheModelAndPrefixedTexts_AndReturnsTheVectorsInOrder(string? purpose, string prefix)
    {
        var ollama = new FakeOllama(HttpStatusCode.OK, """{"model":"nomic-embed-text","embeddings":[[1,0],[0,1]]}""");
        var options = purpose is null ? null : new EmbeddingGenerationOptions { AdditionalProperties = new() { [SuiteEmbeddingPurpose.PropertyName] = purpose } };

        var embeddings = await Generator(ollama).GenerateAsync(["lathe", "gouge"], options);

        using var request = JsonDocument.Parse(ollama.Body!);
        Assert.Equal("http://ollama.test/api/embed", ollama.Uri?.ToString());
        Assert.Equal("nomic-embed-text", request.RootElement.GetProperty("model").GetString());
        Assert.Equal([prefix + "lathe", prefix + "gouge"], request.RootElement.GetProperty("input").EnumerateArray().Select(text => text.GetString()));
        Assert.Equal([[1f, 0f], [0f, 1f]], embeddings.Select(embedding => embedding.Vector.ToArray()));
    }

    // Bug: an error answer or a short answer is returned as no embedding or a wrong one, instead of failing so the Suite indexes without it.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error":"model \"nomic-embed-text\" not found"}""")]
    [InlineData(HttpStatusCode.OK, """{"embeddings":[[1,0]]}""")]
    public async Task ErrorOrMissingVectors_Throws(HttpStatusCode status, string body)
    {
        var generator = Generator(new FakeOllama(status, body));

        await Assert.ThrowsAnyAsync<Exception>(() => generator.GenerateAsync(["lathe", "gouge"]));
    }

    // Bug: the generator reports no model, so embeddings of a model the site switched away from are compared with the new model's.
    [Fact]
    public void Metadata_NamesTheModel()
    {
        var generator = Generator(new FakeOllama(HttpStatusCode.OK, "{}"));

        Assert.Equal("nomic-embed-text", generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId);
    }

    /// <summary>The generator for nomic-embed-text over <paramref name="ollama"/>.</summary>
    private static OllamaEmbeddingGenerator Generator(FakeOllama ollama) =>
        new(new HttpClient(ollama) { BaseAddress = new Uri("http://ollama.test/") }, "nomic-embed-text");

    /// <summary>Answers every request with <paramref name="status"/> and <paramref name="body"/>, keeping the request's address and body.</summary>
    private sealed class FakeOllama(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
