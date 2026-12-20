using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.IndexSettings;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>An indexed item as the admin shows it.</summary>
/// <param name="ItemGuid">The ItemGuid stored in the index (WebPageItemGUID or ContentItemGUID).</param>
/// <param name="Title">Stored value of the index's first searched field, or the ItemGuid.</param>
/// <param name="ContentType">Stored content type name, when the index stores one.</param>
internal sealed record SuiteItem(Guid ItemGuid, string Title, string? ContentType);

/// <summary>Resolves ItemGuids to display titles for the rule editor's pins and hides, and for the AI functions.</summary>
/// <param name="indexManager">Finds the index.</param>
/// <param name="searchService">Reads the index.</param>
/// <param name="indexSettings">Says which field is the title.</param>
/// <param name="services">Resolves Kentico Lucene's settings, which say whether secured items are indexed.</param>
internal sealed class SuiteItemLookup(ILuceneIndexManager indexManager, ILuceneSearchService searchService, IndexSettingsProvider indexSettings, IServiceProvider services)
{
    /// <summary>Most items resolved at once (300 pins + 50 hides).</summary>
    internal const int MaxItems = 350;

    internal const string ContentTypeField = "ContentTypeName";

    /// <summary>The indexed items of <paramref name="itemGuids"/>, in input order; GUIDs not in the index are left out.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="itemGuids">The items; repeats are resolved once.</param>
    /// <param name="publicOnly">
    /// True to leave out items a visitor who is not signed in may not see, as the search decides (<see cref="SuiteVisitorAccess.Public"/>); for
    /// titles that leave the site.
    /// </param>
    /// <returns>The items; reads the index.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When more than <see cref="MaxItems"/> distinct items are asked for.</exception>
    /// <exception cref="ArgumentException">When the index does not exist.</exception>
    public IReadOnlyList<SuiteItem> Describe(string indexName, IReadOnlyCollection<Guid> itemGuids, bool publicOnly = false)
    {
        var distinct = itemGuids.Distinct().ToList();
        if (distinct.Count > MaxItems)
        {
            throw new ArgumentOutOfRangeException(nameof(itemGuids), distinct.Count, $"At most {MaxItems} items can be resolved at once.");
        }

        if (distinct.Count == 0)
        {
            return [];
        }

        var index = indexManager.GetIndex(indexName) ?? throw new ArgumentException($"Lucene index '{indexName}' does not exist.", nameof(indexName));
        string? titleField = TitleField(indexName);
        var access = publicOnly ? SuiteVisitorAccess.Public(indexName, services, leavesSite: true) : null;
        return searchService.UseSearcher(index, searcher => Describe(searcher, distinct, titleField, access));
    }

    /// <summary>The field shown as an item's title: the first of the index's effective field weights (saved in the admin, else appsettings).</summary>
    /// <param name="indexName">Index whose title field is wanted.</param>
    /// <returns>The field name; null when the index has no searched fields.</returns>
    public string? TitleField(string indexName) =>
        indexSettings.GetOrDefaults(indexName).FieldWeights is [var first, ..] ? first.Key : null;

    /// <summary>One item per ItemGuid, in input order; in multilingual indexes the document with the lowest id wins.</summary>
    /// <param name="searcher">The index's searcher.</param>
    /// <param name="distinct">The items, without repeats.</param>
    /// <param name="titleField">The stored field shown as the title, or null to show the ItemGuid.</param>
    /// <param name="access">Only documents this access may see are described; null for every document.</param>
    /// <returns>The items found.</returns>
    internal static IReadOnlyList<SuiteItem> Describe(IndexSearcher searcher, IReadOnlyList<Guid> distinct, string? titleField, SuiteVisitorAccess? access = null)
    {
        Query query = new ConstantScoreQuery(new TermsFilter(distinct.Select(guid => new Term(BaseDocumentProperties.ITEM_GUID, guid.ToString())).ToList()));
        if (access?.Filter(searcher.IndexReader) is { } visible)
        {
            query = new BooleanQuery { { query, Occur.MUST }, { visible, Occur.MUST } };
        }

        var top = searcher.Search(query, Math.Max(distinct.Count, 1));
        if (top.TotalHits > top.ScoreDocs.Length)
        {
            top = searcher.Search(query, top.TotalHits);
        }

        var byGuid = new Dictionary<Guid, SuiteItem>();
        foreach (var scoreDoc in top.ScoreDocs.OrderBy(scoreDoc => scoreDoc.Doc))
        {
            var document = searcher.Doc(scoreDoc.Doc);
            if (Guid.TryParse(document.Get(BaseDocumentProperties.ITEM_GUID), out var guid) && !byGuid.ContainsKey(guid))
            {
                byGuid[guid] = ToItem(guid, Stored(document, titleField), document.Get(ContentTypeField));
            }
        }

        return [.. distinct.Where(byGuid.ContainsKey).Select(guid => byGuid[guid])];
    }

    /// <summary>Search hits as picker items, once per ItemGuid (the first hit wins); hits without an ItemGuid are skipped.</summary>
    internal static IReadOnlyList<SuiteItem> FromHits(IEnumerable<SuiteSearchHit> hits, string? titleField)
    {
        var seen = new HashSet<Guid>();
        var items = new List<SuiteItem>();
        foreach (var hit in hits)
        {
            if (hit.ItemGuid is { } guid && seen.Add(guid))
            {
                items.Add(ToItem(guid, First(hit, titleField), First(hit, ContentTypeField)));
            }
        }

        return items;
    }

    private static SuiteItem ToItem(Guid guid, string? title, string? contentType) =>
        new(guid, string.IsNullOrWhiteSpace(title) ? guid.ToString() : title, string.IsNullOrWhiteSpace(contentType) ? null : contentType);

    private static string? Stored(Document document, string? field) => field is null ? null : document.Get(field);

    private static string? First(SuiteSearchHit hit, string? field) =>
        field is not null && hit.Fields.TryGetValue(field, out var values) && values.Count > 0 ? values[0] : null;
}
