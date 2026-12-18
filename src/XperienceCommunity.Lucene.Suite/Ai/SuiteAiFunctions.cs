using System.ComponentModel;
using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Reports.Insights;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Ai;

/// <summary>
/// Functions a chat model can call to read an index's search reports, insights, synonyms, stopwords and rules. Query texts are returned with
/// emails and long numbers masked, and segment reports hide rare rows as the admin does. Registered by AddLuceneSuite as a singleton.
/// </summary>
/// <remarks>
/// It checks no permissions: a host exposes <see cref="Functions"/> only to users with the Suite's admin access. The typed methods throw
/// <see cref="ArgumentException"/> for input that is not valid; the <see cref="Functions"/> return a <see cref="SuiteAiError"/> instead.
/// </remarks>
public sealed class SuiteAiFunctions
{
    /// <summary>Most rows a report function returns.</summary>
    internal const int MaxTake = 50;

    /// <summary>Most synonyms or rules a list function returns.</summary>
    internal const int MaxListed = 200;

    private const string IndexText = "Index name, as list_indexes returns it.";
    private const string FromText = "First UTC day of the range, yyyy-MM-dd.";
    private const string ToText = "Last UTC day of the range, yyyy-MM-dd; not after today. The range may span at most the report retention (90 days by default).";
    private const string LanguageText = "Content language code name, to count only searches in that language; omit for every language.";
    private const string SegmentText = "Segment ID from list_indexes, to count only that segment's searches; omit for all searches.";
    private const string TakeText = "How many rows to return, 1 to 50.";

    private readonly ILuceneIndexManager indexes;
    private readonly SearchReportService reports;
    private readonly SearchInsightService insights;
    private readonly SuiteItemLookup items;
    private readonly IndexSettingsProvider indexSettings;
    private readonly ISuiteRuleService ruleService;
    private readonly IInfoProvider<SynonymInfo> synonyms;
    private readonly IInfoProvider<StopwordSetInfo> stopwordSets;
    private readonly IInfoProvider<SegmentInfo> segments;

    /// <summary>Creates the functions over the Suite's services.</summary>
    /// <param name="indexes">Kentico Lucene's indexes.</param>
    /// <param name="reports">The search reports.</param>
    /// <param name="insights">The search insights.</param>
    /// <param name="items">Resolves clicked items to their titles.</param>
    /// <param name="indexSettings">Each index's effective settings.</param>
    /// <param name="ruleService">Reads rules.</param>
    /// <param name="synonyms">The synonym table.</param>
    /// <param name="stopwordSets">The stopword set table.</param>
    /// <param name="segments">The segment table.</param>
    internal SuiteAiFunctions(
        ILuceneIndexManager indexes,
        SearchReportService reports,
        SearchInsightService insights,
        SuiteItemLookup items,
        IndexSettingsProvider indexSettings,
        ISuiteRuleService ruleService,
        IInfoProvider<SynonymInfo> synonyms,
        IInfoProvider<StopwordSetInfo> stopwordSets,
        IInfoProvider<SegmentInfo> segments)
    {
        (this.indexes, this.reports, this.insights, this.items, this.indexSettings) = (indexes, reports, insights, items, indexSettings);
        (this.ruleService, this.synonyms, this.stopwordSets, this.segments) = (ruleService, synonyms, stopwordSets, segments);
        Functions =
        [
            Function(nameof(ListIndexes), "list_indexes",
                "Lists the Lucene indexes (name, languages, ranking method, searched fields with weights, typo tolerance) and the report segments (ID, name). Call it first: the other functions take an index name and a segment ID from it."),
            Function(nameof(SearchOverview), "search_overview",
                "Totals of an index's searches over a UTC date range: searches, no-result searches and rate, click-through rate, conversion rate, average click position, Did you mean suggestions shown and the share that helped, and the searches of the previous range of the same length. Rates are fractions from 0 to 1."),
            Function(nameof(TopSearches), "top_searches",
                "The queries of an index over a UTC date range, with searches, no-result searches, click-through rate, average click position and median and 95th percentile response times in milliseconds. Query texts are lower-cased with emails and long numbers masked as {email} and {number}; queries too rare to name are summed in otherSearches. Returns at most 50 rows."),
            Function(nameof(TopItems), "top_items",
                "The items most clicked from an index's searches over a UTC date range, with title, content type, clicked searches, conversions and average click position. Returns at most 50 rows."),
            Function(nameof(SearchInsights), "search_insights",
                "Queries of an index worth acting on over a UTC date range: content gaps (searches find nothing), relevance misses (results rarely clicked), buried answers (clicks on low positions), slow queries and regressions against the previous range, with their numbers and the rules and synonyms that already apply."),
            Function(nameof(ListSynonyms), "list_synonyms",
                "The synonyms of an index: kind (twoWay: every term finds the others; oneWay: the input also finds the terms), input, terms, and whether each is enabled and valid. Returns at most 200."),
            Function(nameof(ListStopwords), "list_stopwords",
                "The stopword sets of an index: name, whether enabled, and the words searches ignore."),
            Function(nameof(ListRulesAsync), "list_rules",
                "The search rules of an index by priority (lower runs first), in the JSON shape validate_rule takes: conditions in groups (query text, facet, contact group, signed-in member, member role and custom types) and actions (pin, hide, boost, custom data and custom types). Returns at most 200."),
        ];
    }

