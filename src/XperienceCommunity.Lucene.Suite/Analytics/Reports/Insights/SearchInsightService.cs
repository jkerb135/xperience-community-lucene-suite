using System.Globalization;

using CMS.Base;
using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Analytics.Reports.Insights;

/// <summary>Ranked findings computed on read from <see cref="SearchDailyInfo"/>; writes nothing. Performs no authorization: callers gate on Site search View and validate the index.</summary>
internal sealed class SearchInsightService(
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<RuleInfo> ruleInfos,
    SearchReportService reports,
    DailyRollupStore store,
    RuleProvider ruleProvider,
    SynonymProvider synonymProvider,
    IndexSettingsProvider indexSettings,
    IOptions<SuiteSearchOptions> options,
    TimeProvider clock,
    ILogger<SearchInsightService> logger)
{
    private const string FromParameter = "@InsightFrom";
    private const string PreviousPrefix = "Previous";

    private static readonly string[] CurrentColumns =
    [
        nameof(SearchDailyInfo.Searches), nameof(SearchDailyInfo.ZeroResultSearches), nameof(SearchDailyInfo.ClickedSearches),
        nameof(SearchDailyInfo.Clicks), nameof(SearchDailyInfo.ClickPositionSum),
        .. Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(i => $"LatencyBucket{i}"),
    ];

    private static readonly string[] PreviousColumns =
        [nameof(SearchDailyInfo.Searches), nameof(SearchDailyInfo.ZeroResultSearches), nameof(SearchDailyInfo.ClickedSearches)];

    private readonly LogThrottle annotationThrottle = new(clock, TimeSpan.FromMinutes(1));

    /// <summary>The report service the findings are read with; its range checks and language lists apply to them too.</summary>
    internal SearchReportService Reports => reports;

    /// <summary>
    /// Ranked findings over the range, from the searches of <paramref name="source"/> and <paramref name="languageName"/>, annotated with the
    /// synonyms that already apply and the rules that already target the query.
    /// </summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="source">The searches counted; the queries considered are the surfaced ones, decided over every source and language.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The report; rule and synonym failures are logged and flagged rather than thrown.</returns>
    /// <exception cref="ArgumentException">When the range or language is invalid.</exception>
    public InsightReport Insights(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = reports.Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        var settings = options.Value.Analytics.Insights;
        var (_, previousIsPartial) = reports.PreviousPeriod(range);
        var (rows, truncated) = Aggregate(range);
        var (findings, omitted) = InsightEngine.Evaluate(rows, settings, !previousIsPartial);
        var (annotated, failed) = Annotate(range.IndexName, findings);
        return new InsightReport(annotated, omitted, rows.Count, truncated, store.ReadWatermark(), previousIsPartial, failed);
    }

    /// <summary>Surfaced, non-browse queries with at least MinSearches in the range, source and language, most searched first, at most MaxQueries.</summary>
    internal (IReadOnlyList<InsightRow> Rows, bool Truncated) Aggregate(ReportRange range)
    {
        int maxQueries = options.Value.Analytics.Insights.MaxQueries;
        var rows = AggregateQuery(range).GetDataContainerResult().Select(row => ToRow(row)).ToList();
        bool truncated = rows.Count > maxQueries;
        return (truncated ? rows[..maxQueries] : rows, truncated);
    }

    /// <summary>One grouped query over the range and the previous period, split by conditional sums on <c>[Day] &gt;= @InsightFrom</c>.</summary>
    internal ObjectQuery<SearchDailyInfo> AggregateQuery(ReportRange range)
    {
        var settings = options.Value.Analytics.Insights;
        const string searches = nameof(SearchDailyInfo.Searches);
        // Column expressions are SQL text: they hold only constant column names, the parameter name and validated ints.
        var query = range.Apply(daily.Get()
            .TopN(settings.MaxQueries + 1)
            .Columns(
            [
                new QueryColumn(nameof(SearchDailyInfo.QueryText)),
                .. CurrentColumns.Select(column => Sum($"CASE WHEN [Day] >= {FromParameter} THEN [{column}] ELSE 0 END", column)),
                .. PreviousColumns.Select(column => Sum($"CASE WHEN [Day] < {FromParameter} THEN [{column}] ELSE 0 END", PreviousPrefix + column)),
            ])
            .WhereEquals(nameof(SearchDailyInfo.IndexName), range.IndexName)
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.Previous.From))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.To))
            .WhereNotEmpty(nameof(SearchDailyInfo.QueryText))
            .WhereIn(nameof(SearchDailyInfo.QueryText), Surfacing.Query(daily, range.IndexName, options.Value.Analytics.Surfacing, range.ExcludedSources)))
            .GroupBy(nameof(SearchDailyInfo.QueryText))
            // A segment's query also needs the segment minimum, so a finding never names a query too few of the segment's searches share.
            .Having(string.Create(CultureInfo.InvariantCulture, $"SUM(CASE WHEN [Day] >= {FromParameter} THEN [{searches}] ELSE 0 END) >= {Math.Max(settings.MinSearches, range.MinRowSearches)}"))
            .OrderByDescending(searches)
            .OrderByAscending(nameof(SearchDailyInfo.QueryText));
        query.EnsureParameters().Add(FromParameter, RollupScheduler.Midnight(range.From));
        return query;
    }

    private static IQueryColumn Sum(string expression, string alias) => new AggregatedColumn(AggregationType.Sum, expression).As(alias);

    private static InsightRow ToRow(IDataContainer row)
    {
        long Get(string column) => ValidationHelper.GetLong(row.GetValue(column), 0, CultureInfo.InvariantCulture);
        var buckets = Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(i => Get($"LatencyBucket{i}")).ToArray();
        return new InsightRow(
            ValidationHelper.GetString(row.GetValue(nameof(SearchDailyInfo.QueryText)), string.Empty, CultureInfo.InvariantCulture),
            Get(nameof(SearchDailyInfo.Searches)),
            Get(nameof(SearchDailyInfo.ZeroResultSearches)),
            Get(nameof(SearchDailyInfo.ClickedSearches)),
            Get(nameof(SearchDailyInfo.Clicks)),
            Get(nameof(SearchDailyInfo.ClickPositionSum)),
            LatencyPercentiles.Of(buckets, 0.95m),
            Get(PreviousPrefix + nameof(SearchDailyInfo.Searches)),
            Get(PreviousPrefix + nameof(SearchDailyInfo.ZeroResultSearches)),
            Get(PreviousPrefix + nameof(SearchDailyInfo.ClickedSearches)),
            buckets);
    }

    /// <summary>Whether the rule's groups match whatever is searched, counting a condition that asks for nothing as matching.</summary>
    /// <param name="rule">The rule.</param>
    private static bool FiresOnEverySearch(RuleDefinition rule) =>
        !RuleEngine.HasTypedEntries(rule) && RuleEngine.Matches(rule, condition => condition is { Pattern: null, Facets.Count: 0, ContactGroups: null });

    /// <summary>Adds the synonyms that apply to each finding's query and the rules that target it; rules that fire on every search are left out.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="findings">The findings.</param>
    /// <returns>The findings with their fixes; unchanged, with <c>Failed</c> set, when rules or synonyms could not be loaded or evaluated (logged).</returns>
    private (IReadOnlyList<InsightFinding> Findings, bool Failed) Annotate(string indexName, IReadOnlyList<InsightFinding> findings)
    {
        if (findings.Count == 0)
        {
            return (findings, false);
        }

        try
        {
            var synonyms = synonymProvider.GetSynonyms(indexName);
            // A rule that fires on every search would be listed under every finding and bury the ones that target its query.
            var rules = ruleProvider.GetRules(indexName).Where(rule => !FiresOnEverySearch(rule)).ToList();
            // Annotations expand synonyms the way the index's searches do.
            int maxExpansions = indexSettings.GetOrDefaults(indexName).SynonymMaxExpansions;
            var now = clock.GetUtcNow().UtcDateTime;
            var empty = new Dictionary<string, IReadOnlyList<string>>();
            var noGroups = new Lazy<IReadOnlySet<string>>(() => new HashSet<string>());
            var noMember = new Lazy<bool>(() => false);
            // Facet, contact group and member conditions cannot match without facets, a contact or a member, so such rules never show as firing.
            var byText = findings.Select(finding => finding.QueryText).Distinct(StringComparer.Ordinal).ToDictionary(
                text => text,
                text => (
                    Synonyms: SynonymEngine.Expand(synonyms, text, maxExpansions).Applied.Select(applied => applied.SynonymId).Distinct().Order().ToList(),
                    Rules: RuleEngine.Evaluate(rules, new RuleInput(indexName, text, empty, noGroups, now, noMember, noGroups)).FiredRuleIds),
                StringComparer.Ordinal);

            var firedIds = byText.Values.SelectMany(value => value.Rules).Distinct().ToList();
            var names = firedIds.Count == 0
                ? []
                : ruleInfos.Get()
                    .WhereIn(nameof(RuleInfo.RuleID), firedIds)
                    .Columns(nameof(RuleInfo.RuleID), nameof(RuleInfo.DisplayName))
                    .GetEnumerableTypedResult()
                    .ToDictionary(rule => rule.RuleID, rule => rule.DisplayName);

            return (findings.Select(finding =>
            {
                var (synonymIds, ruleIds) = byText[finding.QueryText];
                return finding with
                {
                    AppliedSynonymIds = synonymIds,
                    FiredRules = ruleIds.Select(id => new InsightRule(id, names.GetValueOrDefault(id, string.Empty))).ToList(),
                };
            }).ToList(), false);
        }
        catch (Exception exception)
        {
            if (annotationThrottle.ShouldLog())
            {
                // Rules and synonyms run over logged search text, which their exception messages may quote, so only the type is logged.
                logger.LogWithoutText(LogLevel.Warning, exception, "Lucene Suite could not load or evaluate rules or synonyms for the insights of index {Index}; findings are listed without them (further failures suppressed for a minute).", indexName);
            }

            return (findings, true);
        }
    }
}
