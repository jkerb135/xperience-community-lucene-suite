using CMS.Websites;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>Options for suite search; bound from the configuration section <c>LuceneSuite</c>, then the AddLuceneSuite delegate.</summary>
public sealed class SuiteSearchOptions
{
    /// <summary>Configuration section the options are bound from.</summary>
    public const string SectionName = "LuceneSuite";

    /// <summary>Searchable fields per index: index name (case-insensitive) → field name → boost.</summary>
    public Dictionary<string, Dictionary<string, float>> SearchFields { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Maximum number of values returned per facet dimension.</summary>
    public int FacetValuesPerDimension { get; set; } = 10;

    /// <summary>Search analytics settings (<c>LuceneSuite:Analytics</c>).</summary>
    public SuiteAnalyticsOptions Analytics { get; } = new();

    /// <summary>Search rule settings (<c>LuceneSuite:Rules</c>).</summary>
    public SuiteRulesOptions Rules { get; } = new();

    /// <summary>Synonym settings (<c>LuceneSuite:Synonyms</c>).</summary>
    public SuiteSynonymsOptions Synonyms { get; } = new();

    /// <summary>Stopword settings (<c>LuceneSuite:Stopwords</c>).</summary>
    public SuiteStopwordsOptions Stopwords { get; } = new();

    /// <summary>Typo tolerance defaults (<c>LuceneSuite:Typos</c>); an index's saved Index settings override each value except the candidate cap.</summary>
    public SuiteTyposOptions Typos { get; } = new();

    /// <summary>Query suggestion settings (<c>LuceneSuite:Suggestions</c>).</summary>
    public SuiteSuggestionOptions Suggestions { get; } = new();

    /// <summary>Per-index settings storage (<c>LuceneSuite:IndexSettings</c>).</summary>
    public SuiteIndexSettingsOptions IndexSettings { get; } = new();

    /// <summary>A/B test settings (<c>LuceneSuite:Tests</c>).</summary>
    public SuiteTestsOptions Tests { get; } = new();

    /// <summary>Limits on reading the text of asset files for indexing (<c>LuceneSuite:AssetText</c>).</summary>
    public SuiteAssetTextOptions AssetText { get; } = new();

    /// <summary>Search by meaning with the Hybrid ranking method (<c>LuceneSuite:Semantic</c>); one set for every index.</summary>
    public SuiteSemanticOptions Semantic { get; } = new();

    /// <summary>Features that ask the site's chat client (<c>LuceneSuite:Chat</c>), such as natural-language filters; one set for every index.</summary>
    public SuiteChatOptions Chat { get; } = new();
}

/// <summary>
/// Limits of the features that ask the site's registered <c>IChatClient</c> (<c>LuceneSuite:Chat</c>). Each feature is turned on per index in the
/// Index settings; these values apply wherever it is on.
/// </summary>
public sealed class SuiteChatOptions
{
    /// <summary>Longest wait for the chat client's answer; after it the search runs as typed. Default 2 seconds, greater than zero.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Fewest words a submitted search needs before it is turned into filters. Default 5, at least 2.</summary>
    public int NaturalLanguageMinWords { get; set; } = 5;

    /// <summary>Most known values of one filter offered to the chat client. Default 50, at least 1.</summary>
    public int MaxFilterValues { get; set; } = 50;

    /// <summary>Most queries or suggestions one AI review in Search reports sends, those with the most searches first. Default 50, from 1 to 100.</summary>
    public int ReviewMaxItems { get; set; } = 50;

    /// <summary>Longest wait for the chat client's answer to an AI review; after it the review reports that the service did not answer. Default 30 seconds, greater than zero.</summary>
    public TimeSpan ReviewTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Most terms of a synonym an AI review proposes; a proposal with more is dropped, since a large set tends to join unrelated searches.
    /// Default 5, from 2 to 20.
    /// </summary>
    public int MaxSynonymTerms { get; set; } = 5;
}

/// <summary>
/// Settings of the Hybrid ranking method (<c>LuceneSuite:Semantic</c>), which fuses the keyword ranking with the documents closest in meaning to the
/// search text.
/// </summary>
public sealed class SuiteSemanticOptions
{
    /// <summary>
    /// Longest wait for the embedding of the search text; after it the search ranks by keywords only. Default 1.5 seconds, greater than zero.
    /// </summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Most keyword matches fused, best first. Default 1000, at least 1.</summary>
    public int LexicalCandidates { get; set; } = 1000;