    /// <summary>The functions, for <c>ChatOptions.Tools</c> or an MCP server; each returns a <see cref="SuiteAiError"/> for input that is not valid.</summary>
    public IReadOnlyList<AIFunction> Functions { get; }

    /// <summary>Lists the Lucene indexes with their search settings, and the report segments.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The indexes and segments, by name; reads the settings and segments from the database.</returns>
    public SuiteAiIndexList ListIndexes(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var indexList = indexes.GetAllIndices()
            .OrderBy(index => index.IndexName, StringComparer.OrdinalIgnoreCase)
            .Select(index =>
            {
                var settings = indexSettings.GetOrDefaults(index.IndexName);
                return new SuiteAiIndex(
                    index.IndexName,
                    [.. index.LanguageNames],
                    settings.RankingMethod,
                    [.. settings.FieldWeights.Select(weight => new SuiteAiFieldWeight(weight.Key, weight.Value))],
                    settings.Typos.Enabled,
                    settings.SynonymMaxExpansions);
            })
            .ToList();
        var segmentList = segments.Get()
            .Columns(nameof(SegmentInfo.SegmentID), nameof(SegmentInfo.DisplayName), nameof(SegmentInfo.Enabled))
            .OrderBy(nameof(SegmentInfo.DisplayName))
            .GetEnumerableTypedResult()
            .Select(segment => new SuiteAiSegment(segment.SegmentID, segment.DisplayName, segment.Enabled))
            .ToList();
        return new SuiteAiIndexList(indexList, segmentList);
    }

    /// <summary>Sums an index's searches over a range, as the admin's search report overview does.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="language">A content language to count only its searches; null for every language.</param>
    /// <param name="segment">A segment ID to count only its searches; null for all searches.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The totals; reads the daily rollups.</returns>
    /// <exception cref="ArgumentException">When the index does not exist, or the range, language or segment is not valid.</exception>
    public SuiteAiOverview SearchOverview(
        [Description(IndexText)] string index,
        [Description(FromText)] DateOnly from,
        [Description(ToText)] DateOnly to,
        [Description(LanguageText)] string? language = null,
        [Description(SegmentText)] int? segment = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var overview = reports.Overview(Registered(index), from, to, languageName: language, segmentId: segment ?? 0);
        var current = overview.Current;
        return new SuiteAiOverview(
            current.Searches,
            current.ZeroResultSearches,
            current.NoResultRate,
            current.Ctr,
            current.ConversionRate,
            current.AvgClickPosition,
            current.DidYouMeanShownSearches,
            current.DidYouMeanHelpedRate,
            overview.Previous.Searches,
            overview.CompleteThrough);
    }

    /// <summary>Lists an index's queries over a range in the requested order, with their query texts masked.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="sort">searches, no_results, lowest_ctr, slowest or did_you_mean (only queries that showed a suggestion).</param>
    /// <param name="take">Rows wanted; clamped to 1..50.</param>
    /// <param name="language">A content language to count only its searches; null for every language.</param>
    /// <param name="segment">A segment ID to count only its searches; null for all searches.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The first rows; reads the daily rollups.</returns>
    /// <exception cref="ArgumentException">When the index does not exist, the sort is unknown, or the range, language or segment is not valid.</exception>
    public SuiteAiQueryPage TopSearches(
        [Description(IndexText)] string index,
        [Description(FromText)] DateOnly from,
        [Description(ToText)] DateOnly to,
        [Description("Order: searches (most first), no_results (most no-result searches first), lowest_ctr, slowest (by 95th percentile), or did_you_mean (only queries that showed a suggestion, most shown first).")] string sort = "searches",
        [Description(TakeText)] int take = 20,
        [Description(LanguageText)] string? language = null,
        [Description(SegmentText)] int? segment = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var querySort = Enum.GetValues<QuerySort>().Cast<QuerySort?>().FirstOrDefault(value => SnakeCase(value!.Value) == sort)
            ?? throw new ArgumentException($"Sort '{sort}' is unknown; use searches, no_results, lowest_ctr, slowest or did_you_mean.", nameof(sort));
        var page = reports.Queries(Registered(index), from, to, querySort, 0, Clamp(take), languageName: language, segmentId: segment ?? 0);
        return new SuiteAiQueryPage(
            [.. page.Rows.Select(row => new SuiteAiQuery(
                QueryScrubber.Mask(row.QueryText ?? string.Empty),
                row.Searches,
                row.ZeroResultSearches,
                row.Ctr,
                row.AvgClickPosition,
                row.LatencyP50?.Ms,
                row.LatencyP95?.Ms,
                row.DidYouMeanShownSearches,
                row.DidYouMeanText is { } text ? QueryScrubber.Mask(text) : null))],
            page.TotalCount,
            page.Other?.Searches ?? 0,
            page.CompleteThrough);
    }

