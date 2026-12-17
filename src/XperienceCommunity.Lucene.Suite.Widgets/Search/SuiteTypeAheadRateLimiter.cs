using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>
/// Per-IP limit shared by every search endpoint mapped with <see cref="SuiteSearchEndpointOptions.UseTypeAhead"/>
/// (<see cref="SuiteWidgetsOptions.TypeAheadPerMinute"/>), separate from the search page's limit, so fast typing never uses up the search page's budget.
/// </summary>
/// <param name="options">Supplies the limit.</param>
/// <param name="timeProvider">Times the warning throttle.</param>
/// <param name="logger">Receives rejection warnings.</param>
internal sealed class SuiteTypeAheadRateLimiter(IOptions<SuiteWidgetsOptions> options, TimeProvider timeProvider, ILogger<SuiteTypeAheadRateLimiter> logger)
    : SuitePerIpRateLimiter(options.Value.TypeAheadPerMinute, "typeahead", "type-ahead searches", nameof(SuiteWidgetsOptions.TypeAheadPerMinute), timeProvider, logger);
