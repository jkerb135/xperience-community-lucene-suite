using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// Drains <see cref="SearchEventQueue"/> into bulk inserts of <see cref="SearchEventInfo"/> and <see cref="SearchInteractionInfo"/>; failed batches are logged and discarded.
/// Kentico starts it after the application is initialized, restarts it after an uncaught exception, and keeps it stopped in read-only mode.
/// </summary>
internal sealed class SearchEventWriter : ApplicationLifecycleBackgroundService
{
    /// <summary>Delay before Kentico restarts the writer after an uncaught exception.</summary>
    internal const int RestartDelayMilliseconds = 5_000;

    private const int BulkCopyTimeoutSeconds = 30;
    private const int ShutdownBulkCopyTimeoutSeconds = 5;

    private readonly SearchEventQueue queue;
    private readonly IServiceProvider serviceProvider;
    private readonly IOptions<SuiteSearchOptions> options;
    private readonly ILogger<SearchEventWriter> logger;
    private readonly LogThrottle failureThrottle;
    private readonly LogThrottle interactionFailureThrottle;
    private readonly LogThrottle dropThrottle;
    private long reportedDropped;
    private long reportedDroppedInteractions;

    /// <summary>Creates the writer and turns on Kentico's restart after an uncaught exception.</summary>
    public SearchEventWriter(
        SearchEventQueue queue,
        IServiceProvider serviceProvider,
        IOptions<SuiteSearchOptions> options,
        TimeProvider timeProvider,
        ILogger<SearchEventWriter> logger)
    {
        this.queue = queue;
        this.serviceProvider = serviceProvider;
        this.options = options;
        this.logger = logger;
        failureThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        interactionFailureThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        dropThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        ShouldRestart = true;
        RestartDelay = RestartDelayMilliseconds;
    }

    /// <summary>Writes queued events in batches until shutdown, then writes what is still queued with a short bulk-copy timeout.</summary>
    protected override async Task ExecuteInternal(CancellationToken stoppingToken)
    {
        var analytics = options.Value.Analytics;
        int batchSize = Math.Max(1, analytics.BatchSize);
        var batch = new List<AnalyticsEvent>(batchSize);

        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                using (var window = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
                {
                    window.CancelAfter(analytics.FlushInterval);
                    try
                    {
                        while (batch.Count < batchSize)
                        {
                            if (queue.Reader.TryRead(out var item))
                            {
                                batch.Add(item);
                            }
                            else if (!await queue.Reader.WaitToReadAsync(window.Token).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Flush interval elapsed with a partial batch.
                    }
                }

                Write(batch, BulkCopyTimeoutSeconds);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            while (queue.Reader.TryRead(out var item))
            {
                batch.Add(item);
            }

            Write(batch, ShutdownBulkCopyTimeoutSeconds);
        }
    }

    private void Write(List<AnalyticsEvent> batch, int timeoutSeconds)
    {
        ReportDrops();
        try
        {
            var settings = new BulkInsertSettings { BulkCopyTimeout = timeoutSeconds };
            var searches = batch.OfType<SearchEvent>().Select(ToInfo).ToList();
            if (searches.Count > 0)
            {
                Insert(searches, settings, failureThrottle, "search events");
            }

            var interactions = batch.OfType<SearchInteractionEvent>().Select(ToInfo).ToList();
            if (interactions.Count > 0)
            {
                Insert(interactions, settings, interactionFailureThrottle, "search interactions");
            }
        }
        finally
        {
            batch.Clear();
        }
    }

    private void Insert<TInfo>(List<TInfo> infos, BulkInsertSettings settings, LogThrottle throttle, string kind)
        where TInfo : AbstractInfoBase<TInfo>, new()
    {
        try
        {
            serviceProvider.GetRequiredService<IInfoProvider<TInfo>>().BulkInsert(infos, settings);
        }
        catch (Exception exception)
        {
            if (throttle.ShouldLog())
            {
                logger.LogError(exception, "Lucene Suite could not write {Count} {Kind}; the batch was discarded (further failures suppressed for a minute).", infos.Count, kind);
            }
        }
    }

    private void ReportDrops()
    {
        long dropped = queue.Dropped;
        long droppedInteractions = queue.DroppedInteractions;
        long newlyDropped = dropped - reportedDropped;
        if (newlyDropped > 0 && dropThrottle.ShouldLog())
        {
            long newlyDroppedInteractions = droppedInteractions - reportedDroppedInteractions;
            reportedDropped = dropped;
            reportedDroppedInteractions = droppedInteractions;
            logger.LogWarning(
                "Lucene Suite dropped {Count} analytics events ({Searches} search events, {Interactions} interactions) because the capture queue was full.",
                newlyDropped,
                newlyDropped - newlyDroppedInteractions,
                newlyDroppedInteractions);
        }
    }

    private static SearchEventInfo ToInfo(SearchEvent e) => new()
    {
        SearchId = e.SearchId,
        Sequence = e.Sequence,
        SessionId = e.SessionId,
        ReceivedUtc = e.ReceivedUtc,
        IndexName = e.IndexName,
        QueryText = e.QueryText,
        Page = e.Page,
        PageSize = e.PageSize,
        FacetFilterCount = e.FacetFilterCount,
        ResultCount = e.ResultCount,
        LatencyMs = e.LatencyMs,
        IsSubmit = e.IsSubmit,
        Origin = e.Origin,
        DidYouMeanText = e.DidYouMeanText,
        DidYouMeanSource = e.DidYouMeanSource,
        DidYouMeanOf = e.DidYouMeanOf,
        Endpoint = e.Endpoint,
        LanguageName = e.LanguageName,
        TestGuid = e.TestGuid,
        VariantKey = e.VariantKey,
        SegmentIds = e.SegmentIds,
    };

    private static SearchInteractionInfo ToInfo(SearchInteractionEvent e) => new()
    {
        SearchId = e.SearchId,
        Sequence = e.Sequence,
        ItemGuid = e.ItemGuid,
        Position = e.Position,
        Type = e.Type,
        EventId = e.EventId,
        SessionId = e.SessionId,
        ReceivedUtc = e.ReceivedUtc,
    };
}
