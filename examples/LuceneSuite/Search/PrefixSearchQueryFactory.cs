using Lucene.Net.Analysis;
using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Search;

namespace LuceneSuiteExample.Search;

/// <summary>
/// Wraps the Suite's query factory and also matches the last typed word as a prefix on the title,
/// so "ten" finds "tent" while the visitor is still typing. Field weights set in the admin still apply.
/// </summary>
/// <param name="inner">The Suite's registered query factory.</param>
public sealed class PrefixSearchQueryFactory(ISearchQueryFactory inner) : ISearchQueryFactory
{
    /// <summary>Returns the inner query OR a prefix query on the last word of <paramref name="queryText"/>.</summary>
    public Query Create(string indexName, string queryText, Analyzer analyzer)
    {
        var query = inner.Create(indexName, queryText, analyzer);

        // Lower-cased to match the Standard analyzer's indexed terms; one-letter prefixes match too much to be useful.
        string lastWord = queryText.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.ToLowerInvariant() ?? string.Empty;
        if (lastWord.Length < 2)
        {
            return query;
        }

        return new BooleanQuery
        {
            { query, Occur.SHOULD },
            { new PrefixQuery(new Term(HeartwoodIndexingStrategy.TitleField, lastWord)), Occur.SHOULD }
        };
    }
}