    /// <summary>Most documents fused for their meaning, closest first. Default 50, at least 1.</summary>
    public int VectorCandidates { get; set; } = 50;

    /// <summary>
    /// Lowest cosine similarity between the search text and a document for the document to be fused for its meaning. Default 0.5, from 0 to 1.
    /// </summary>
    public double MinSimilarity { get; set; } = 0.5;

    /// <summary>
    /// The constant k of Reciprocal Rank Fusion: a document scores 1 / (k + rank) for each ranking it is in, so a larger k weighs lower ranks
    /// closer to the top ones. Default 60, greater than zero.
    /// </summary>
    public double RrfK { get; set; } = 60;

    /// <summary>
    /// Whether documents a visitor who is not signed in may not see (members-only, role-restricted or hidden by an access filter) are embedded at index time too. Off by
    /// default: their text then never reaches the embedding provider, and they are found by their words only. Turn it on only with a provider that
    /// keeps the text on your servers, or one you may share secured content with.
    /// </summary>
    public bool EmbedSecuredDocuments { get; set; }

    /// <summary>
    /// Longest wait for the embedding of one document at index time; after it the document is indexed without an embedding and is found by its
    /// words only. Default 10 seconds, greater than zero.
    /// </summary>
    public TimeSpan DocumentTimeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Limits on reading the text of asset files for indexing (<c>LuceneSuite:AssetText</c>), applied by <see cref="Documents.SuiteAssetText"/>.</summary>
public sealed class SuiteAssetTextOptions
{
    /// <summary>Largest file read; a larger one is indexed without its text. Default 20 MB (20 971 520 bytes), at least 1.</summary>
    public long MaxBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Most characters of a file's text kept; the rest is cut. Default 200 000, at least 1.</summary>
    public int MaxCharacters { get; set; } = 200_000;

    /// <summary>
    /// Most bytes an extractor may decompress from one file, every stage of every compressed part together; a file that needs more is indexed
    /// without its text. Reading a PDF page holds about 80 times its decompressed size in memory, so this bounds the memory one file can take
    /// (about 250 MB at the default). Default 3 MB (3 145 728 bytes), at least 1.
    /// </summary>
    public long MaxDecodedBytes { get; set; } = 3 * 1024 * 1024;

    /// <summary>Longest time reading one file's text may take; a slower one is indexed without its text. Default 30 seconds, must be positive.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>A/B test settings (<c>LuceneSuite:Tests</c>).</summary>
public sealed class SuiteTestsOptions
{
    /// <summary>
    /// Kentico cookie level the variant cookie (<c>lucenesuite.test</c>) is registered at and needs: a visitor whose current cookie level is lower
    /// is never assigned, searches the control and is excluded from test metrics. A number of <c>CMS.Websites.CookieLevelConstants</c>, such as
    /// 200 (Visitor) or 1000 (All). Default 200 (Visitor).
    /// </summary>
    public int CookieLevel { get; set; } = CookieLevelConstants.VISITOR;
}

/// <summary>Per-index settings storage (<c>LuceneSuite:IndexSettings</c>).</summary>
public sealed class SuiteIndexSettingsOptions
{
    /// <summary>How long the effective settings of an index are cached; any index settings change clears the cache. 0 disables caching. Default 60, range 0–1440.</summary>
    public int CacheMinutes { get; set; } = 60;
}

/// <summary>Query suggestion settings (<c>LuceneSuite:Suggestions</c>): surfaced queries of a recent window that mostly found results.</summary>
public sealed class SuiteSuggestionOptions
{
    /// <summary>Complete UTC days (ending yesterday) whose searches feed suggestions. Default 90, range 1–Analytics:Retention:DailyRetention days.</summary>
    public int WindowDays { get; set; } = 90;

