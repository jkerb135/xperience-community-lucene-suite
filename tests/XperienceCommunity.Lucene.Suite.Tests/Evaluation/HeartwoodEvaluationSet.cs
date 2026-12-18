using System.Text.Json;

using Heartwood.Indexing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Facet;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests.Evaluation;

/// <summary>
/// The Heartwood evaluation set: the store's English product and article texts (<c>heartwood-corpus.json</c>), queries with graded relevance
/// judgments (<c>heartwood-queries.json</c>) and the recorded embeddings of both (<c>heartwood-vectors.json</c>). Scores a ranking method by its
/// mean NDCG@10 over the queries, searching an in-memory index of the corpus the way Heartwood's store search does.
/// </summary>
internal static class HeartwoodEvaluationSet
{
    /// <summary>The standard ranking method's identifier.</summary>
    internal const string Standard = "LuceneSuite.Standard";

    /// <summary>The Hybrid ranking method's identifier.</summary>
    internal const string Hybrid = "LuceneSuite.Hybrid";

    /// <summary>The number of top hits each query is scored on.</summary>
    internal const int Depth = 10;

    private const string IndexName = "heartwood-evaluation";

    /// <summary>The folder next to the test assembly that the set's files are copied to.</summary>
    internal static string OutputFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Evaluation");

    /// <summary>The corpus, read from <see cref="OutputFolder"/>.</summary>
    internal static IReadOnlyList<CorpusEntry> Corpus() => Read<List<CorpusEntry>>(OutputFolder, "heartwood-corpus.json");

    /// <summary>The queries with their judgments, read from <see cref="OutputFolder"/>.</summary>
    internal static IReadOnlyList<JudgedQuery> Queries() => Read<List<JudgedQuery>>(OutputFolder, "heartwood-queries.json");

    /// <summary>The recorded embeddings in <paramref name="folder"/>; throws <see cref="FileNotFoundException"/> when they were never recorded.</summary>
    /// <param name="folder">The folder holding <c>heartwood-vectors.json</c>.</param>
    internal static RecordedVectors Vectors(string folder) => Read<RecordedVectors>(folder, "heartwood-vectors.json");

    /// <summary>
    /// Indexes the corpus as Heartwood documents (title and body, both embedded) with <paramref name="embeddings"/> as the site's generator.
    /// </summary>
    /// <param name="embeddings">Embeds each document's text.</param>
    /// <returns>The index and the corpus id of each indexed ItemGuid.</returns>
    internal static async Task<EvaluationIndex> BuildAsync(IEmbeddingGenerator<string, Embedding<float>> embeddings)
    {
        var ids = Corpus().ToDictionary(_ => Guid.NewGuid());
        var writer = new SuiteDocumentWriter<HeartwoodDocument> { Embeddings = embeddings };
        var parts = await HybridSearchTests.IndexAsync(writer, ids.Select(pair => (
            new HeartwoodDocument { Title = pair.Value.Title, Body = pair.Value.Body },
            (IIndexEventItemModel)new IndexEventReusableItemModel(1, pair.Key, "en", "Heartwood.Evaluation", pair.Value.Id, false, 1, 1))));
        return new(parts, ids.ToDictionary(pair => pair.Key, pair => pair.Value.Id));
    }

    /// <summary>
    /// Searches every query in <paramref name="index"/> with <paramref name="method"/>, fields weighted as the Heartwood store search weighs
    /// them, and returns the mean NDCG@<see cref="Depth"/>.
    /// </summary>
    /// <param name="index">The indexed corpus.</param>
    /// <param name="method">The ranking method's identifier.</param>
    /// <param name="embeddings">Embeds each query, for methods that rank by meaning.</param>
    /// <param name="configure">Changes the semantic options, to compare settings.</param>
    internal static async Task<double> MeanNdcgAsync(
        EvaluationIndex index, string method, IEmbeddingGenerator<string, Embedding<float>> embeddings, Action<SuiteSemanticOptions>? configure = null)
    {
        var service = HybridSearchTests.Service(
            index.Parts,
            method,
            embeddings,
            configure: options =>
            {
                options.SearchFields[IndexName] = new() { [HeartwoodIndexingStrategy.TitleField] = 3f, [HeartwoodIndexingStrategy.BodyField] = 1f };
                configure?.Invoke(options.Semantic);
            },
            register: services => services.AddSingleton<EvaluationStrategy>(),
            luceneIndex: TestIndexes.Named(IndexName, typeof(EvaluationStrategy), HybridSearchTests.Analyzer));

        double total = 0;
        var queries = Queries();
        foreach (var query in queries)
        {
            var response = await service.SearchAsync(new SuiteSearchRequest { IndexName = IndexName, Query = query.Query, TrackAnalytics = false, PageSize = Depth });
            total += Ndcg([.. response.Hits.Select(hit => index.Ids[hit.ItemGuid!.Value])], query.Judgments);
        }

        return total / queries.Count;
    }

