using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>One indexed value of a field and how many documents hold it.</summary>
/// <param name="Value">The indexed term.</param>
/// <param name="Count">Live documents holding it.</param>
internal sealed record SuiteFieldValue(string Value, int Count);

/// <summary>Reads the indexed values of one field of an index, for people choosing values in the admin; reads the index files on every call.</summary>
/// <param name="indexes">Kentico's indexes.</param>
/// <param name="searchService">Kentico's searcher access.</param>
internal sealed class SuiteFieldValues(ILuceneIndexManager indexes, ILuceneSearchService searchService)
{
    /// <summary>The most frequent values of a field, optionally only those containing some text, and which of some exact values no document holds.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="field">The field's Lucene name; the caller decides which fields may be read.</param>
    /// <param name="contains">Text the values must contain, ignoring case; null or empty for every value.</param>
    /// <param name="max">Most values returned.</param>
    /// <param name="check">Exact, case-sensitive values to look up; <paramref name="contains"/> and <paramref name="max"/> don't apply to them.</param>
    /// <returns>
    /// The values by live document count, highest first, then ordinally, empty when no live document holds a value of the field; and the
    /// checked values no live document holds.
    /// </returns>
    /// <exception cref="ArgumentException">The index does not exist.</exception>
    public (IReadOnlyList<SuiteFieldValue> Top, IReadOnlyList<string> Missing) Read(string indexName, string field, string? contains, int max, IReadOnlyCollection<string> check)
    {
        var index = indexes.GetIndex(indexName) ?? throw new ArgumentException($"Lucene index '{indexName}' does not exist.", nameof(indexName));
        return searchService.UseSearcher(index, searcher => (Top(searcher.IndexReader, field, contains, max), Missing(searcher.IndexReader, field, check)));
    }

    /// <summary>The most frequent values of a field in a reader.</summary>
    /// <param name="reader">The index reader.</param>
    /// <param name="field">The field's Lucene name.</param>
    /// <param name="contains">Text the values must contain, ignoring case; null or empty for every value.</param>
    /// <param name="max">Most values returned.</param>
    /// <returns>The values held by at least one live document, by that count, highest first, then ordinally.</returns>
    internal static IReadOnlyList<SuiteFieldValue> Top(IndexReader reader, string field, string? contains, int max)
    {
        if (MultiFields.GetTerms(reader, field) is not { } terms)
        {
            return [];
        }

        var liveDocs = MultiFields.GetLiveDocs(reader);
        var values = new List<SuiteFieldValue>();
        var termsEnum = terms.GetEnumerator();
        DocsEnum? docs = null;
        while (termsEnum.MoveNext())
        {
            string value = termsEnum.Term.Utf8ToString();
            if (!string.IsNullOrEmpty(contains) && !value.Contains(contains, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int count = LiveCount(termsEnum, liveDocs, ref docs);
            if (count > 0)
            {
                values.Add(new SuiteFieldValue(value, count));
            }
        }

        return [.. values.OrderByDescending(value => value.Count).ThenBy(value => value.Value, StringComparer.Ordinal).Take(max)];
    }

    /// <summary>Which of some exact values no live document in a reader holds.</summary>
    /// <param name="reader">The index reader.</param>
    /// <param name="field">The field's Lucene name.</param>
    /// <param name="values">The values to look up, case-sensitive.</param>
    /// <returns>The values without a live document, in the given order; all of them when the field has no values.</returns>
    internal static IReadOnlyList<string> Missing(IndexReader reader, string field, IReadOnlyCollection<string> values)
    {
        if (values.Count == 0 || MultiFields.GetTerms(reader, field) is not { } terms)
        {
            return [.. values];
        }

        var liveDocs = MultiFields.GetLiveDocs(reader);
        var termsEnum = terms.GetEnumerator();
        DocsEnum? docs = null;
        return [.. values.Where(value => !termsEnum.SeekExact(new BytesRef(value)) || LiveCount(termsEnum, liveDocs, ref docs) == 0)];
    }

    /// <summary>Counts the live documents holding the term an enumerator is at.</summary>
    /// <param name="termsEnum">The enumerator, positioned at a term.</param>
    /// <param name="liveDocs">The reader's live documents, or null when none is deleted.</param>
    /// <param name="docs">The postings enumerator reused between calls; replaced by the one this call used.</param>
    /// <returns>The number of live documents.</returns>
    private static int LiveCount(TermsEnum termsEnum, IBits? liveDocs, ref DocsEnum? docs)
    {
        // DocFreq still counts documents deleted (or replaced by an update) until their segment merges, so the live postings are counted.
        docs = termsEnum.Docs(liveDocs, docs, DocsFlags.NONE);
        int count = 0;
        while (docs.NextDoc() != DocIdSetIterator.NO_MORE_DOCS)
        {
            count++;
        }

        return count;
    }
}
