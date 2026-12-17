using Heartwood.Indexing;

using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Search;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// The Suite's search service with two changes for every search, the admin's query tester included:
/// journal articles dated after today are hidden until their day, and out-of-stock products rank below in-stock ones.
/// Admin field weights, rules and query tester drafts still apply. Prefix matching while typing comes from the header's type-ahead endpoint.
/// </summary>
/// <param name="dependencies">The Suite's search dependencies.</param>
/// <param name="clock">Today's date for the publication cutoff; the Suite registers <see cref="TimeProvider.System"/>.</param>
public class HeartwoodSearchService(SuiteSearchServiceDependencies dependencies, TimeProvider clock) : SuiteSearchService(dependencies)
{
    /// <summary>Score factor of an out-of-stock product: low enough to rank it below in-stock products with similar text scores.</summary>
    private const float OutOfStockFactor = 0.2f;

    /// <summary>The only kind of hit (<see cref="HeartwoodDocument.Type"/>) this search finds; null finds every kind.</summary>
    protected virtual string? OnlyType => null;

    /// <summary>
    /// Returns <paramref name="request"/> with an access filter that hides documents published after today (UTC), and limited to
    /// <see cref="OnlyType"/> when it is set.
    /// </summary>
    /// <param name="request">The request being searched.</param>
    /// <returns>The request with the filter added to any access filter it already has.</returns>
    protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request)
    {
        if (OnlyType is { } type)
        {
            request = request with { Filters = [.. request.Filters, SuiteFilter.Equal(HeartwoodIndexingStrategy.TypeField, type)] };
        }

        // Whole UTC days keep the filter the same for every search of the day. Products have no Published value, so they never match
        // the range and always pass: the filter excludes future dates rather than requiring a past one.
        long tomorrow = clock.GetUtcNow().UtcDateTime.Date.AddDays(1).Ticks;
        var notYetPublished = NumericRangeQuery.NewInt64Range(nameof(HeartwoodDocument.Published), tomorrow, null, true, true);
        var access = new BooleanQuery
        {
            { new MatchAllDocsQuery(), Occur.MUST },
            { notYetPublished, Occur.MUST_NOT },
        };

        // A caller's own access filter still applies.
        if (request.AccessFilter is not null)
        {
            access.Add(request.AccessFilter, Occur.MUST);
        }

        return request with { AccessFilter = access };
    }

    /// <summary>Returns <paramref name="rankedQuery"/> with out-of-stock products scored lower, so in-stock products rank first for the same text.</summary>
    /// <param name="rankedQuery">The scored query the Suite built.</param>
    /// <param name="request">The request being searched.</param>
    /// <returns>The query with the stock demotion; it matches the same documents as <paramref name="rankedQuery"/>.</returns>
    protected override Query BuildQuery(Query rankedQuery, SuiteSearchRequest request) =>
        // Only products have InStock, so articles never match the demotion and keep their scores.
        new BoostingQuery(rankedQuery, new TermQuery(new Term(nameof(HeartwoodDocument.InStock), "false")), OutOfStockFactor);
}

/// <summary>The Heartwood search over products only, for the sections page's main search.</summary>
/// <param name="dependencies">The Suite's search dependencies.</param>
/// <param name="clock">Today's date for the publication cutoff.</param>
public sealed class ProductSectionSearch(SuiteSearchServiceDependencies dependencies, TimeProvider clock) : HeartwoodSearchService(dependencies, clock)
{
    /// <inheritdoc/>
    protected override string OnlyType => HeartwoodIndexingStrategy.ProductType;
}

/// <summary>The Heartwood search over journal articles only, for the sections page's journal section.</summary>
/// <param name="dependencies">The Suite's search dependencies.</param>
/// <param name="clock">Today's date for the publication cutoff.</param>
public sealed class ArticleSectionSearch(SuiteSearchServiceDependencies dependencies, TimeProvider clock) : HeartwoodSearchService(dependencies, clock)
{
    /// <inheritdoc/>
    protected override string OnlyType => HeartwoodIndexingStrategy.ArticleType;
}
