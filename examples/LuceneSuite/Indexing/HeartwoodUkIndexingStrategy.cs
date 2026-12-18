using CMS.ContentEngine;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Heartwood.Indexing;

/// <summary>
/// Indexes the same pages as <see cref="HeartwoodIndexingStrategy"/> into the UK market's index (<see cref="HeartwoodMarket.UnitedKingdom"/>):
/// prices and price buckets in pounds from each product's GBP price, and products without one left out.
/// </summary>
/// <param name="contentRetriever">Retrieves the indexed pages with their linked items.</param>
/// <param name="executor">Runs the reverse lookup from a changed product to the pages that link it.</param>
/// <param name="taxonomy">Resolves tag identifiers to display names for facet values.</param>
/// <param name="searchOptions">Kentico Lucene's options; they say whether secured pages are indexed.</param>
/// <param name="logger">Receives the writer's warning about a secured page written without access.</param>
public sealed class HeartwoodUkIndexingStrategy(
    IContentRetriever contentRetriever,
    IContentQueryExecutor executor,
    ITaxonomyRetriever taxonomy,
    IOptions<LuceneSearchOptions> searchOptions,
    ILogger<HeartwoodIndexingStrategy> logger) : HeartwoodIndexingStrategy(contentRetriever, executor, taxonomy, searchOptions, logger)
{
    /// <summary>Name of the UK market's index.</summary>
    public new const string IndexName = "HeartwoodUK";

    /// <summary>Name the strategy is registered under.</summary>
    public new const string StrategyName = "HeartwoodUK";

    /// <summary>The United Kingdom, in pounds.</summary>
    protected override HeartwoodMarket Market => HeartwoodMarket.UnitedKingdom;
}
