using Lucene.Net.Analysis;
using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Ranking;

[assembly: RegisterRankingMethod<StandardRankingMethod>(
    StandardRankingMethod.Identifier,
    "{$lucenesuite.ranking.standard.name$}",
    Description = "{$lucenesuite.ranking.standard.description$}",
    IconName = "xp-magnifier")]

namespace XperienceCommunity.Lucene.Suite.Ranking;

/// <summary>
/// A way of scoring an index's documents that an A/B test variant can search with instead of the standard ranking. Register it with
/// <see cref="RegisterRankingMethodAttribute{TMethod}"/>. An instance is created through dependency injection for each search, so constructor
/// dependencies are injected.
/// </summary>
public abstract class RankingMethod
{
    /// <summary>Creates a ranking method.</summary>
    protected RankingMethod()
    {
    }

    /// <summary>
    /// Whether the method ranks with the embedding of the search text (<see cref="RankingContext.QueryEmbedding"/>). Only then does the search ask the
    /// registered <c>IEmbeddingGenerator&lt;string, Embedding&lt;float&gt;&gt;</c> for it, with the text's email addresses and long numbers masked.
    /// Default false.
    /// </summary>
    public virtual bool UsesQueryEmbedding => false;

    /// <summary>
    /// Returns the query that scores the search. Pins, hidden items, filters and the access filter are applied to the returned query, so it
    /// changes scores but cannot show what they exclude. Keep it read-only and fast: it runs on every search of the variant.
    /// </summary>
    /// <param name="context">The search: its standard query, text, field weights, analyzer and index reader.</param>
    /// <param name="cancellationToken">Canceled when the visitor's request is aborted.</param>
    /// <returns>The scoring query; <see cref="RankingContext.DefaultQuery"/> to keep the standard ranking.</returns>
    /// <remarks>
    /// A method that throws, returns null or is no longer registered is replaced by the standard ranking for that search, which then does not count
    /// toward the variant's metrics; a warning is logged.
    /// </remarks>
    public abstract Query Rank(RankingContext context, CancellationToken cancellationToken);
}

/// <summary>The search a <see cref="RankingMethod"/> ranks.</summary>
public sealed class RankingContext
{
    /// <summary>Creates the context of one search.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="query">The visitor's text; empty for a browse search.</param>
    /// <param name="defaultQuery">The standard ranking's query.</param>
    /// <param name="fieldWeights">The searched fields and their weights, highest priority first.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <param name="reader">Reader of the searched index.</param>
    internal RankingContext(string indexName, string? query, Query defaultQuery, IReadOnlyList<KeyValuePair<string, float>> fieldWeights, Analyzer analyzer, IndexReader reader)
    {
        IndexName = indexName;
        Query = query ?? string.Empty;
        DefaultQuery = defaultQuery;
        FieldWeights = fieldWeights;
        Analyzer = analyzer;
        Reader = reader;
    }

    /// <summary>The searched index.</summary>
    public string IndexName { get; }

    /// <summary>The visitor's text as typed; empty for a browse search.</summary>
    public string Query { get; }

    /// <summary>
    /// The standard ranking's query: the text with its synonym and typo variants and the fired rules' boosts, with the variant's index settings.
    /// </summary>
    public Query DefaultQuery { get; }

    /// <summary>The fields searched and their weights for this search (the variant's when it changes them), highest priority first.</summary>
    public IReadOnlyList<KeyValuePair<string, float>> FieldWeights { get; }

    /// <summary>The index's analyzer, to analyze text the way the index was.</summary>
    public Analyzer Analyzer { get; }

    /// <summary>Reader of the searched index, for term statistics; do not dispose it.</summary>
    public IndexReader Reader { get; }

    /// <summary>
    /// The embedding of the search text, scaled to unit length, when the method <see cref="RankingMethod.UsesQueryEmbedding"/>. Null when it does
    /// not, no embedding generator is registered, the search has no text or is a type-ahead search, or generating the embedding failed or timed out.
    /// </summary>
    public ReadOnlyMemory<float>? QueryEmbedding { get; internal init; }

    /// <summary>The model id of the registered embedding generator; null when there is none or it reports none.</summary>
    internal string? EmbeddingModel { get; init; }
}

/// <summary>
/// Registers a ranking method under an identifier, the way rule conditions are registered. Put it on an assembly marked
/// <c>[assembly: AssemblyDiscoverable]</c>.
/// </summary>
/// <typeparam name="TMethod">The ranking method.</typeparam>
/// <param name="identifier">Unique, stable identifier stored in A/B test variants, for example <c>Acme.Semantic</c>; never change it once tests use it.</param>
/// <param name="displayName">Name shown to editors.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisterRankingMethodAttribute<TMethod>(string identifier, string displayName) : Attribute, IRankingMethodAttribute
    where TMethod : RankingMethod
{
    /// <summary>Unique identifier of the ranking method.</summary>
    public string Identifier { get; } = identifier;

    /// <summary>Name shown to editors.</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>Text that explains the ranking method to editors.</summary>
    public string? Description { get; set; }

    /// <summary>Name of the admin icon shown for the ranking method, for example a <c>Kentico.Xperience.Admin.Base.Icons</c> constant.</summary>
    public string? IconName { get; set; }

    /// <inheritdoc />
    Type IRankingMethodAttribute.Type => typeof(TMethod);
}

/// <summary>What the registry reads from a ranking method registration.</summary>
internal interface IRankingMethodAttribute
{
    /// <summary>The registered class.</summary>
    Type Type { get; }

    /// <summary>The identifier stored in variants.</summary>
    string Identifier { get; }

    /// <summary>Name shown to editors.</summary>
    string DisplayName { get; }

    /// <summary>Text shown to editors, or null.</summary>
    string? Description { get; }

    /// <summary>Admin icon name, or null.</summary>
    string? IconName { get; }
}

/// <summary>The standard ranking: the query the Suite builds, unchanged.</summary>
internal sealed class StandardRankingMethod : RankingMethod
{
    /// <summary>Identifier of the standard ranking.</summary>
    public const string Identifier = "LuceneSuite.Standard";

    /// <inheritdoc />
    public override Query Rank(RankingContext context, CancellationToken cancellationToken) => context.DefaultQuery;
}