    /// <summary>Lists the items most clicked from an index's searches over a range, with their titles in the index.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="take">Rows wanted; clamped to 1..50.</param>
    /// <param name="language">A content language to count only its searches; null for every language.</param>
    /// <param name="segment">A segment ID to count only its searches; null for all searches.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The items, most clicked searches first; reads the daily rollups and the index.</returns>
    /// <exception cref="ArgumentException">When the index does not exist, or the range, language or segment is not valid.</exception>
    public SuiteAiItemPage TopItems(
        [Description(IndexText)] string index,
        [Description(FromText)] DateOnly from,
        [Description(ToText)] DateOnly to,
        [Description(TakeText)] int take = 20,
        [Description(LanguageText)] string? language = null,
        [Description(SegmentText)] int? segment = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string indexName = Registered(index);
        var page = reports.TopItems(indexName, from, to, ItemSort.ClickedSearches, 0, Clamp(take), languageName: language, segmentId: segment ?? 0);
        var described = items.Describe(indexName, [.. page.Rows.Select(row => row.ItemGuid)]).ToDictionary(item => item.ItemGuid);
        return new SuiteAiItemPage(
            [.. page.Rows.Select(row => new SuiteAiItem(
                row.ItemGuid,
                described.GetValueOrDefault(row.ItemGuid)?.Title,
                described.GetValueOrDefault(row.ItemGuid)?.ContentType,
                row.ClickedSearches,
                row.Conversions,
                row.AvgClickPosition))],
            page.TotalCount);
    }

    /// <summary>Finds an index's queries worth acting on over a range, as the admin's insights do.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="language">A content language to count only its searches; null for every language.</param>
    /// <param name="segment">A segment ID to count only its searches; null for all searches.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The findings, most affected searches first; reads the daily rollups, rules and synonyms.</returns>
    /// <exception cref="ArgumentException">When the index does not exist, or the range, language or segment is not valid.</exception>
    public SuiteAiInsights SearchInsights(
        [Description(IndexText)] string index,
        [Description(FromText)] DateOnly from,
        [Description(ToText)] DateOnly to,
        [Description(LanguageText)] string? language = null,
        [Description(SegmentText)] int? segment = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var report = insights.Insights(Registered(index), from, to, languageName: language, segmentId: segment ?? 0);
        return new SuiteAiInsights(
            [.. report.Findings.Select(finding => new SuiteAiInsight(
                SnakeCase(finding.Kind),
                QueryScrubber.Mask(finding.QueryText),
                finding.Searches,
                finding.Affected,
                finding.NoResultRate,
                finding.Ctr,
                finding.AvgClickPosition,
                finding.LatencyP95?.Ms,
                finding.PreviousSearches,
                [.. finding.FiredRules.Select(rule => rule.Name)],
                finding.AppliedSynonymIds.Count > 0))],
            report.Considered,
            report.CompleteThrough);
    }

    /// <summary>Lists an index's synonyms, oldest first, valid or not.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most 200 synonyms; reads the synonym table.</returns>
    /// <exception cref="ArgumentException">When the index does not exist.</exception>
    public SuiteAiSynonymList ListSynonyms([Description(IndexText)] string index, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string indexName = Registered(index);
        var rows = synonyms.Get()
            .WhereEquals(nameof(SynonymInfo.IndexName), indexName)
            .OrderBy(nameof(SynonymInfo.SynonymID))
            .TopN(MaxListed + 1)
            .GetEnumerableTypedResult()
            .ToList();
        return new SuiteAiSynonymList([.. rows.Take(MaxListed).Select(Synonym)], rows.Count > MaxListed);
    }