    /// <summary>
    /// The normalized discounted cumulative gain of <paramref name="ranked"/> at <see cref="Depth"/>: the gain 2^grade − 1 of each hit, discounted by
    /// log2 of its rank + 1, divided by the same sum for the judged ids in the best order. 1 is the ideal ranking, 0 finds nothing relevant.
    /// </summary>
    /// <param name="ranked">The ids of the hits, best first.</param>
    /// <param name="judgments">The grade of each relevant id; ids not listed are irrelevant.</param>
    internal static double Ndcg(IReadOnlyList<string> ranked, IReadOnlyDictionary<string, int> judgments)
    {
        double ideal = Dcg(judgments.Values.OrderDescending());
        return ideal == 0 ? 0 : Dcg(ranked.Select(id => judgments.GetValueOrDefault(id))) / ideal;
    }

    /// <summary>The discounted cumulative gain of the first <see cref="Depth"/> grades, in rank order.</summary>
    private static double Dcg(IEnumerable<int> grades) =>
        grades.Take(Depth).Select((grade, index) => (Math.Pow(2, grade) - 1) / Math.Log2(index + 2)).Sum();

    /// <summary>Reads <paramref name="file"/> in <paramref name="folder"/> as camel-cased JSON.</summary>
    private static T Read<T>(string folder, string file) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(folder, file)), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{file} is empty.");

    /// <summary>The index's strategy, which gives Heartwood documents' facet configuration.</summary>
    private sealed class EvaluationStrategy : DefaultLuceneIndexingStrategy
    {
        /// <inheritdoc/>
        public override FacetsConfig FacetsConfigFactory() => new SuiteDocumentWriter<HeartwoodDocument>().CreateFacetsConfig();
    }
}

/// <summary>One text of the corpus, as Heartwood's strategy writes its title and body.</summary>
/// <param name="Id">The product's SKU or the article's URL slug.</param>
/// <param name="Title">The product name or article title.</param>
/// <param name="Body">The product's brand, summary and description, or the article's summary and body.</param>
internal sealed record CorpusEntry(string Id, string Title, string Body);

/// <summary>A query with the grade of each relevant corpus id: 3 the answer, 2 closely relevant, 1 related.</summary>
/// <param name="Query">The search text.</param>
/// <param name="Judgments">The grade of each relevant id.</param>
internal sealed record JudgedQuery(string Query, Dictionary<string, int> Judgments);

/// <summary>Embeddings recorded from a model, by the exact text the Suite sent for a document or a query.</summary>
/// <param name="Model">The model that made them.</param>
/// <param name="Dimensions">The length of every vector.</param>
/// <param name="Documents">Vectors of document texts.</param>
/// <param name="Queries">Vectors of query texts.</param>
internal sealed record RecordedVectors(string Model, int Dimensions, Dictionary<string, float[]> Documents, Dictionary<string, float[]> Queries);

/// <summary>The indexed corpus and the corpus id of each ItemGuid.</summary>
/// <param name="Parts">The searcher and its drill-sideways counter.</param>
/// <param name="Ids">The corpus id of each indexed ItemGuid.</param>
internal sealed record EvaluationIndex(HybridSearchTests.IndexParts Parts, IReadOnlyDictionary<Guid, string> Ids);

/// <summary>
/// Replays recorded embeddings by exact text and purpose. A text that was not recorded is added to <see cref="Missing"/> and throws; the Suite
/// fails open on that, so a caller checks <see cref="Missing"/> to learn that the recording no longer matches the corpus, queries or writer.
/// </summary>
/// <param name="recorded">The recorded vectors.</param>
internal sealed class ReplayingEmbeddings(RecordedVectors recorded) : IEmbeddingGenerator<string, Embedding<float>>
{
    /// <summary>The purpose and text of every request that had no recorded vector.</summary>
    public List<string> Missing { get; } = [];

    /// <summary>Returns the recorded vector of each text; throws <see cref="KeyNotFoundException"/> when one was not recorded.</summary>
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        string? purpose = options?.AdditionalProperties?.GetValueOrDefault(SuiteEmbeddingPurpose.PropertyName) as string;
        var vectors = purpose == SuiteEmbeddingPurpose.Query ? recorded.Queries : recorded.Documents;
        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        foreach (string text in values)
        {
            if (!vectors.TryGetValue(text, out float[]? vector))
            {
                Missing.Add($"{purpose}: {text}");
                throw new KeyNotFoundException($"No {purpose} embedding was recorded for \"{text}\".");
            }

            embeddings.Add(new Embedding<float>(vector));
        }

        return Task.FromResult(embeddings);
    }

    /// <summary>Returns null: the generator offers no services.</summary>
    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    /// <summary>Does nothing.</summary>
    public void Dispose()
    {
    }
}
