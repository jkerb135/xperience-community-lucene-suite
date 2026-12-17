using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Widgets.Events;

/// <summary>Per-IP limit of the events endpoint (<see cref="SuiteWidgetsOptions.EventsPerMinute"/>), separate from the suggest and search limits.</summary>
/// <param name="options">Supplies the limit.</param>
/// <param name="timeProvider">Times the warning throttle.</param>
/// <param name="logger">Receives rejection warnings.</param>
internal sealed class SuiteEventsRateLimiter(IOptions<SuiteWidgetsOptions> options, TimeProvider timeProvider, ILogger<SuiteEventsRateLimiter> logger)
    : SuitePerIpRateLimiter(options.Value.EventsPerMinute, "events", "events", nameof(SuiteWidgetsOptions.EventsPerMinute), timeProvider, logger);