    /// <summary>A query whose no-result searches are at least this share of its searches in the window is not suggested. Default 0.5, range 0–1.</summary>
    public double MaxNoResultRate { get; set; } = 0.5;

    /// <summary>Fewest searches inside the window a query needs to be suggested, on top of the surfacing threshold. Default 5, at least 1.</summary>
    public int MinSearches { get; set; } = 5;

    /// <summary>Most query texts loaded per index, the most searched first. Default 2 000, range 1–20 000.</summary>
    public int MaxCandidates { get; set; } = 2_000;

    /// <summary>Shortest input (characters, after normalization) that gets suggestions. Default 2, range 1–20.</summary>
    public int MinInputLength { get; set; } = 2;

    /// <summary>Most suggestions returned when the caller does not ask for a number. Default 8, range 1–20.</summary>
    public int MaxResults { get; set; } = 8;

    /// <summary>A search with fewer hits than this gets a "Did you mean" correction; an index's Index settings value overrides it. Default 1 (searches without results only), range 0–1000; 0 turns it off.</summary>
    public int DidYouMeanBelow { get; set; } = 1;

    /// <summary>How long the candidates of an index are cached; blocklist changes apply at once regardless. 0 disables caching. Default 60, range 0–1440.</summary>
    public int CacheMinutes { get; set; } = 60;

    /// <summary>
    /// Sources whose searches never feed suggestions or Did-you-mean popular searches, nor count toward their thresholds: the names searches
    /// are recorded under (an endpoint's name, or the <c>Source</c> site code sets), matched trimmed and ignoring case. Page searches always
    /// feed them. Default none; each name non-blank and at most 100 characters.
    /// </summary>
    public string[] ExcludedSources { get; set; } = [];
}

/// <summary>Synonym settings (<c>LuceneSuite:Synonyms</c>).</summary>
public sealed class SuiteSynonymsOptions
{
    /// <summary>Score weight of a synonym variant relative to the original query (a preference, not a guarantee). Default 0.8, range (0, 1].</summary>
    public double Weight { get; set; } = 0.8;

    /// <summary>Most query variants built from synonyms per search. Default 20, range 1–50.</summary>
    public int MaxExpansions { get; set; } = 20;

    /// <summary>How long loaded synonyms are cached per index; any synonym change clears the cache. 0 disables caching. Default 60, range 0–1440.</summary>
    public int CacheMinutes { get; set; } = 60;
}

/// <summary>Stopword settings (<c>LuceneSuite:Stopwords</c>).</summary>
public sealed class SuiteStopwordsOptions
{
    /// <summary>How long loaded stopwords are cached per index; any stopword set change clears the cache. 0 disables caching. Default 60, range 0–1440.</summary>
    public int CacheMinutes { get; set; } = 60;
}

/// <summary>Typo tolerance defaults (<c>LuceneSuite:Typos</c>): misspelled words are replaced by the closest term the index holds, in an extra query variant ranked below exact matches.</summary>
public sealed class SuiteTyposOptions
{
    /// <summary>Whether searches also search a typo-corrected variant of the text. Default false: each index opts in through its Index settings.</summary>
    public bool Enabled { get; set; }

    /// <summary>Shortest typed word (characters) that is corrected. Default 4, range 3–20.</summary>
    public int MinWordLength { get; set; } = 4;

    /// <summary>Shortest typed word (characters) corrected within two edits instead of one. Default 8, range MinWordLength–30.</summary>
    public int TwoEditMinLength { get; set; } = 8;

    /// <summary>Score weight of the corrected variant relative to the original query. Default 0.5, range (0, 1].</summary>
    public double Weight { get; set; } = 0.5;

