using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Widgets.Suggestions;

/// <summary>Per-IP limit of the suggest endpoint (<see cref="SuiteWidgetsOptions.SuggestionsPerMinute"/>), separate from the events and search limits.</summary>
/// <param name="options">Supplies the limit.</param>
/// <param name="timeProvider">Times the warning throttle.</param>
/// <param name="logger">Receives rejection warnings.</param>
internal sealed class SuiteSuggestRateLimiter(IOptions<SuiteWidgetsOptions> options, TimeProvider timeProvider, ILogger<SuiteSuggestRateLimiter> logger)
    : SuitePerIpRateLimiter(options.Value.SuggestionsPerMinute, "suggestions", "suggestions", nameof(SuiteWidgetsOptions.SuggestionsPerMinute), timeProvider, logger);
