using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

namespace XperienceCommunity.Lucene.Suite.Ranking;

/// <summary>Matches exactly the given documents of one index reader and scores each with its given score.</summary>
internal sealed class FusedQuery : Query
{
    private readonly IndexReader reader;
    private readonly int[] docs;
    private readonly float[] scores;

    /// <summary>Creates the query.</summary>
    /// <param name="reader">The reader the document ids belong to; the query refuses to run on another.</param>
    /// <param name="scored">Top-level document ids and their scores; each id once.</param>
    public FusedQuery(IndexReader reader, IReadOnlyDictionary<int, float> scored)
    {
        this.reader = reader;
        docs = [.. scored.Keys.Order()];
        scores = [.. docs.Select(doc => scored[doc])];
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">When <paramref name="searcher"/> reads another index reader than the candidates came from.</exception>
    public override Weight CreateWeight(IndexSearcher searcher) => ReferenceEquals(searcher.IndexReader, reader)
        ? new FusedWeight(this)
        : throw new InvalidOperationException("The fused ranking runs only on the index reader its candidates came from.");

    /// <inheritdoc />
    public override void ExtractTerms(ISet<Term> terms)
    {
        // The query matches documents by id, not by terms.
    }

    /// <inheritdoc />
    public override string ToString(string field) => $"fused({docs.Length} documents)";

    /// <inheritdoc />
    public override bool Equals(object? obj) => ReferenceEquals(this, obj);

    /// <inheritdoc />
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <summary>The query's weight: the candidates' scores times the boost and the normalization of the enclosing query.</summary>
    /// <param name="query">The query.</param>
    private sealed class FusedWeight(FusedQuery query) : Weight
    {
        private float factor = 1;

        /// <inheritdoc />
        public override Query Query => query;

        /// <inheritdoc />
        public override float GetValueForNormalization() => query.Boost * query.Boost;

        /// <inheritdoc />
        public override void Normalize(float norm, float topLevelBoost) => factor = norm * topLevelBoost * query.Boost;

        /// <inheritdoc />
        public override Scorer GetScorer(AtomicReaderContext context, IBits? acceptDocs)
        {
            // The candidates of this segment are the sorted ids from its doc base up to the next segment's.
            int start = Lower(context.DocBase);
            int end = Lower(context.DocBase + context.AtomicReader.MaxDoc);
            return new FusedScorer(this, query.docs, query.scores, start, end, context.DocBase, acceptDocs, factor);
        }

        /// <inheritdoc />
        public override Explanation Explain(AtomicReaderContext context, int doc)
        {
            int index = Array.BinarySearch(query.docs, context.DocBase + doc);
            return index >= 0
                ? new Explanation(query.scores[index] * factor, "fused rank score of keyword and meaning rankings")
                : new Explanation(0, "not a keyword or meaning candidate");
        }

        /// <summary>The position of the first candidate id at or above <paramref name="doc"/>.</summary>
        /// <param name="doc">A top-level document id.</param>
        /// <returns>The index into the sorted candidate ids.</returns>
        private int Lower(int doc)
        {
            int index = Array.BinarySearch(query.docs, doc);
            return index >= 0 ? index : ~index;
        }
    }

    /// <summary>Iterates one segment's candidates in id order, skipping those <paramref name="acceptDocs"/> rejects.</summary>
    /// <param name="weight">The weight.</param>
    /// <param name="docs">All candidates' sorted top-level ids.</param>
    /// <param name="scores">The candidates' scores, in the same order.</param>
    /// <param name="start">Index of the segment's first candidate.</param>
    /// <param name="end">Index after the segment's last candidate.</param>
    /// <param name="docBase">The segment's first top-level id.</param>
    /// <param name="acceptDocs">Documents that may match, such as the live ones; null for all.</param>
    /// <param name="factor">The weight's normalization.</param>
    private sealed class FusedScorer(Weight weight, int[] docs, float[] scores, int start, int end, int docBase, IBits? acceptDocs, float factor) : Scorer(weight)
    {
        private int position = start - 1;
        private int doc = -1;

        /// <inheritdoc />
        public override int DocID => doc;

        /// <inheritdoc />
        public override int Freq => 1;

        /// <inheritdoc />
        public override float GetScore() => scores[position] * factor;

        /// <inheritdoc />
        public override int NextDoc()
        {
            while (++position < end)
            {
                int local = docs[position] - docBase;
                if (acceptDocs is null || acceptDocs.Get(local))
                {
                    return doc = local;
                }
            }

            return doc = NO_MORE_DOCS;
        }

        /// <inheritdoc />
        public override int Advance(int target)
        {
            while (doc < target && doc != NO_MORE_DOCS)
            {
                NextDoc();
            }

            return doc;
        }

        /// <inheritdoc />
        public override long GetCost() => end - start;
    }
}
