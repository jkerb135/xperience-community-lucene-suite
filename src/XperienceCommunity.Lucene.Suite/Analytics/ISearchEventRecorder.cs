namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// Records an identity-free search that the site ran with its own code, so Search reports, insights, query suggestions and the
/// Kentico "Search performed" activity count it like a search run through <see cref="Search.ISuiteSearchService"/>.
/// </summary>
/// <remarks>
/// Calls return immediately: events are buffered and written in the background, and storage failures are logged, never thrown.
/// Bots, prefetch/prerender requests, Kentico read-only mode and disabled analytics record nothing; the search id is still returned.
/// A call without <see cref="SearchRecord.SearchId"/> starts a new submitted search. For the next page or a refinement of the same
/// search, pass the returned id with <see cref="SearchRecord.Sequence"/> + 1, or the search is counted twice.
/// Searches made through <see cref="Search.ISuiteSearchService"/> are recorded automatically; replacing this service does not change that.
/// </remarks>
public interface ISearchEventRecorder
{
    /// <summary>Records one search request.</summary>
    /// <param name="search">The search and what is known about its result.</param>
    /// <returns>The search id the event was recorded under: <see cref="SearchRecord.SearchId"/>, or a new id when it was null. Pass it to <see cref="ISearchInteractionLogger"/> for clicks on the results.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="search"/> is null.</exception>
    /// <exception cref="ArgumentException">When the index name is blank or not a registered Lucene index, or <see cref="SearchRecord.SearchId"/>, <see cref="SearchRecord.DidYouMeanOf"/> is an empty GUID, <see cref="SearchRecord.Endpoint"/> or <see cref="SearchRecord.LanguageName"/> is blank or too long, or <see cref="SearchRecord.Sequence"/> is set without a search id.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <see cref="SearchRecord.Sequence"/> or <see cref="SearchRecord.Page"/> is below 1, <see cref="SearchRecord.PageSize"/> is outside 1–100, or <see cref="SearchRecord.TotalHits"/>, <see cref="SearchRecord.Elapsed"/> or <see cref="SearchRecord.FacetFilterCount"/> is negative.</exception>
    Guid Record(SearchRecord search);
}