    /// <summary>Most dictionary terms examined per word and searched field, a cost cap; not stored per index. Default 50, range 1–500.</summary>
    public int MaxCandidatesPerWord { get; set; } = 50;
}

/// <summary>Search rule settings (<c>LuceneSuite:Rules</c>).</summary>
public sealed class SuiteRulesOptions
{
    /// <summary>Score multiplier of a +100 boost; a strength s multiplies by MaxBoostFactor^(s/100), so −100 divides by it. Default 10, range (1, 1000].</summary>
    public double MaxBoostFactor { get; set; } = 10;

    /// <summary>How long loaded rules are cached per index; any rule change clears the cache. 0 disables caching. Default 60, range 0–1440.</summary>
    public int CacheMinutes { get; set; } = 60;

    /// <summary>
    /// Total time one search may spend in custom rule conditions and actions (those registered with <c>RegisterRuleCondition</c> or
    /// <c>RegisterRuleAction</c>); built-in conditions and actions do not count. When it runs out, the rules still waiting on custom code are
    /// skipped and the search continues without them. Default 50 ms; must be greater than zero.
    /// </summary>
    public TimeSpan CustomConditionBudget { get; set; } = TimeSpan.FromMilliseconds(50);
}

/// <summary>Search analytics settings; the capture settings sit directly on this class, the rest in groups.</summary>
public sealed class SuiteAnalyticsOptions
{
    /// <summary>Whether searches are recorded and rolled up. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Maximum buffered events; further events are dropped until the writer catches up. Read once at startup. Default 10 000.</summary>
    public int QueueCapacity { get; set; } = 10_000;

    /// <summary>Longest time an event waits in the buffer before it is written. Default 2 s.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Maximum events per bulk insert. Default 500.</summary>
    public int BatchSize { get; set; } = 500;

    /// <summary>
    /// Total time developers' conditions of the report segments may take per recorded search; a segment still waiting then counts as unmatched.
    /// Default 30 ms.
    /// </summary>
    public TimeSpan SegmentBudget { get; set; } = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// Fewest searches a query, or clicked searches an item, needs in a report segment's range before reports and insights show it by text or
    /// GUID; smaller rows count in "(other)" and the totals only, so a narrow segment can't reveal one visitor's searches. At least 1. Default 5.
    /// </summary>
    public int MinSegmentRowSearches { get; set; } = 5;

    /// <summary>How requests merge into logical searches; clients must use the same values.</summary>
    public SuiteMergeOptions Merge { get; } = new();

    /// <summary>How clicks and conversions are attributed to searches.</summary>
    public SuiteAttributionOptions Attribution { get; } = new();

    /// <summary>How long analytics data is kept.</summary>
    public SuiteRetentionOptions Retention { get; } = new();

    /// <summary>When a query is shown in reports and suggestions.</summary>
    public SuiteSurfacingOptions Surfacing { get; } = new();

    /// <summary>Background rollup job settings.</summary>
    public SuiteJobOptions Job { get; } = new();

