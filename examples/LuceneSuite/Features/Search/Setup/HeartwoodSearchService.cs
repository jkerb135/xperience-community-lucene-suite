using Heartwood.Indexing;

using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Search;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// The Suite's search service with one change for every search, the admin's query tester included: out-of-stock products rank below in-stock
/// ones. <see cref="PublishedArticles"/> hides articles until their day.
/// Admin field weights, rules and query tester drafts still apply. Prefix matching while typing comes from the header's type-ahead endpoint.
/// </summary>
/// <param name="dependencies">The Suite's search dependencies.</param>
public class HeartwoodSearchService(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
{
    /// <summary>Score factor of an out-of-stock product: low enough to rank it below in-stock products with similar text scores.</summary>
    private const float OutOfStockFactor = 0.2f;

    /// <summary>The only kind of hit (<see cref="HeartwoodDocument.Type"/>) this search finds; null finds every kind.</summary>
    protected virtual string? OnlyType => null;

    /// <summary>Returns <paramref name="request"/> limited to <see cref="OnlyType"/> when it is set.</summary>
    /// <param name="request">The request being searched.</param>
    /// <returns>The request with the filter added to its own.</returns>
    protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
        OnlyType is { } type ? request with { Filters = [.. request.Filters, SuiteFilter.Equal(HeartwoodIndexingStrategy.TypeField, type)] } : request;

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
public sealed class ProductSectionSearch(SuiteSearchServiceDependencies dependencies) : HeartwoodSearchService(dependencies)
{
    /// <inheritdoc/>
    protected override string OnlyType => HeartwoodIndexingStrategy.ProductType;
}

/// <summary>The Heartwood search over journal articles only, for the sections page's journal section.</summary>
/// <param name="dependencies">The Suite's search dependencies.</param>
public sealed class ArticleSectionSearch(SuiteSearchServiceDependencies dependencies) : HeartwoodSearchService(dependencies)
{
    /// <inheritdoc/>
    protected override string OnlyType => HeartwoodIndexingStrategy.ArticleType;
}
