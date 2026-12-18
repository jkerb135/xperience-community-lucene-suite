using Lucene.Net.Analysis;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>OR's an analyzed term query per searched field of the index, each weighted by its boost.</summary>
public sealed class DefaultSearchQueryFactory : ISearchQueryFactory
{
    private readonly IOptions<SuiteSearchOptions> options;
    private readonly IndexSettingsProvider? indexSettings;

    /// <summary>Creates a factory that searches the fields of <c>LuceneSuite:SearchFields</c> only, ignoring the index settings saved in the admin.</summary>
    /// <param name="options">Suite options supplying the fields.</param>
    public DefaultSearchQueryFactory(IOptions<SuiteSearchOptions> options)
    {
        this.options = options;
    }

    /// <summary>Creates the registered factory: it searches each index's effective field weights (saved in the admin, else <c>LuceneSuite:SearchFields</c>).</summary>
    /// <param name="options">Suite options supplying the default fields.</param>
    /// <param name="indexSettings">Resolves the effective settings of an index; a read failure falls back to the appsettings fields.</param>
    internal DefaultSearchQueryFactory(IOptions<SuiteSearchOptions> options, IndexSettingsProvider indexSettings)
        : this(options)
    {
        this.indexSettings = indexSettings;
    }

    /// <summary>True when the factory searches the effective index settings (so a draft field weights scope reaches it); false for the appsettings-only factory.</summary>
    internal bool ReadsIndexSettings => indexSettings is not null;

    /// <summary>The fields searched in <paramref name="indexName"/> with their boosts: the admin's Index settings, else <c>LuceneSuite:SearchFields</c>; empty when neither has any.</summary>
    /// <param name="indexName">The index.</param>
    internal IReadOnlyCollection<KeyValuePair<string, float>> Fields(string indexName) =>
        indexSettings is not null
            ? indexSettings.GetOrDefaults(indexName).FieldWeights
            : options.Value.SearchFields.TryGetValue(indexName, out var configured) ? configured : [];

    /// <summary>The message for an index with no searched fields, naming it and both places to set them.</summary>
    /// <param name="indexName">The index.</param>
    internal static string NoFields(string indexName) =>
        $"No search fields are configured for index '{indexName}'. Save field weights in Index settings in the admin, or set LuceneSuite:SearchFields[\"{indexName}\"] (for example in AddLuceneSuite's options).";

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The index has no searched fields in either the admin's Index settings or appsettings.</exception>
    public Query Create(string indexName, string queryText, Analyzer analyzer)
    {
        var fields = Fields(indexName);
        if (fields.Count == 0)
        {
            throw new InvalidOperationException(NoFields(indexName));
        }

        var builder = new QueryBuilder(analyzer);
        var query = new BooleanQuery();
        foreach (var (field, boost) in fields)
        {
            // Null when analysis leaves no tokens (stop words, punctuation); an empty BooleanQuery matches nothing.
            if (builder.CreateBooleanQuery(field, queryText) is { } fieldQuery)
            {
                fieldQuery.Boost = boost;
                query.Add(fieldQuery, Occur.SHOULD);
            }
        }

        return query;
    }
}
