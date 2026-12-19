using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Records each answered search through <see cref="SearchEventRecorder"/>; capture failures never reach the caller.</summary>
internal sealed class SearchCaptureService(
    ISuiteSearchService inner,
    SearchEventRecorder recorder,
    IndexRebuildSignal rebuildSignal,
    TimeProvider timeProvider,
    ILogger<SearchCaptureService> logger) : ISuiteSearchService
{
    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>Creates a search service of one type from the application's services, wrapped so its searches are recorded like the site-wide service's.</summary>
    /// <param name="services">The services its constructor takes its dependencies from; it does not need to be registered.</param>
    /// <param name="serviceType">An <see cref="ISuiteSearchService"/> type, usually a <see cref="SuiteSearchService"/> subclass.</param>
    /// <returns>The wrapped service; the caller owns the created service and releases it with <see cref="DisposeInner"/>.</returns>
    /// <exception cref="Exception">Whatever creating it throws: a missing dependency, or its constructor's own exception.</exception>
    internal static SearchCaptureService Create(IServiceProvider services, Type serviceType) =>
        ActivatorUtilities.CreateInstance<SearchCaptureService>(services, (ISuiteSearchService)ActivatorUtilities.CreateInstance(services, serviceType));

    /// <summary>
    /// Disposes the wrapped service when it is <see cref="IDisposable"/> or <see cref="IAsyncDisposable"/>. Only for a wrapper from <see cref="Create"/>,
    /// which owns the service it created; the site-wide wrapper's service belongs to the container.
    /// </summary>
    /// <exception cref="Exception">Whatever the service's disposal throws.</exception>
    internal void DisposeInner()
    {
        if (inner is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (inner is IAsyncDisposable asyncDisposable)
        {
            asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <inheritdoc />
    public async Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
    {
        // Related items are not a visitor's search: nothing is recorded and the response carries no search id.
        if (request.RelatedTo is not null)
        {
            return await inner.SearchAsync(request, cancellationToken);
        }

        var response = await inner.SearchAsync(request, cancellationToken);
        // Filters read from a sentence that find nothing are dropped for the words as typed, which the visitor sees and analytics record.
        if (response.TotalHits == 0 && request.AsTyped is { } asTyped)
        {
            request = asTyped;
            response = (await inner.SearchAsync(asTyped, cancellationToken)) with { RanAsTyped = true };
        }

        response = response with { SearchId = request.SearchId ?? Guid.NewGuid() };
        try
        {
            return response with { RecordedSequence = Capture(request, response) };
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

    /// <summary>Hands a tracked search on a non-empty index to the recorder; the request was already validated by the search.</summary>
    /// <param name="request">The search request.</param>
    /// <param name="response">The response, carrying the search id to record under.</param>
    /// <returns>The sequence the search was recorded under; null when it is not recorded.</returns>
    private int? Capture(SuiteSearchRequest request, SuiteSearchResponse response)
    {
        if (!request.TrackAnalytics || response.IndexDocumentCount == 0)
        {
            return null;
        }

        // The suggestion is the visitor's own words or a past visitor's search, so it is scrubbed exactly like the query text.
        string didYouMeanText = QueryScrubber.Normalize(response.DidYouMean?.Text);
        bool shown = didYouMeanText.Length > 0;
        bool minted = request.SearchId is null;
        return recorder.Capture(
            new SearchRecord
            {
                IndexName = request.IndexName,
                // The visitor's own words, also when natural-language filters searched only the words left over.
                Query = request.RecordedQuery ?? request.Query ?? string.Empty,
                TotalHits = response.TotalHits,
                Elapsed = response.Elapsed,
                // The response id is the recorded id: a minted search keeps the id the caller already received.
                SearchId = response.SearchId,
                Sequence = request.Sequence,
                IsSubmit = request.IsSubmit,
                Page = request.Page,
                PageSize = request.PageSize,
                // Facet values plus typed filters; a raw FilterQuery or AccessFilter is opaque, so it is not counted.
                FacetFilterCount = request.Facets.Values.Sum(values => values.Count) + request.Filters.Count,
                DidYouMeanOf = request.DidYouMeanOf,
                Endpoint = SourceName(request.Source),
                // The language searched, which a search service subclass may have changed from the request's.
                LanguageName = response.LanguageName,
            },
            shown ? didYouMeanText : null,
            shown ? ToStoredSource(response.DidYouMean!.Source) : null,
            serverMinted: minted,
            state: SearchStepLedger.Fingerprint(request),
            // Only a visitor's own assignment counts; the variant always comes from this server's resolution, never from the caller.
            // A search during an index rebuild may see a partial index, so it counts toward no variant.
            testVariant: response.TestVariant is { Included: true } variant && !rebuildSignal.IsRebuilding(request.IndexName, response.IndexDocumentCount) ? variant : null,
            segmentsOf: request).Sequence;
    }

    /// <summary>The source name a search is recorded under: <paramref name="source"/> trimmed.</summary>
    /// <param name="source">The request's <see cref="SuiteSearchRequest.Source"/>.</param>
    /// <returns>The trimmed name; null (a page search) when it is null, blank or longer than <see cref="SearchEventInfo.EndpointMaxLength"/>.</returns>
    private static string? SourceName(string? source) =>
        source?.Trim() is { Length: > 0 and <= SearchEventInfo.EndpointMaxLength } name ? name : null;

    /// <summary>Maps a suggestion source to its stored <see cref="SearchEventInfo.DidYouMeanSource"/> value.</summary>
    /// <param name="source">Where the shown suggestion came from.</param>
    /// <returns><see cref="SearchEventInfo.DidYouMeanSourcePopularSearch"/> or <see cref="SearchEventInfo.DidYouMeanSourceIndexTerms"/>.</returns>
    private static int ToStoredSource(SuiteDidYouMeanSource source) =>
        source == SuiteDidYouMeanSource.PopularSearch ? SearchEventInfo.DidYouMeanSourcePopularSearch : SearchEventInfo.DidYouMeanSourceIndexTerms;
}
