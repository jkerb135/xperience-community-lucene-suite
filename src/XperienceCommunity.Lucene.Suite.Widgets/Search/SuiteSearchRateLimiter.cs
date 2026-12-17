using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Per-IP limit shared by every mapped search endpoint (<see cref="SuiteWidgetsOptions.SearchesPerMinute"/>), separate from the events and suggest limits.</summary>
/// <param name="options">Supplies the limit.</param>
/// <param name="timeProvider">Times the warning throttle.</param>
/// <param name="logger">Receives rejection warnings.</param>
internal sealed class SuiteSearchRateLimiter(IOptions<SuiteWidgetsOptions> options, TimeProvider timeProvider, ILogger<SuiteSearchRateLimiter> logger)
    : SuitePerIpRateLimiter(options.Value.SearchesPerMinute, "searches", "searches", nameof(SuiteWidgetsOptions.SearchesPerMinute), timeProvider, logger);
