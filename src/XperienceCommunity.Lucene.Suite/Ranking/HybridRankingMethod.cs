using Lucene.Net.Search;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

[assembly: RegisterRankingMethod<HybridRankingMethod>(
    HybridRankingMethod.Identifier,
    "{$lucenesuite.ranking.hybrid.name$}",
    Description = "{$lucenesuite.ranking.hybrid.description$}",
    IconName = "xp-light-bulb")]

namespace XperienceCommunity.Lucene.Suite.Ranking;

/// <summary>
/// Fuses the standard ranking with the documents whose stored embedding is closest to the search text's, by Reciprocal Rank Fusion. Without a query
/// embedding it ranks exactly like the standard ranking.
/// </summary>
/// <param name="options">The Suite's options; <see cref="SuiteSearchOptions.Semantic"/> sets the candidates, the similarity floor and k.</param>
internal sealed class HybridRankingMethod(IOptions<SuiteSearchOptions> options) : RankingMethod
{
    /// <summary>Identifier of the hybrid ranking.</summary>
    public const string Identifier = "LuceneSuite.Hybrid";

    /// <inheritdoc />
    public override bool UsesQueryEmbedding => true;

    /// <inheritdoc />
    /// <remarks>
    /// Matches the top keyword matches and the closest documents by meaning, and nothing else; each scores the sum of 1 / (k + rank) over the
    /// rankings it is in. Pins, hidden items, filters and access still apply to the result.
    /// </remarks>
    public override Query Rank(RankingContext context, CancellationToken cancellationToken)
    {
        if (context.QueryEmbedding is not { } embedding)
        {
            return context.DefaultQuery;
        }

        var semantic = options.Value.Semantic;
        var scored = new Dictionary<int, float>();
        void Add(int doc, int rank) => scored[doc] = scored.GetValueOrDefault(doc) + (float)(1 / (semantic.RrfK + rank));

        var lexical = new IndexSearcher(context.Reader).Search(context.DefaultQuery, semantic.LexicalCandidates).ScoreDocs;
        for (int i = 0; i < lexical.Length; i++)
        {
            Add(lexical[i].Doc, i + 1);
        }

        var nearest = SuiteVectors.Nearest(context.Reader, embedding.Span, context.EmbeddingModel, semantic.VectorCandidates, semantic.MinSimilarity, cancellationToken);
        for (int i = 0; i < nearest.Count; i++)
        {
            Add(nearest[i].Doc, i + 1);
        }

        return new FusedQuery(context.Reader, scored);
    }
}
