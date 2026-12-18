using System.Runtime.CompilerServices;

using Lucene.Net.Documents;
using Lucene.Net.Index;

namespace XperienceCommunity.Lucene.Suite.Semantic;

/// <summary>Reads the stored embeddings of an index and finds the documents closest to a query embedding.</summary>
internal static class SuiteVectors
{
    // Decoded once per segment and dropped with it: a segment's stored fields never change, and deletes are applied from its live docs on each scan.
    private static readonly ConditionalWeakTable<object, Segment> Segments = new();

    /// <summary>
    /// The documents of <paramref name="reader"/> whose stored embedding is closest to <paramref name="query"/>, by cosine similarity. Deleted
    /// documents, documents without an embedding and embeddings of another model or length (from a model used before the index was rebuilt)
    /// are skipped.
    /// </summary>
    /// <param name="reader">The index reader.</param>
    /// <param name="query">The query embedding, of unit length.</param>
    /// <param name="model">
    /// The current generator's model id; only embeddings stored with the same id are compared, and with null only those stored without one.
    /// </param>
    /// <param name="top">Most documents returned.</param>
    /// <param name="minSimilarity">Lowest similarity of a returned document.</param>
    /// <param name="cancellationToken">Checked before each segment.</param>
    /// <returns>Top-level document ids with their similarity, closest first.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public static IReadOnlyList<(int Doc, float Similarity)> Nearest(
        IndexReader reader, ReadOnlySpan<float> query, string? model, int top, double minSimilarity, CancellationToken cancellationToken)
    {
        // A min-heap of the best so far: its root is the weakest kept document, replaced when a closer one comes.
        var best = new PriorityQueue<(int Doc, float Similarity), float>(top + 1);
        foreach (var leaf in reader.Leaves)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segment = Of(leaf.AtomicReader);
            var live = leaf.AtomicReader.LiveDocs;
            for (int doc = 0; doc < segment.Vectors.Length; doc++)
            {
                if (segment.Of(doc, model) is not { } vector || vector.Length != query.Length || (live is not null && !live.Get(doc)))
                {
                    continue;
                }

                float similarity = Dot(vector, query);
                if (similarity < minSimilarity)
                {
                    continue;
                }

                best.Enqueue((leaf.DocBase + doc, similarity), similarity);
                if (best.Count > top)
                {
                    best.Dequeue();
                }
            }
        }

        var nearest = new (int Doc, float Similarity)[best.Count];
        for (int i = nearest.Length - 1; i >= 0; i--)
        {
            nearest[i] = best.Dequeue();
        }

        return nearest;
    }

    /// <summary>The stored embedding of one document of <paramref name="reader"/>, read through the segment cache.</summary>
    /// <param name="reader">The index reader.</param>
    /// <param name="doc">The top-level document id.</param>
    /// <param name="model">The current generator's model id, as <see cref="Nearest"/> compares it.</param>
    /// <returns>The unit embedding; null when the document has none, or one of another model.</returns>
    public static float[]? Of(IndexReader reader, int doc, string? model)
    {
        var leaf = reader.Leaves[ReaderUtil.SubIndex(doc, reader.Leaves)];
        int local = doc - leaf.DocBase;
        var segment = Of(leaf.AtomicReader);
        return local < segment.Vectors.Length ? segment.Of(local, model) : null;
    }

    /// <summary>The decoded embeddings of one segment, read on first use and cached until the segment is released.</summary>
    /// <param name="reader">The segment's reader.</param>
    /// <returns>The segment's embeddings; empty when it has no embedding field.</returns>
    private static Segment Of(AtomicReader reader) => Segments.GetValue(reader.CoreCacheKey, _ => Read(reader));

    /// <summary>Decodes the stored embeddings and their model ids of every document of a segment, deleted ones included.</summary>
    /// <param name="reader">The segment's reader.</param>
    /// <returns>The segment's embeddings.</returns>
    private static Segment Read(AtomicReader reader)
    {
        if (reader.FieldInfos.FieldInfo(SuiteEmbedding.FieldName) is null)
        {
            return new Segment([], []);
        }

        var vectors = new float[]?[reader.MaxDoc];
        var models = new string?[reader.MaxDoc];
        for (int doc = 0; doc < vectors.Length; doc++)
        {
            var visitor = new DocumentStoredFieldVisitor(SuiteEmbedding.FieldName, SuiteEmbedding.ModelFieldName);
            reader.Document(doc, visitor);
            if (visitor.Document.GetBinaryValue(SuiteEmbedding.FieldName) is { } bytes)
            {
                vectors[doc] = SuiteEmbedding.Decode(bytes.Bytes.AsSpan(bytes.Offset, bytes.Length));
                models[doc] = visitor.Document.Get(SuiteEmbedding.ModelFieldName);
            }
        }

        return new Segment(vectors, models);
    }

    /// <summary>The decoded embeddings of a segment's documents.</summary>
    /// <param name="Vectors">The embedding of each document id, null where a document has none.</param>
    /// <param name="Models">The model id stored with each embedding, null where none was.</param>
    private sealed record Segment(float[]?[] Vectors, string?[] Models)
    {
        /// <summary>The embedding of <paramref name="doc"/> when it was stored with <paramref name="model"/>.</summary>
        /// <param name="doc">The segment's document id.</param>
        /// <param name="model">The current model id; null matches only embeddings stored without one.</param>
        /// <returns>The embedding, or null.</returns>
        public float[]? Of(int doc, string? model) => string.Equals(Models[doc], model, StringComparison.Ordinal) ? Vectors[doc] : null;
    }

    /// <summary>The dot product of two vectors of the same length: their cosine similarity when both have unit length.</summary>
    /// <param name="a">One vector.</param>
    /// <param name="b">The other.</param>
    /// <returns>The dot product.</returns>
    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        float sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }
}
