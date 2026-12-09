using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Records each answered search as a <see cref="SearchEvent"/>; capture failures never reach the caller.</summary>
internal sealed class SearchCaptureService(
    ISuiteSearchService inner,
    SearchEventQueue queue,
    SearchSessionCookie sessionCookie,
    AnalyticsRequestFilter requestFilter,
    SearchActivityLogger activityLogger,
    TimeProvider timeProvider,
    ILogger<SearchCaptureService> logger) : ISuiteSearchService
{
    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    public SuiteSearchResponse Search(SuiteSearchRequest request)
    {
        var response = inner.Search(request) with { SearchId = request.SearchId ?? Guid.NewGuid() };
        try
        {
            Capture(request, response);
        }
        catch (Exception exception)
        {
            if (logThrottle.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite search capture failed; the search event was discarded (further failures suppressed for a minute).");
            }
        }

        return response;
    }

    private void Capture(SuiteSearchRequest request, SuiteSearchResponse response)
    {
        if (!request.TrackAnalytics || response.IndexDocumentCount == 0 || !requestFilter.ShouldCapture())
        {
            return;
        }

        bool minted = request.SearchId is null;
        string query = QueryScrubber.Normalize(request.Query);
        // The suggestion is the visitor's own words or a past visitor's search, so it is scrubbed exactly like the query text.
        string didYouMeanText = QueryScrubber.Normalize(response.DidYouMean?.Text);
        bool shown = didYouMeanText.Length > 0;
        queue.Enqueue(new SearchEvent(
            response.SearchId,
            minted ? 1 : request.Sequence ?? 1,
            sessionCookie.GetSessionId(),
            timeProvider.GetUtcNow().UtcDateTime,
            Truncate(request.IndexName, SearchEventInfo.IndexNameMaxLength),
            query,
            request.Page,
            request.PageSize,
            request.Facets.Values.Sum(values => values.Count),
            response.TotalHits,
            (int)Math.Min(int.MaxValue, Math.Round(response.Elapsed.TotalMilliseconds)),
            minted || request.IsSubmit,
            minted ? SearchEventOrigin.Server : SearchEventOrigin.Client,
            shown ? didYouMeanText : null,
            shown ? ToStoredSource(response.DidYouMean!.Source) : null,
            request.DidYouMeanOf));
        if (minted || request.IsSubmit)
        {
            activityLogger.LogSearch(request.IndexName, query, response.TotalHits);
        }
    }

    /// <summary>Maps a suggestion source to its stored <see cref="SearchEventInfo.DidYouMeanSource"/> value.</summary>
    /// <param name="source">Where the shown suggestion came from.</param>
    /// <returns><see cref="SearchEventInfo.DidYouMeanSourcePopularSearch"/> or <see cref="SearchEventInfo.DidYouMeanSourceIndexTerms"/>.</returns>
    private static int ToStoredSource(SuiteDidYouMeanSource source) =>
        source == SuiteDidYouMeanSource.PopularSearch ? SearchEventInfo.DidYouMeanSourcePopularSearch : SearchEventInfo.DidYouMeanSourceIndexTerms;

    private static string Truncate(string value, int maxLength) => value.Length > maxLength ? value[..maxLength] : value;
}
