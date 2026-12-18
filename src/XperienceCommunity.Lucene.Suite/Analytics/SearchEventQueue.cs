using System.Threading.Channels;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>An analytics event waiting to be written.</summary>
internal abstract record AnalyticsEvent;

/// <summary>A captured search, already scrubbed and length-checked, waiting to be written.</summary>
/// <remarks>
/// <see cref="DidYouMeanText"/> and <see cref="DidYouMeanSource"/> describe the suggestion this search showed (both null when none);
/// <see cref="DidYouMeanOf"/> is the id of the search whose suggestion started this one; <see cref="Endpoint"/> is the search's source (null for pages);
/// <see cref="LanguageName"/> is the content language the search was limited to (null for every language).
/// They map to the <see cref="SearchEventInfo"/> columns of the same names.
/// </remarks>
internal sealed record SearchEvent(
    Guid SearchId,
    int Sequence,
    Guid? SessionId,
    DateTime ReceivedUtc,
    string IndexName,
    string QueryText,
    int Page,
    int PageSize,
    int FacetFilterCount,
    int? ResultCount,
    int? LatencyMs,
    bool IsSubmit,
    SearchEventOrigin Origin,
    string? DidYouMeanText = null,
    int? DidYouMeanSource = null,
    Guid? DidYouMeanOf = null,
    string? Endpoint = null,
    string? LanguageName = null,
    Guid? TestGuid = null,
    string? VariantKey = null,
    string? SegmentIds = null) : AnalyticsEvent;

/// <summary>A validated click or conversion waiting to be written.</summary>
internal sealed record SearchInteractionEvent(
    Guid SearchId,
    int Sequence,
    Guid ItemGuid,
    int? Position,
    SearchInteractionType Type,
    Guid EventId,
    Guid? SessionId,
    DateTime ReceivedUtc) : AnalyticsEvent;

/// <summary>Bounded in-memory buffer between the search path and <see cref="SearchEventWriter"/>; drops when full and accepts nothing while Kentico runs in read-only mode.</summary>
internal sealed class SearchEventQueue
{
    private readonly Channel<AnalyticsEvent> channel;
    private readonly ReadOnlyModeGuard readOnlyMode;
    private long dropped;
    private long droppedInteractions;

    /// <summary>Creates the buffer with the configured capacity.</summary>
    /// <param name="options">Supplies the queue capacity.</param>
    /// <param name="readOnlyMode">Asked on every enqueue, since Kentico can switch read-only mode while the application runs.</param>
    public SearchEventQueue(IOptions<SuiteSearchOptions> options, ReadOnlyModeGuard readOnlyMode)
    {
        this.readOnlyMode = readOnlyMode;
        channel = Channel.CreateBounded<AnalyticsEvent>(
            new BoundedChannelOptions(Math.Max(1, options.Value.Analytics.QueueCapacity))
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
            },
            // With DropWrite, TryWrite still returns true for a dropped item; this callback is the only signal.
            item =>
            {
                Interlocked.Increment(ref dropped);
                if (item is SearchInteractionEvent)
                {
                    Interlocked.Increment(ref droppedInteractions);
                }
            });
    }

    /// <summary>Total events (searches and interactions) dropped because the buffer was full.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Interaction events among <see cref="Dropped"/>.</summary>
    public long DroppedInteractions => Interlocked.Read(ref droppedInteractions);

    public ChannelReader<AnalyticsEvent> Reader => channel.Reader;

    /// <summary>Enqueues without blocking. In read-only mode the event is discarded without counting as a drop: the writer is stopped and the database refuses writes, so the event could never be stored.</summary>
    public void Enqueue(AnalyticsEvent analyticsEvent)
    {
        if (readOnlyMode.IsReadOnly)
        {
            return;
        }

        channel.Writer.TryWrite(analyticsEvent);
    }
}

/// <summary>Lets one log entry through per interval.</summary>
internal sealed class LogThrottle(TimeProvider timeProvider, TimeSpan interval)
{
    private long nextTicks;

    public bool ShouldLog()
    {
        long now = timeProvider.GetUtcNow().UtcTicks;
        long next = Interlocked.Read(ref nextTicks);
        return now >= next && Interlocked.CompareExchange(ref nextTicks, now + interval.Ticks, next) == next;
    }
}
