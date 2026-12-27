using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Reports.Insights;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Relevance;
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
    private const string ToText = "Last UTC day of the range, yyyy-MM-dd; not after today. The range spans at most the daily report retention (762 days by default).";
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
    private readonly SynonymProvider synonymProvider;
    private readonly StopwordProvider stopwordProvider;
    private readonly RuleProvider ruleProvider;
    private readonly RuleTypeRegistry ruleTypes;
    private readonly SuiteRelevance relevance;
    private readonly TimeProvider clock;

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
    /// <param name="synonymProvider">The synonyms searches use.</param>
    /// <param name="stopwordProvider">The stopwords searches use.</param>
    /// <param name="ruleProvider">The rules searches use.</param>
    /// <param name="ruleTypes">The registered rule condition and action types.</param>
    /// <param name="relevance">Measures the graded searches.</param>
    /// <param name="clock">The time rules are evaluated at.</param>
    internal SuiteAiFunctions(
        ILuceneIndexManager indexes,
        SearchReportService reports,
        SearchInsightService insights,
        SuiteItemLookup items,
        IndexSettingsProvider indexSettings,
        ISuiteRuleService ruleService,
        IInfoProvider<SynonymInfo> synonyms,
        IInfoProvider<StopwordSetInfo> stopwordSets,
        IInfoProvider<SegmentInfo> segments,
        SynonymProvider synonymProvider,
        StopwordProvider stopwordProvider,
        RuleProvider ruleProvider,
        RuleTypeRegistry ruleTypes,
        SuiteRelevance relevance,
        TimeProvider clock)
    {
        (this.indexes, this.reports, this.insights, this.items, this.indexSettings) = (indexes, reports, insights, items, indexSettings);
        (this.ruleService, this.synonyms, this.stopwordSets, this.segments) = (ruleService, synonyms, stopwordSets, segments);
        (this.synonymProvider, this.stopwordProvider, this.ruleProvider, this.ruleTypes, this.relevance, this.clock) = (synonymProvider, stopwordProvider, ruleProvider, ruleTypes, relevance, clock);
        Functions =
        [
            Function(nameof(ListIndexes), "list_indexes",
                "Lists the Lucene indexes (name, languages, ranking method, searched fields with weights, typo tolerance) and the report segments (ID, name). Call it first: the other functions take an index name and a segment ID from it."),
            Function(nameof(SearchOverview), "search_overview",
                "Totals of an index's searches over a UTC date range: searches, no-result searches and rate, click-through rate, conversion rate, average click position, Did you mean suggestions shown and the share that helped, and the searches of the previous range of the same length. Rates are fractions from 0 to 1."),
            Function(nameof(TopSearches), "top_searches",
                "The queries of an index over a UTC date range, with searches, no-result searches, click-through rate, average click position and median and 95th percentile response times in milliseconds. Query texts are lower-cased with emails and long numbers masked as {email} and {number}; queries too rare to name are summed in otherSearches. Returns at most 50 rows."),
            Function(nameof(TopItems), "top_items",
                "The items most clicked from an index's searches over a UTC date range, with title, content type, clicked searches, conversions and average click position. Lists only items every visitor may see that are still in the index. Returns at most 50 rows."),
            Function(nameof(SearchInsights), "search_insights",
                "Queries of an index worth acting on over a UTC date range: content gaps (searches find nothing), relevance misses (results rarely clicked), buried answers (clicks on low positions), slow queries and regressions against the previous range, with their numbers and the rules and synonyms that already apply."),
            Function(nameof(ListSynonyms), "list_synonyms",
                "The synonyms of an index: kind (twoWay: every term finds the others; oneWay: the input also finds the terms), input, terms, status (draft, scheduled, published or unpublished) and whether each is valid. Returns at most 200."),
            Function(nameof(ListStopwords), "list_stopwords",
                "The stopword sets of an index: name, status (draft, scheduled, published or unpublished), and the words searches ignore."),
            Function(nameof(ListRulesAsync), "list_rules",
                "The search rules of an index by priority (lower runs first), in the JSON shape validate_rule takes: conditions in groups (query text, facet, contact group, signed-in member, member role and custom types) and actions (pin, hide, boost, custom data and custom types). Returns at most 200."),
            Function(nameof(ExplainQueryAsync), "explain_query",
                "What applies to a query on an index now: the synonym substitutions, the stopwords removed, and the published rules that fire. A rule whose conditions depend on facets, the visitor's contact groups or member sign-in, or that has a custom condition or action, is listed as not_evaluated with the reason."),
            Function(nameof(ValidateSynonym), "validate_synonym",
                "Checks a proposed synonym as the admin would, without saving it; the user saves synonyms in the admin. Returns whether it is valid, the errors with their field paths, and the synonym normalized as it would be saved. Limits: at most 20 terms, 100 characters and 5 words per term."),
            Function(nameof(ValidateRuleAsync), "validate_rule", RuleDescription()),
            Function(nameof(RelevanceBaselineAsync), "relevance_baseline",
                "How well an index ranks the searches people graded in the admin (Site search → Relevance): the mean NDCG@10 from 0 (nothing relevant on top) to 1 (the best results first), and each graded search's score. Drafted grades do not count. Runs the searches as the admin preview does, without recording them; give a ranking method to compare it with the index's own."),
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
    /// <returns>
    /// The items a visitor who is not signed in may see that are still in the index, most clicked searches first; reads the daily rollups and
    /// the index.
    /// </returns>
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
        // Only items a visitor who is not signed in may see: titles returned here reach the caller's model provider.
        var described = items.Describe(indexName, [.. page.Rows.Select(row => row.ItemGuid)], publicOnly: true).ToDictionary(item => item.ItemGuid);
        return new SuiteAiItemPage(
            [.. page.Rows.Where(row => described.ContainsKey(row.ItemGuid)).Select(row => new SuiteAiItem(
                row.ItemGuid,
                described[row.ItemGuid].Title,
                described[row.ItemGuid].ContentType,
                row.ClickedSearches,
                row.Conversions,
                row.AvgClickPosition))]);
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
                .Select(set => new SuiteAiStopwordSet(set.Name, Status(set), set.ToWords().Words ?? [])),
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

    /// <summary>Explains what applies to a query on an index now: synonyms, stopwords and the rules that fire or might.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="query">The query text; empty for a search without text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The explanation, with the query masked; reads the cached synonyms, stopwords and rules, and the rule names.</returns>
    /// <exception cref="ArgumentException">When the index does not exist or the query is longer than a search accepts.</exception>
    public async Task<SuiteAiQueryExplanation> ExplainQueryAsync(
        [Description(IndexText)] string index,
        [Description("The query text as a visitor would type it; empty for a search without text.")] string query,
        CancellationToken cancellationToken = default)
    {
        string indexName = Registered(index);
        query ??= string.Empty;
        if (query.Length > SearchExecutor.MaxTextLength)
        {
            throw new ArgumentException($"A query has at most {SearchExecutor.MaxTextLength} characters.", nameof(query));
        }

        var applied = SynonymEngine.Expand(synonymProvider.GetSynonyms(indexName), query, indexSettings.GetOrDefaults(indexName).SynonymMaxExpansions).Applied;
        var removed = StopwordEngine.Remove(stopwordProvider.GetStopwords(indexName), query).Removed;

        // The query alone decides the rule: no facets are selected, the visitor is in no contact group and not signed in.
        var noGroups = new Lazy<IReadOnlySet<string>>(() => new HashSet<string>());
        var input = new RuleInput(indexName, query, new Dictionary<string, IReadOnlyList<string>>(), noGroups, clock.GetUtcNow().UtcDateTime, new Lazy<bool>(() => false), noGroups);
        string normalized = RuleSerializer.NormalizeText(query);
        var matches = new List<(RuleDefinition Rule, string? Reason)>();
        foreach (var rule in ruleProvider.GetRules(indexName).Where(rule => RuleEngine.Applies(rule, input)).OrderBy(rule => rule.Priority).ThenBy(rule => rule.Id))
        {
            if (RuleEngine.HasTypedEntries(rule))
            {
                matches.Add((rule, "It has a custom condition or action, which only a search evaluates."));
            }
            else if (RuleEngine.Matches(rule, condition => RuleEngine.Matches(condition, input, normalized)))
            {
                matches.Add((rule, null));
            }
            // Ignoring the facet, contact group and member parts of each condition finds the rules the query text alone does not rule out.
            else if (RuleEngine.Matches(rule, condition => RuleEngine.Matches(condition with { Facets = [], ContactGroups = null, Member = null }, input, normalized)))
            {
                matches.Add((rule, "It depends on selected facets, the visitor's contact groups or member sign-in."));
            }
        }

        var names = matches.Count == 0 ? [] : (await ruleService.ListAsync(indexName, cancellationToken)).ToDictionary(rule => rule.Guid, rule => rule.Name);
        return new SuiteAiQueryExplanation(
            QueryScrubber.Mask(query),
            [.. applied.Select(substitution => new SuiteAiSynonymUse(QueryScrubber.Mask(substitution.Term), substitution.Replacement))],
            [.. removed],
            [.. matches.Select(match => new SuiteAiRuleMatch(names.GetValueOrDefault(match.Rule.Guid, string.Empty), match.Reason is null ? "fires" : "not_evaluated", match.Reason))]);
    }

    /// <summary>Validates a proposed synonym as the admin would; saves nothing.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="kind"><c>twoWay</c> or <c>oneWay</c>.</param>
    /// <param name="terms">The terms.</param>
    /// <param name="input">The one-way input; null for two-way.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The errors with their paths, or the normalized synonym.</returns>
    /// <exception cref="ArgumentException">When the index does not exist.</exception>
    public SuiteAiSynonymValidation ValidateSynonym(
        [Description(IndexText)] string index,
        [Description("twoWay (every term finds the others) or oneWay (the input also finds the terms, not the reverse).")] string kind,
        [Description("The terms, each a word or a phrase.")] IReadOnlyList<string> terms,
        [Description("The words a one-way synonym expands; omit for two-way.")] string? input = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = SynonymSerializer.Parse(0, Registered(index), kind, input, JsonSerializer.Serialize(terms ?? []));
        return result.Definition is { } definition
            ? new SuiteAiSynonymValidation(true, [], new SuiteAiSynonym(kind, definition.Input, definition.Terms, Status: "draft", Valid: true))
            : new SuiteAiSynonymValidation(false, [.. result.Errors.Select(error => new SuiteAiValidationError(error.Path, error.Message))], null);
    }

    /// <summary>Validates a proposed rule as the admin would; saves nothing.</summary>
    /// <param name="rule">The rule as JSON text in the shape <see cref="SuiteAiRule"/> has (camelCase; the GUID is ignored).</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The errors with their paths in the rule's JSON; none when the admin would accept the rule. Reads contact groups and member roles named by the rule.</returns>
    /// <exception cref="ArgumentException">When the text is not a JSON object of the rule shape.</exception>
    public async Task<SuiteAiRuleValidation> ValidateRuleAsync(
        [Description("The rule as a JSON object text.")] string rule,
        CancellationToken cancellationToken = default)
    {
        SuiteAiRule proposal;
        try
        {
            proposal = JsonSerializer.Deserialize<SuiteAiRule>(rule, RuleSerializer.Options) ?? throw new JsonException("The rule is null.");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"The rule is not a JSON object of the rule shape: {exception.Message}", nameof(rule), exception);
        }

        var errors = new List<SuiteAiValidationError>();
        var groups = (proposal.Groups ?? []).Select((group, g) => new SuiteRuleGroup
        {
            Match = Match(group?.Match, RuleMatch.All, $"groups[{g}].match", errors),
            Conditions = [.. (group?.Conditions ?? []).Select((entry, c) =>
                Entry(RuleTypeKind.Condition, entry, $"groups[{g}].conditions[{c}]", errors, (type, identifier, properties) => new SuiteRuleCondition(type, identifier, properties))).OfType<SuiteRuleCondition>()],
        }).ToList();
        var actions = (proposal.Actions ?? []).Select((entry, a) =>
            Entry(RuleTypeKind.Action, entry, $"actions[{a}]", errors, (type, identifier, properties) => new SuiteRuleAction(type, identifier, properties))).OfType<SuiteRuleAction>().ToList();
        var match = Match(proposal.Match, RuleMatch.Any, "match", errors);
        // Entries that did not convert are left out above, so the service's paths would no longer line up: their errors are returned alone.
        if (errors.Count > 0)
        {
            return new SuiteAiRuleValidation(false, errors);
        }

        var suiteRule = new SuiteRule
        {
            IndexName = proposal.IndexName ?? string.Empty,
            Name = proposal.Name ?? string.Empty,
            Description = proposal.Description,
            Priority = proposal.Priority,
            PublishedFromUtc = proposal.PublishedFromUtc,
            PublishedUntilUtc = proposal.PublishedUntilUtc,
            Match = match,
            Groups = groups,
            Actions = actions,
        };
        var found = await ruleService.ValidateAsync(suiteRule, cancellationToken);
        return new SuiteAiRuleValidation(found.Count == 0, [.. found.Select(error => new SuiteAiValidationError(error.Path, error.Message))]);
    }

    /// <summary>Measures an index's graded searches, as the Relevance page's baseline does.</summary>
    /// <param name="index">The index name.</param>
    /// <param name="method">A registered ranking method's identifier to compare with; null for the index's own.</param>
    /// <param name="language">The language whose grades are measured; null for the grades of searches in every language.</param>
    /// <param name="cancellationToken">Cancels the reads and searches.</param>
    /// <returns>The measure, with emails and long numbers in the search texts masked; reads the grades and runs one untracked search per graded search.</returns>
    /// <exception cref="ArgumentException">When the index does not exist or the ranking method is not registered.</exception>
    public async Task<SuiteRelevanceMeasure> RelevanceBaselineAsync(
        [Description(IndexText)] string index,
        [Description("A ranking method identifier, as list_indexes returns an index's, to compare with; omit for the index's own.")] string? method = null,
        [Description("Content language code name whose graded searches are measured; omit for searches graded for every language.")] string? language = null,
        CancellationToken cancellationToken = default)
    {
        var measure = await relevance.MeasureAsync(Registered(index), method, language, cancellationToken);
        // Graded searches are visitors' words, masked like every other query text a function returns.
        return measure with { Searches = [.. measure.Searches.Select(score => score with { Query = QueryScrubber.Mask(score.Query) })] };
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
    private SuiteAiSynonym Synonym(SynonymInfo row) =>
        row.ToDefinition().Definition is { } definition
            ? new SuiteAiSynonym(row.Kind, definition.Input, definition.Terms, Status(row), Valid: true)
            : new SuiteAiSynonym(row.Kind, string.IsNullOrEmpty(row.Input) ? null : row.Input, [], Status(row), Valid: false);

    /// <summary>An item's publish status now, as the functions name it.</summary>
    /// <param name="item">The stored item.</param>
    /// <returns><c>draft</c>, <c>scheduled</c>, <c>published</c> or <c>unpublished</c>.</returns>
    private string Status(IPublishable item) => SnakeCase(item.Publication().StatusAt(clock.GetUtcNow().UtcDateTime));

    /// <summary>A rule as a result, its conditions and actions as type identifiers with settings JSON.</summary>
    private static SuiteAiRule Rule(SuiteRule rule) => new(
        rule.Guid,
        rule.IndexName,
        rule.Name,
        rule.Description,
        rule.PublishedFromUtc,
        rule.PublishedUntilUtc,
        SnakeCase(rule.Match),
        [.. rule.Groups.Select(group => new SuiteAiRuleGroup(SnakeCase(group.Match), [.. group.Conditions.Select(condition => Entry(condition.Identifier, condition.Properties))]))],
        [.. rule.Actions.Select(action => Entry(action.Identifier, action.Properties))])
    {
        Priority = rule.Priority,
    };

    /// <summary>A condition or action as a type identifier and its settings as JSON; stored settings of an unregistered type are passed through.</summary>
    private static SuiteAiRuleEntry Entry(string? identifier, object? properties) => new(
        identifier ?? string.Empty,
        properties switch
        {
            null => null,
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(properties, properties.GetType(), RuleSerializer.Options),
        });

    /// <summary>Reads <c>any</c> or <c>all</c>, ignoring case; adds an error for another value.</summary>
    /// <param name="value">The value; null for <paramref name="fallback"/>.</param>
    /// <param name="fallback">The default.</param>
    /// <param name="path">Path of the value in the rule's JSON.</param>
    /// <param name="errors">Receives the error.</param>
    /// <returns>The match, or <paramref name="fallback"/> when null or not valid.</returns>
    private static RuleMatch Match(string? value, RuleMatch fallback, string path, List<SuiteAiValidationError> errors)
    {
        if (value is null)
        {
            return fallback;
        }

        if (Enum.GetValues<RuleMatch>().Cast<RuleMatch?>().FirstOrDefault(match => SnakeCase(match!.Value) == value.ToLowerInvariant()) is { } parsed)
        {
            return parsed;
        }

        errors.Add(new SuiteAiValidationError(path, "Use any or all."));
        return fallback;
    }

    /// <summary>Converts a condition or action of a proposed rule to its registered class and settings; adds an error when it has neither.</summary>
    /// <typeparam name="T">The condition or action entry.</typeparam>
    /// <param name="kind">Condition or action.</param>
    /// <param name="entry">The entry; null when the JSON had null.</param>
    /// <param name="path">Path of the entry in the rule's JSON.</param>
    /// <param name="errors">Receives the errors.</param>
    /// <param name="create">Creates the entry from its class, identifier and settings.</param>
    /// <returns>The entry, or null with an error.</returns>
    private T? Entry<T>(RuleTypeKind kind, SuiteAiRuleEntry? entry, string path, List<SuiteAiValidationError> errors, Func<Type, string, object?, T> create)
        where T : class
    {
        if (entry?.Type is not { } type || ruleTypes.Find(kind, type) is not { } registration)
        {
            errors.Add(new SuiteAiValidationError(path + ".type", $"Type '{entry?.Type}' is not a registered {(kind == RuleTypeKind.Condition ? "condition" : "action")} type; the validate_rule description lists them."));
            return null;
        }

        try
        {
            object? properties = registration.PropertiesType is not { } propertiesType ? null
                : entry.Properties?.Deserialize(propertiesType, RuleSerializer.Options) ?? Activator.CreateInstance(propertiesType);
            return create(registration.Type, registration.Identifier, properties);
        }
        catch (JsonException exception)
        {
            errors.Add(new SuiteAiValidationError(path + ".properties", exception.Message));
            return null;
        }
    }

    /// <summary>The validate_rule description: the rule's JSON shape and every registered condition and action type with its settings schema.</summary>
    /// <returns>The description.</returns>
    private string RuleDescription()
    {
        var schemaOptions = new JsonSerializerOptions(RuleSerializer.Options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        string Types(RuleTypeKind kind) => string.Join("; ", ruleTypes.Registrations
            .Where(registration => registration.Kind == kind)
            .OrderBy(registration => registration.Identifier, StringComparer.Ordinal)
            .Select(registration => registration.PropertiesType is { } propertiesType
                ? $"{registration.Identifier} {AIJsonUtilities.CreateJsonSchema(propertiesType, serializerOptions: schemaOptions).GetRawText()}"
                : $"{registration.Identifier} (no properties)"));
        return $$"""
            Checks a proposed search rule as the admin would, without saving it; the user saves rules in the admin. Takes the rule as JSON object text in the shape list_rules returns: {"indexName", "name", "description", "priority" (lower runs first, default 10), "publishedFromUtc" (UTC; empty keeps it a draft that never fires), "publishedUntilUtc" (UTC, after publishedFromUtc), "match" ("any" or "all" of the groups), "groups": [{"match" ("any" or "all" of the conditions), "conditions": [{"type", "properties"}]}], "actions": [{"type", "properties"}]}. A rule without groups fires on every search. Condition types and their properties: {{Types(RuleTypeKind.Condition)}}. Action types and their properties: {{Types(RuleTypeKind.Action)}}. Returns whether it is valid and the errors with their paths.
            """;
    }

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
