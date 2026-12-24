using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Segments;

/// <summary>
/// Decides which enabled report segments a recorded search belongs to. Segments are matched like rules: built-in conditions first, then
/// developers' conditions under one time budget for the whole search. A segment whose condition throws, is unregistered or runs out of the budget
/// does not match; the search is still recorded.
/// </summary>
/// <param name="segments">Kentico provider of segment rows.</param>
/// <param name="cache">Caches the parsed enabled segments until a segment changes.</param>
/// <param name="services">Resolves the rule types, the scope custom conditions run in, and the visitor's contact groups and membership.</param>
/// <param name="options">Supplies <see cref="SuiteAnalyticsOptions.SegmentBudget"/>.</param>
/// <param name="timeProvider">The clock of validity checks and the budget.</param>
/// <param name="logger">Receives throttled warnings that name types and segment IDs only, never the search or the visitor.</param>
internal class SegmentEvaluator(
    IInfoProvider<SegmentInfo> segments,
    IProgressiveCache cache,
    IServiceProvider services,
    IOptions<SuiteAnalyticsOptions> options,
    TimeProvider timeProvider,
    ILogger<SegmentEvaluator> logger)
{
    // Stands in for a segment's actions: the rule reader needs one, and an empty custom data action changes nothing.
    private const string NoActions = """{"userData":{}}""";

    private readonly LogThrottle failureThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    private readonly LogThrottle skipThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>The IDs of the enabled segments the search matches.</summary>
    /// <param name="request">The search; an admin search or a preview matches none and reads nothing.</param>
    /// <returns>Ascending IDs joined by commas, such as "3,7"; null when none matches or the segments can't be read (logged, throttled).</returns>
    public string? Match(SuiteSearchRequest request)
    {
        if (request.IsAdminSearch || request.IsPreview)
        {
            return null;
        }

        try
        {
            var enabled = Enabled();
            if (enabled.Count == 0)
            {
                return null;
            }

            var input = RuleInput.Of(request, timeProvider.GetUtcNow().UtcDateTime, services);
            // Segments belong to no index, so each is matched as a rule of the searched one.
            IReadOnlyList<RuleDefinition> rules = [.. enabled.Select(segment => segment with { IndexName = request.IndexName })];
            var outcome = RuleEngine.Evaluate(rules, input);
            if (outcome.UnevaluatedRuleIds.Count > 0)
            {
                // Segments have no actions and no index-bound conditions, so the evaluator never reads the index it is handed.
                outcome = new RuleEvaluator(
                    rules,
                    input,
                    request.LanguageName,
                    outcome,
                    services.GetRequiredService<RuleTypeRegistry>(),
                    services.GetRequiredService<IServiceScopeFactory>(),
                    options.Value.SegmentBudget,
                    timeProvider,
                    services.GetService<IHttpContextAccessor>()?.HttpContext?.RequestAborted ?? CancellationToken.None,
                    WarnSkipped,
                    RuleEvaluator.MaxFieldValues,
                    RuleEvaluator.MaxFieldChars,
                    _ => { },
                    RuleEvaluator.AbandonedCalls.Shared,
                    () => { }).Finish(null!, null!, null);
            }

            return outcome.FiredRuleIds.Count == 0 ? null : string.Join(',', outcome.FiredRuleIds.Order().Take(SegmentInfo.MaxEnabled));
        }
        catch (Exception exception)
        {
            if (failureThrottle.ShouldLog())
            {
                logger.LogWithoutText(LogLevel.Warning, exception, "Lucene Suite could not match report segments; the search was recorded without segments (further failures suppressed for a minute).");
            }

            return null;
        }
    }

    /// <summary>The enabled segments as rules, cached until a segment changes; unreadable ones and ones with an index-bound condition are left out.</summary>
    /// <returns>The segments, each with its segment ID as the rule ID.</returns>
    protected virtual IReadOnlyList<RuleDefinition> Enabled() =>
        cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{SegmentInfo.OBJECT_TYPE}|all");
                return Load();
            },
            new CacheSettings(10, "lucenesuite", "segments", "enabled"));

    /// <summary>
    /// Reads and parses the first <see cref="SegmentInfo.MaxEnabled"/> enabled segments, lowest ID first; logs a warning naming the IDs of the
    /// others when more are enabled (the admin refuses that, but a CI/CD restore or direct database write can do it).
    /// </summary>
    /// <returns>The readable segments without index-bound conditions.</returns>
    private List<RuleDefinition> Load()
    {
        var enabled = segments.Get().WhereTrue(nameof(SegmentInfo.Enabled))
            .Columns(nameof(SegmentInfo.SegmentID), nameof(SegmentInfo.Conditions))
            .OrderBy(nameof(SegmentInfo.SegmentID))
            .TopN(SegmentInfo.MaxEnabled)
            .ToList();
        if (enabled.Count == SegmentInfo.MaxEnabled)
        {
            var ignored = segments.Get().WhereTrue(nameof(SegmentInfo.Enabled))
                .WhereGreaterThan(nameof(SegmentInfo.SegmentID), enabled[^1].SegmentID)
                .Column(nameof(SegmentInfo.SegmentID))
                .OrderBy(nameof(SegmentInfo.SegmentID))
                .GetListResult<int>();
            if (ignored.Count > 0)
            {
                logger.LogWarning(
                    "Lucene Suite matches at most {Max} enabled report segments, lowest ID first; segments {SegmentIds} are enabled but not matched.",
                    SegmentInfo.MaxEnabled,
                    string.Join(',', ignored));
            }
        }

        return [.. enabled.Select(segment => Parse(segment.SegmentID, segment.Conditions)).OfType<RuleDefinition>()];
    }

    /// <summary>A segment's conditions as a rule whose ID is the segment's.</summary>
    /// <param name="segmentId">The segment.</param>
    /// <param name="conditions">Its stored conditions JSON.</param>
    /// <returns>
    /// The rule; null when the conditions can't be read, or hold a condition that needs the searched index (the admin refuses it, but one restored
    /// from CI/CD could hold it).
    /// </returns>
    internal static RuleDefinition? Parse(int segmentId, string conditions) =>
        RuleSerializer.Parse(new RuleMetadata(segmentId, "segment", 1, Publication.Always), conditions, NoActions).Definition is { } definition
        && !definition.Groups.Any(group => group.Typed.Any(entry => string.Equals(entry.Type, RulePresets.QueryMatchesField, StringComparison.OrdinalIgnoreCase)))
            ? definition
            : null;

    /// <summary>Logs a segment left unmatched because of a condition, at most once a minute, naming only the segment ID, type, reason and exception type.</summary>
    /// <param name="skipped">The skipped segment, as a rule.</param>
    /// <param name="failure">Full name of the exception type that caused the skip, or null.</param>
    private void WarnSkipped(SuiteSkippedRule skipped, string? failure)
    {
        if (skipThrottle.ShouldLog())
        {
            logger.LogWarning(
                "Lucene Suite left report segment {SegmentId} unmatched because of condition {Type} (reason: {Reason}, exception: {ExceptionType}) (further warnings suppressed for a minute).",
                skipped.RuleId,
                skipped.Type,
                skipped.Reason,
                failure ?? "none");
        }
    }
}
