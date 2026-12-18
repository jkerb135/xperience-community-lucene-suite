using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Index;
using Lucene.Net.Queries.Mlt;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>Builds the scored query of a related-items search (<see cref="SuiteSearchRequest.RelatedTo"/>).</summary>
internal static class RelatedItems
{
    /// <summary>Most terms of each searched field that a related query built from the source's words holds.</summary>
    internal const int MaxQueryTerms = 25;

    /// <summary>
    /// The documents related to the item <paramref name="source"/>, scored by how related they are; every language version of the source is excluded.
    /// With a stored embedding on the source, its nearest documents by cosine similarity; without one, the documents sharing the most distinctive
    /// words of the source's stored searched fields (Lucene's MoreLikeThis), each field weighted by its boost.
    /// </summary>
    /// <param name="reader">The reader the search runs on.</param>
    /// <param name="source">The ItemGuid of the item to find related items for.</param>
    /// <param name="sourceFilter">
    /// The search's access, show-only and language restriction; the source is looked up through it, so a source the visitor may not see relates
    /// to nothing. Null for none.
    /// </param>
    /// <param name="fieldWeights">The index's searched fields and their boosts.</param>
    /// <param name="analyzer">The index analyzer, which splits stored field values into words.</param>
    /// <param name="semantic">The candidate count and similarity floor of the nearest documents.</param>
    /// <param name="model">The registered generator's model id; only embeddings stored with it are compared (see <see cref="SuiteVectors.Nearest"/>).</param>
    /// <param name="cancellationToken">Checked before the lookup, each field and each segment of the embedding scan.</param>
    /// <returns>The query; one that matches nothing when no visible document has the source's ItemGuid.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    internal static Query Query(IndexReader reader, Guid source, Query? sourceFilter, IReadOnlyList<KeyValuePair<string, float>> fieldWeights,
        Analyzer analyzer, SuiteSemanticOptions semantic, string? model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourceItem = new TermQuery(new Term(BaseDocumentProperties.ITEM_GUID, source.ToString()));
        var found = new IndexSearcher(reader).Search(SearchExecutor.Restricted(sourceItem, sourceFilter), 1).ScoreDocs;
        if (found.Length == 0)
        {
            // An empty Boolean query matches nothing, so an unknown and a hidden source answer alike.
            return new BooleanQuery();
        }

        int doc = found[0].Doc;
        var related = SuiteVectors.Of(reader, doc, model) is { } vector
            ? Nearest(reader, vector, semantic, model, cancellationToken)
            : SharedWords(reader, doc, fieldWeights, analyzer, cancellationToken);
        return new BooleanQuery
        {
            { related, Occur.MUST },
            { sourceItem, Occur.MUST_NOT },
        };
    }

    /// <summary>The documents nearest to <paramref name="vector"/>, scored by their cosine similarity.</summary>
    /// <param name="reader">The reader the search runs on.</param>
    /// <param name="vector">The source's unit embedding.</param>
    /// <param name="semantic">The candidate count and similarity floor.</param>
    /// <param name="model">The model id the compared embeddings were stored with.</param>
    /// <param name="cancellationToken">Checked before each segment.</param>
    private static Query Nearest(IndexReader reader, float[] vector, SuiteSemanticOptions semantic, string? model, CancellationToken cancellationToken)
    {
        // One more than the candidates: the source itself is the nearest and is excluded afterwards.
        var nearest = SuiteVectors.Nearest(reader, vector, model, semantic.VectorCandidates + 1, semantic.MinSimilarity, cancellationToken);
        return new FusedQuery(reader, nearest.ToDictionary(hit => hit.Doc, hit => hit.Similarity));
    }

    /// <summary>
    /// A MoreLikeThis query per searched field, from the stored values of <paramref name="doc"/>, boosted by the field's weight; a field that is
    /// not stored adds no words.
    /// </summary>
    /// <param name="reader">The reader the search runs on, whose document frequencies weigh the words.</param>
    /// <param name="doc">The source's document id.</param>
    /// <param name="fieldWeights">The searched fields and their boosts.</param>
    /// <param name="analyzer">Splits the stored values into words.</param>
    /// <param name="cancellationToken">Checked before each field.</param>
    private static Query SharedWords(IndexReader reader, int doc, IReadOnlyList<KeyValuePair<string, float>> fieldWeights, Analyzer analyzer,
        CancellationToken cancellationToken)
    {
        var moreLikeThis = new MoreLikeThis(reader) { Analyzer = analyzer, MinTermFreq = 1, MinDocFreq = 1, MaxQueryTerms = MaxQueryTerms };
        var any = new BooleanQuery();
        foreach (var (field, weight) in fieldWeights)
        {
            cancellationToken.ThrowIfCancellationRequested();
            moreLikeThis.FieldNames = [field];
            var words = moreLikeThis.Like(doc);
            words.Boost = weight;
            any.Add(words, Occur.SHOULD);
        }

        return any;
    }
}
