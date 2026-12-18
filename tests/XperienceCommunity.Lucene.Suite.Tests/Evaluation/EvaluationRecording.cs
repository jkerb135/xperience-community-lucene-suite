using System.Runtime.CompilerServices;
using System.Text.Json;

using Heartwood.Features.Search.Setup;

using Microsoft.Extensions.AI;

using Xunit.Abstractions;

using XperienceCommunity.Lucene.Suite.Semantic;

using static XperienceCommunity.Lucene.Suite.Tests.Evaluation.HeartwoodEvaluationSet;

namespace XperienceCommunity.Lucene.Suite.Tests.Evaluation;

/// <summary>
/// Records <c>heartwood-vectors.json</c> from a local Ollama running nomic-embed-text: indexes the corpus and searches every query with Hybrid,
/// keeping each text the Suite embeds with its vector. Run it after changing the corpus, the queries or what the Suite embeds.
/// </summary>
/// <param name="output">Receives the scores measured with the new vectors.</param>
public sealed class EvaluationRecording(ITestOutputHelper output)
{
    [RecordFact]
    public async Task RecordHeartwoodVectors()
    {
        using var http = new HttpClient { BaseAddress = new Uri(RecordFactAttribute.BaseUrl!), Timeout = TimeSpan.FromMinutes(5) };
        var recording = new RecordingEmbeddings(new OllamaEmbeddingGenerator(http, RecordFactAttribute.Model));
        var index = await BuildAsync(recording);
        double standard = await MeanNdcgAsync(index, Standard, recording);
        // Ollama answers slower than the visitor timeout while it loads the model; the recording waits for it.
        double hybrid = await MeanNdcgAsync(index, Hybrid, recording, options => options.QueryTimeout = TimeSpan.FromMinutes(5));

        Assert.Empty(recording.Failures);
        Assert.Equal(Corpus().Count, recording.Documents.Count);
        Assert.Equal(Queries().Count, recording.Queries.Count);
        var vectors = new RecordedVectors(RecordFactAttribute.Model, recording.Documents.Values.First().Length, recording.Documents, recording.Queries);
        await File.WriteAllTextAsync(Path.Combine(SourceFolder(), "heartwood-vectors.json"), JsonSerializer.Serialize(vectors, JsonSerializerOptions.Web) + "\n");
        output.WriteLine($"Recorded {vectors.Documents.Count} documents and {vectors.Queries.Count} queries. Mean NDCG@{Depth}: Standard {standard:F4}, Hybrid {hybrid:F4}");
    }

    /// <summary>The folder of this source file, where the set's files are kept.</summary>
    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>Passes every call to a real generator and keeps each text's vector by purpose; a failed call is kept in <see cref="Failures"/>.</summary>
    /// <param name="inner">The real generator.</param>
    private sealed class RecordingEmbeddings(IEmbeddingGenerator<string, Embedding<float>> inner) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Dictionary<string, float[]> Documents { get; } = [];

        public Dictionary<string, float[]> Queries { get; } = [];

        public List<Exception> Failures { get; } = [];

        /// <summary>Embeds <paramref name="values"/> with the real generator and records the vectors; rethrows and records a failure.</summary>
        public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            string[] texts = [.. values];
            try
            {
                var embeddings = await inner.GenerateAsync(texts, options, cancellationToken);
                var recorded = options?.AdditionalProperties?.GetValueOrDefault(SuiteEmbeddingPurpose.PropertyName) as string == SuiteEmbeddingPurpose.Query ? Queries : Documents;
                for (int i = 0; i < texts.Length; i++)
                {
                    recorded[texts[i]] = embeddings[i].Vector.ToArray();
                }

                return embeddings;
            }
            catch (Exception exception)
            {
                Failures.Add(exception);
                throw;
            }
        }

        /// <summary>Returns null: the generator offers no services.</summary>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <summary>Does nothing: the caller owns the real generator.</summary>
        public void Dispose()
        {
        }
    }
}

/// <summary>Runs only when LUCENESUITE_RECORD_OLLAMA names the Ollama server to record from, such as http://localhost:11434/.</summary>
public sealed class RecordFactAttribute : FactAttribute
{
    /// <summary>The model recorded from.</summary>
    internal const string Model = "nomic-embed-text";

    /// <summary>The Ollama server's address, or null when recording is off.</summary>
    internal static string? BaseUrl => Environment.GetEnvironmentVariable("LUCENESUITE_RECORD_OLLAMA");

    public RecordFactAttribute() => Skip = string.IsNullOrWhiteSpace(BaseUrl) ? "Set LUCENESUITE_RECORD_OLLAMA to an Ollama address to record the evaluation vectors." : null;
}
