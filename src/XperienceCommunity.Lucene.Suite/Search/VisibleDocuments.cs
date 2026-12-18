using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// The documents of one index reader that a visitor may see, for asking whether a term or word occurs in any of them, so corrections and
/// suggestions never reveal a word only hidden documents contain.
/// </summary>
/// <param name="reader">The index reader; nothing is modified.</param>
/// <param name="filter">The documents the visitor may see.</param>
internal sealed class VisibleDocuments(IndexReader reader, Query filter)
{
    // The visible live documents of each segment, matched once on first use.
    private FixedBitSet[]? segments;

    // Every indexed field but the access field, read once when a check names no fields.
    private IReadOnlyList<string>? indexedFields;

    /// <summary>Whether <paramref name="term"/> of <paramref name="field"/> occurs in at least one visible document.</summary>
    /// <param name="field">Field name.</param>
    /// <param name="term">The indexed term.</param>
    /// <returns>True at the first visible document holding the term; false when none does.</returns>
    /// <exception cref="Exception">Index read failures propagate.</exception>
    public bool Contains(string field, BytesRef term) => Count(field, term, 1) > 0;

    /// <summary>
    /// How many visible documents hold <paramref name="term"/> of <paramref name="field"/>: the visitor's document frequency, so ranking by it
    /// reveals nothing about hidden documents.
    /// </summary>
    /// <param name="field">Field name.</param>
    /// <param name="term">The indexed term.</param>
    /// <param name="max">Counting stops here.</param>
    /// <returns>The count, at most <paramref name="max"/>.</returns>
    /// <exception cref="Exception">Index read failures propagate.</exception>
    public int Count(string field, BytesRef term, int max = int.MaxValue)
    {
        segments ??= Match();
        int count = 0;
        foreach (var leaf in reader.Leaves)
        {
            var visible = segments[leaf.Ord];
            if (visible.Cardinality == 0 || leaf.AtomicReader.GetTermDocsEnum(new Term(field, term)) is not { } docs)
            {
                continue;
            }

            for (int doc = docs.NextDoc(); doc != DocIdSetIterator.NO_MORE_DOCS; doc = docs.NextDoc())
            {
                if (visible.Get(doc) && ++count >= max)
                {
                    return count;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Whether a typed word, as the analyzer indexes it, occurs in a visible document: in some field every token of the word does. A word that
    /// analyzes to no token in any field (such as punctuation) reveals no term and counts as visible. With no fields named (a host query factory
    /// chooses its own), every indexed field but the access field is checked; an index with none counts no word as visible.
    /// </summary>
    /// <param name="word">A whitespace-free word; edge punctuation is trimmed.</param>
    /// <param name="fields">Searched field names; empty for every indexed field.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <returns>True when the word is visible.</returns>
    /// <exception cref="Exception">Index read or analysis failures propagate.</exception>
    public bool ContainsWord(string word, IReadOnlyList<string> fields, Analyzer analyzer)
    {
        if (fields.Count == 0 && (fields = indexedFields ??= [.. MultiFields.GetIndexedFields(reader).Where(field => field != SuiteAccess.FieldName)]).Count == 0)
        {
            return false;
        }

        string trimmed = SynonymEngine.TrimWord(word);
        bool tokenized = false;
        foreach (string field in fields)
        {
            var tokens = Tokens(analyzer, field, trimmed);
            tokenized |= tokens.Count > 0;
            if (tokens.Count > 0 && tokens.All(token => Contains(field, new BytesRef(token))))
            {
                return true;
            }
        }

        return !tokenized;
    }

    /// <summary>Every token <paramref name="analyzer"/> makes of <paramref name="text"/> as <paramref name="field"/>.</summary>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="field">Field whose analysis applies.</param>
    /// <param name="text">The text.</param>
    /// <returns>The tokens in order; empty when there are none.</returns>
    private static List<string> Tokens(Analyzer analyzer, string field, string text)
    {
        using var stream = analyzer.GetTokenStream(field, text);
        var term = stream.AddAttribute<ICharTermAttribute>();
        stream.Reset();
        var tokens = new List<string>();
        while (stream.IncrementToken())
        {
            tokens.Add(term.ToString());
        }

        stream.End();
        return tokens;
    }

    /// <summary>Matches the filter in every segment.</summary>
    /// <returns>Per segment ordinal, its visible live documents.</returns>
    private FixedBitSet[] Match()
    {
        var wrapped = new QueryWrapperFilter(filter);
        var matched = new FixedBitSet[reader.Leaves.Count];
        foreach (var leaf in reader.Leaves)
        {
            var bits = new FixedBitSet(leaf.AtomicReader.MaxDoc);
            if (wrapped.GetDocIdSet(leaf, leaf.AtomicReader.LiveDocs)?.GetIterator() is { } iterator)
            {
                bits.Or(iterator);
            }

            matched[leaf.Ord] = bits;
        }

        return matched;
    }
}