    /// <summary>Thresholds of the search insights.</summary>
    public SuiteInsightsOptions Insights { get; } = new();
}

/// <summary>Merge settings (<c>LuceneSuite:Analytics:Merge</c>).</summary>
public sealed class SuiteMergeOptions
{
    /// <summary>A text change after a longer gap starts a new logical search; page/filter changes never time out. Default 30 s.</summary>
    public TimeSpan TextChangeWindow { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Shortest query (characters) that tolerates a one-edit typo. Default 4.</summary>
    public int TypoOneEditMinLength { get; set; } = 4;

    /// <summary>Shortest query (characters) that tolerates a two-edit typo; must exceed <see cref="TypoOneEditMinLength"/>. Default 8.</summary>
    public int TypoTwoEditMinLength { get; set; } = 8;

    /// <summary>Backspacing below this fraction of the original text, then typing something else, starts a new search. Default 0.5, range (0, 1).</summary>
    public double DeepBackspaceRatio { get; set; } = 0.5;
}

/// <summary>Attribution settings (<c>LuceneSuite:Analytics:Attribution</c>).</summary>
public sealed class SuiteAttributionOptions
{
    /// <summary>A click or conversion counts only within this time of the response it refers to; also the longest a logical search lasts. Default 1 h.</summary>
    public TimeSpan AttributionWindow { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>Retention settings (<c>LuceneSuite:Analytics:Retention</c>).</summary>
public sealed class SuiteRetentionOptions
{
    /// <summary>How long raw search and interaction rows are kept; at least 1 day + 3 × attribution window + flush interval + 5 min + rollup interval + 1 h. Default 48 h.</summary>
    public TimeSpan RawRetention { get; set; } = TimeSpan.FromHours(48);

    /// <summary>How long daily KPI rows are kept. Default 25 months (762 days).</summary>
    public TimeSpan DailyRetention { get; set; } = TimeSpan.FromDays(762);

    /// <summary>Daily rows of a query still below the surfacing threshold are folded into the day's "(other)" row this long after it was last seen. Default 30 days.</summary>
    public TimeSpan SubThresholdPruneAfter { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Raw rows older than this are deleted even when the rollup is stuck, so query text is never kept indefinitely; at least <see cref="RawRetention"/>. Default 7 days.</summary>
    public TimeSpan RawHardLimit { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>Surfacing threshold (<c>LuceneSuite:Analytics:Surfacing</c>): a query surfaces only with at least both values.</summary>
public sealed class SuiteSurfacingOptions
{
    /// <summary>Minimum logical searches. Default 5.</summary>
    public int MinSearches { get; set; } = 5;

    /// <summary>Minimum distinct UTC days with a search. Default 2.</summary>
    public int MinDistinctDays { get; set; } = 2;
}

/// <summary>Rollup job settings (<c>LuceneSuite:Analytics:Job</c>).</summary>
public sealed class SuiteJobOptions
{
    /// <summary>How often the rollup job runs. Default 15 min.</summary>
    public TimeSpan RollupInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Most UTC days one run rolls up, so a catch-up after downtime spreads over several runs. Default 7.</summary>
    public int MaxDaysPerRun { get; set; } = 7;
}

/// <summary>Search insight thresholds (<c>LuceneSuite:Analytics:Insights</c>); they apply to every index of the site.</summary>
public sealed class SuiteInsightsOptions
{
    /// <summary>Fewest searches in the range a query needs to be considered. Default 20, at least 1.</summary>
    public int MinSearches { get; set; } = 20;

    /// <summary>A query whose no-result rate is at least this is a content gap. Default 0.3, range 0–1.</summary>
    public double ContentGapMinNoResultRate { get; set; } = 0.3;

    /// <summary>A query that is not a content gap and whose click-through rate is at most this is a relevance miss. Default 0.1, range 0–1.</summary>
    public double RelevanceMissMaxCtr { get; set; } = 0.1;

    /// <summary>Fewest clicked searches before a buried answer is reported. Default 5, at least 1.</summary>
    public int BuriedMinClickedSearches { get; set; } = 5;

    /// <summary>A query whose average click position is at least this has a buried answer. Default 5, greater than 1.</summary>
    public double BuriedMinAvgPosition { get; set; } = 5.0;

    /// <summary>A query whose 95th percentile latency is at least this (ms) is slow. Default 1000, at least 1.</summary>
    public int SlowMinP95Ms { get; set; } = 1000;

    /// <summary>A rise of the no-result rate, or a fall of the click-through rate, of at least this (absolute) against the previous period is a regression. Default 0.10, range 0–1.</summary>
    public double RegressionMinPoints { get; set; } = 0.10;

    /// <summary>Fewest affected searches a finding needs, against small-sample noise. Default 5, at least 1.</summary>
    public int MinAffected { get; set; } = 5;

    /// <summary>Most queries evaluated per call, the most searched first. Default 1 000, range 1–10 000.</summary>
    public int MaxQueries { get; set; } = 1_000;

    /// <summary>Most findings returned per call, the most searches affected first. Default 200, range 1–1 000.</summary>
    public int MaxFindings { get; set; } = 200;
}
