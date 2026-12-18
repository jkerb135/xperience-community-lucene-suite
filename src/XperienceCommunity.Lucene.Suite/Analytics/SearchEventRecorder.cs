using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Validates search records synchronously, then buffers them for <see cref="SearchEventWriter"/> and logs the search activity; capture failures never reach the caller.</summary>
internal sealed class SearchEventRecorder(
    ILuceneIndexManager indexManager,
    SearchEventQueue queue,
    SearchSessionCookie sessionCookie,
    AnalyticsRequestFilter requestFilter,
    SearchActivityLogger activityLogger,
    SearchStepLedger ledger,
    SegmentEvaluator segments,
    TimeProvider timeProvider,
    ILogger<SearchEventRecorder> logger) : ISearchEventRecorder
{
    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    public Guid Record(SearchRecord search)
    {
        Validate(search);
        // The site's own search: its segments see the index, text and language it recorded, and no facets.
        return Capture(search, segmentsOf: new SuiteSearchRequest { IndexName = search.IndexName, Query = search.Query, LanguageName = search.LanguageName }).SearchId;
    }

    /// <summary>Records an already validated search; the shared capture path for <see cref="Record"/> and the built-in search.</summary>
    /// <param name="search">The search; not validated here.</param>
    /// <param name="didYouMeanText">Scrubbed "Did you mean" text the response showed; null when none.</param>
    /// <param name="didYouMeanSource">Stored <see cref="SearchEventInfo.DidYouMeanSource"/> value; null when none.</param>
    /// <param name="serverMinted">True when the caller already minted <see cref="SearchRecord.SearchId"/> for a request that arrived without one.</param>
    /// <param name="testVariant">The A/B test variant the search counts toward, resolved by the server for this request; null for none.</param>
    /// <param name="state">
    /// Hash of the full searched state from <see cref="SearchStepLedger.Fingerprint(SuiteSearchRequest)"/>; a seen sequence with another state is
    /// then recorded under a fresh sequence. Null hashes the record's coarser state and never renumbers, since the caller cannot learn the new sequence.
    /// </param>
    /// <param name="segmentsOf">
    /// The search the recorded report segments are matched against, only once the search is known to be recorded; null records none.
    /// </param>
    /// <returns>The search id used (<see cref="SearchRecord.SearchId"/> or a new one) and the sequence the search was recorded under.</returns>
    /// <remarks>
    /// Queues one event and may log a Kentico activity; a repeat of a step already recorded with the same state is queued again but is not a submit,
    /// logs no activity and credits no suggestion. Any failure is logged (throttled) and swallowed.
    /// </remarks>
    internal (Guid SearchId, int Sequence) Capture(SearchRecord search, string? didYouMeanText = null, int? didYouMeanSource = null, bool serverMinted = false, long? state = null, SuiteTestVariant? testVariant = null, SuiteSearchRequest? segmentsOf = null)
    {
        // A search without an id is a new search the server started, so it counts as submitted at sequence 1.
        bool minted = serverMinted || search.SearchId is null;
        var searchId = search.SearchId ?? Guid.NewGuid();
        int sequence = minted ? 1 : search.Sequence ?? 1;
        try
        {
            if (!requestFilter.ShouldCapture())
            {
                return (searchId, sequence);
            }

            string query = QueryScrubber.Normalize(search.Query);
            // A search the server started is new by definition, so it is entered but never renumbered.
            (sequence, bool repeat) = ledger.Record(searchId, sequence, state ?? SearchStepLedger.Fingerprint(search), mayRenumber: state is not null && !minted);
            // A repeat (Back, reload) is queued again for the rollup to dedupe, but it is no second submit and no second suggestion follow.
            bool submitted = !repeat && (minted || search.IsSubmit);
            queue.Enqueue(new SearchEvent(
                searchId,
                sequence,
                sessionCookie.GetSessionId(),
                timeProvider.GetUtcNow().UtcDateTime,
                Truncate(search.IndexName, SearchEventInfo.IndexNameMaxLength),
                query,
                search.Page,
                search.PageSize,
                search.FacetFilterCount,
                search.TotalHits,
                search.Elapsed is { } elapsed ? ToMilliseconds(elapsed) : null,
                submitted,
                minted ? SearchEventOrigin.Server : SearchEventOrigin.Client,
                didYouMeanText,
                didYouMeanSource,
                repeat ? null : search.DidYouMeanOf,
                search.Endpoint,
                search.LanguageName is { } language ? Truncate(language, SearchEventInfo.LanguageNameMaxLength) : null,
                testVariant?.TestGuid,
                testVariant?.VariantKey,
                segmentsOf is null ? null : segments.Match(segmentsOf)));
            if (submitted && search.LogActivity)
            {
                activityLogger.LogSearch(search.IndexName, query, search.TotalHits);
            }
        }
        catch (Exception exception)
        {
            if (logThrottle.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite search capture failed; the search event was discarded (further failures suppressed for a minute).");
            }
        }

        return (searchId, sequence);
    }

    /// <summary>Whole milliseconds stored for a response time, rounded and capped at <see cref="int.MaxValue"/>.</summary>
    /// <param name="elapsed">Non-negative duration.</param>
    /// <returns>The value for <see cref="SearchEventInfo.LatencyMs"/>.</returns>
    internal static int ToMilliseconds(TimeSpan elapsed) => (int)Math.Min(int.MaxValue, Math.Round(elapsed.TotalMilliseconds));

    /// <summary>Throws for a record a caller built wrongly; runs before anything is queued.</summary>
    /// <param name="search">The record to check.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="search"/> is null.</exception>
    /// <exception cref="ArgumentException">For a blank or unknown index, a blank or too long endpoint or language, empty GUIDs, or a sequence without a search id.</exception>
    /// <exception cref="ArgumentOutOfRangeException">For numbers outside their ranges.</exception>
    private void Validate(SearchRecord search)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (string.IsNullOrWhiteSpace(search.IndexName))
        {
            throw new ArgumentException("IndexName must not be blank.", nameof(search));
        }
        if (indexManager.GetIndex(search.IndexName) is null)
        {
            throw new ArgumentException($"Lucene index '{search.IndexName}' does not exist.", nameof(search));
        }
        if (search.Endpoint is { } endpoint && (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > SearchEventInfo.EndpointMaxLength))
        {
            throw new ArgumentException($"Endpoint must not be blank or longer than {SearchEventInfo.EndpointMaxLength} characters; leave it null for a page search.", nameof(search));
        }
        if (search.LanguageName is { } language && (string.IsNullOrWhiteSpace(language) || language.Length > SearchEventInfo.LanguageNameMaxLength))
        {
            throw new ArgumentException($"LanguageName must not be blank or longer than {SearchEventInfo.LanguageNameMaxLength} characters; leave it null for a search of every language.", nameof(search));
        }
        if (search.SearchId == Guid.Empty)
        {
            throw new ArgumentException("SearchId must not be an empty GUID.", nameof(search));
        }
        if (search.DidYouMeanOf == Guid.Empty)
        {
            throw new ArgumentException("DidYouMeanOf must not be an empty GUID.", nameof(search));
        }
        if (search.Sequence is { } sequence)
        {
            if (search.SearchId is null)
            {
                throw new ArgumentException("Sequence needs a SearchId; a search without an id always starts at sequence 1.", nameof(search));
            }

            ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1, nameof(SearchRecord.Sequence));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(search.Page, 1, nameof(SearchRecord.Page));
        ArgumentOutOfRangeException.ThrowIfLessThan(search.PageSize, 1, nameof(SearchRecord.PageSize));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(search.PageSize, SearchExecutor.MaxPageSize, nameof(SearchRecord.PageSize));
        ArgumentOutOfRangeException.ThrowIfNegative(search.FacetFilterCount, nameof(SearchRecord.FacetFilterCount));
        if (search.TotalHits is { } totalHits)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(totalHits, nameof(SearchRecord.TotalHits));
        }
        if (search.Elapsed is { } elapsed)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero, nameof(SearchRecord.Elapsed));
        }
    }

    /// <summary>Cuts <paramref name="value"/> to the column length.</summary>
    private static string Truncate(string value, int maxLength) => value.Length > maxLength ? value[..maxLength] : value;
}