    /// <summary>Lists an index's stopword sets by name.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The sets; reads the stopword set table.</returns>
    /// <exception cref="ArgumentException">When the index does not exist.</exception>
    public IReadOnlyList<SuiteAiStopwordSet> ListStopwords([Description(IndexText)] string index, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string indexName = Registered(index);
        return
        [
            .. stopwordSets.Get()
                .WhereEquals(nameof(StopwordSetInfo.IndexName), indexName)
                .OrderBy(nameof(StopwordSetInfo.Name))
                .GetEnumerableTypedResult()
                .Select(set => new SuiteAiStopwordSet(set.Name, set.Enabled, set.ToWords().Words ?? [])),
        ];
    }

    /// <summary>Lists an index's valid rules by priority, in the shape <c>validate_rule</c> takes.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most 200 rules; reads the rule table.</returns>
    /// <exception cref="ArgumentException">When the index does not exist.</exception>
    public async Task<SuiteAiRuleList> ListRulesAsync([Description(IndexText)] string index, CancellationToken cancellationToken = default)
    {
        var rules = await ruleService.ListAsync(Registered(index), cancellationToken);
        return new SuiteAiRuleList([.. rules.Take(MaxListed).Select(Rule)], rules.Count > MaxListed);
    }

    /// <summary>The index's registered name.</summary>
    /// <param name="index">The name as given; matched ignoring case.</param>
    /// <returns>The name as Kentico Lucene registered it.</returns>
    /// <exception cref="ArgumentException">When no index has the name.</exception>
    private string Registered(string index) =>
        !string.IsNullOrWhiteSpace(index) && indexes.GetIndex(index) is { } found
            ? found.IndexName
            : throw new ArgumentException($"Lucene index '{index}' does not exist; list_indexes returns the index names.", nameof(index));

    /// <summary>Clamps a requested row count to 1..<see cref="MaxTake"/>.</summary>
    private static int Clamp(int take) => Math.Clamp(take, 1, MaxTake);

    /// <summary>An enum value's snake_case name, as the functions name sorts and kinds.</summary>
    private static string SnakeCase<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>A stored synonym as a result; one that no longer validates keeps its kind and input, without terms.</summary>
    private static SuiteAiSynonym Synonym(SynonymInfo row) =>
        row.ToDefinition().Definition is { } definition
            ? new SuiteAiSynonym(row.Kind, definition.Input, definition.Terms, row.Enabled, Valid: true)
            : new SuiteAiSynonym(row.Kind, string.IsNullOrEmpty(row.Input) ? null : row.Input, [], row.Enabled, Valid: false);

    /// <summary>A rule as a result, its conditions and actions as type identifiers with settings JSON.</summary>
    private static SuiteAiRule Rule(SuiteRule rule) => new(
        rule.Guid,
        rule.IndexName,
        rule.Name,
        rule.Description,
        rule.Enabled,
        rule.Priority,
        rule.ValidFromUtc,
        rule.ValidUntilUtc,
        SnakeCase(rule.Match),
        [.. rule.Groups.Select(group => new SuiteAiRuleGroup(SnakeCase(group.Match), [.. group.Conditions.Select(condition => Entry(condition.Identifier, condition.Properties))]))],
        [.. rule.Actions.Select(action => Entry(action.Identifier, action.Properties))]);

    /// <summary>A condition or action as a type identifier and its settings as JSON; stored settings of an unregistered type are passed through.</summary>
    private static SuiteAiRuleEntry Entry(string? identifier, object? properties) => new(
        identifier ?? string.Empty,
        properties switch
        {
            null => null,
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(properties, properties.GetType(), RuleSerializer.Options),
        });

    /// <summary>Wraps a public method of this class as a function with a model-facing name and description.</summary>
    /// <param name="method">The method name.</param>
    /// <param name="name">The function's snake_case name.</param>
    /// <param name="description">What it returns, written for a model.</param>
    /// <returns>The function; it turns argument errors into a <see cref="SuiteAiError"/> result.</returns>
    private AIFunction Function(string method, string name, string description) =>
        new ErrorResults(AIFunctionFactory.Create(
            typeof(SuiteAiFunctions).GetMethod(method)!,
            this,
            new AIFunctionFactoryOptions { Name = name, Description = description }));

    /// <summary>A function that returns a <see cref="SuiteAiError"/> instead of throwing when its arguments are not valid, so the model can correct them.</summary>
    /// <param name="inner">The function.</param>
    private sealed class ErrorResults(AIFunction inner) : DelegatingAIFunction(inner)
    {
        /// <summary>Invokes the function; an <see cref="ArgumentException"/> or <see cref="JsonException"/> (from the method or from binding the arguments) becomes an error result.</summary>
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            try
            {
                return await base.InvokeCoreAsync(arguments, cancellationToken);
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException)
            {
                return JsonSerializer.SerializeToElement(new SuiteAiError(exception.Message), AIJsonUtilities.DefaultOptions);
            }
        }
    }
}
