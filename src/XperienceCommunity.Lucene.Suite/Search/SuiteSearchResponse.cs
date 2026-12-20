using System.Text.Json;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>The result of a suite search.</summary>
/// <param name="Hits">Hits on the requested page, best first.</param>
/// <param name="TotalHits">Number of documents matching the query and facet filters.</param>
/// <param name="Facets">Facet counts; empty when the index has no facets.</param>
/// <param name="Elapsed">Wall-clock time of the search.</param>
public sealed record SuiteSearchResponse(
    IReadOnlyList<SuiteSearchHit> Hits,
    int TotalHits,
    IReadOnlyList<SuiteFacet> Facets,
    TimeSpan Elapsed)
{
    /// <summary>Id of the logical search this request was recorded under (the request's, or a newly minted one).</summary>
    public Guid SearchId { get; init; }

    /// <summary>Ids of the rules that fired, in the order they ran.</summary>
    public IReadOnlyList<int> FiredRuleIds { get; init; } = [];

    /// <summary>User data of the fired rules, in the order they ran.</summary>
    public IReadOnlyList<SuiteRuleUserData> UserData { get; init; } = [];

    /// <summary>True when rules could not be loaded or applied, so these results are unruled.</summary>
    public bool RulesFailed { get; init; }

    /// <summary>
    /// Rules that applied to the search but were skipped because a custom condition or action could not be evaluated, in the order they were
    /// evaluated. A skipped rule never fires; the other rules and the search are unaffected.
    /// </summary>
    public IReadOnlyList<SuiteSkippedRule> SkippedRules { get; init; } = [];

    /// <summary>Synonym substitutions the search used, one per query variant.</summary>
    public IReadOnlyList<SuiteAppliedSynonym> AppliedSynonyms { get; init; } = [];

    /// <summary>True when synonyms could not be loaded or applied, so the original query text was searched alone.</summary>
    public bool SynonymsFailed { get; init; }

    /// <summary>Stopwords removed from the visitor's query text, as typed, in query order, without duplicates; words removed only from synonym variants are not listed.</summary>
    public IReadOnlyList<string> RemovedStopwords { get; init; } = [];

    /// <summary>True when stopwords could not be loaded or applied, so the full query text was searched.</summary>
    public bool StopwordsFailed { get; init; }

    /// <summary>Typo corrections in the extra query variant searched below exact matches, in query order; empty when typo tolerance is off or corrected nothing.</summary>
    public IReadOnlyList<SuiteAppliedCorrection> AppliedCorrections { get; init; } = [];

    /// <summary>True when typo corrections could not be built or applied, so the search ran without the corrected variant.</summary>
    public bool TypoToleranceFailed { get; init; }

    /// <summary>
    /// A corrected query to offer as "Did you mean …?", or null. Set only when the text is not blank and <see cref="TotalHits"/> is below the index's
    /// "Did you mean below" threshold (Index settings, else <c>LuceneSuite:Suggestions:DidYouMeanBelow</c>), and only when the correction finds more
    /// documents than the search's text, both counted with their plain text query (stopwords removed; no synonyms, typo variants, rules or facet
    /// filters); the hits are never replaced.
    /// </summary>
    public SuiteDidYouMean? DidYouMean { get; init; }

    /// <summary>True when a Did-you-mean correction should have been proposed but could not be computed; the search itself succeeded.</summary>
    public bool DidYouMeanFailed { get; init; }

    /// <summary>
    /// Code name of the content language the search was limited to: the request's <see cref="SuiteSearchRequest.LanguageName"/> as searched, after any
    /// change a search service subclass made. Null when the search covered every language. Search reports record this language.
    /// </summary>
    public string? LanguageName { get; init; }

    /// <summary>
    /// Sequence this search was recorded under: the request's, or a fresh one when the request reused a sequence already recorded for another
    /// state. Null when the search was not recorded.
    /// </summary>
    internal int? RecordedSequence { get; init; }

    // Null when unknown (a replaced inner service); 0 means the index is empty or rebuilding.
    internal int? IndexDocumentCount { get; init; }

    /// <summary>
    /// The visitor's variant of the searched index's running A/B test, for the query tester and analytics; null when the index has no running
    /// test. Never rendered to visitors.
    /// </summary>
    internal SuiteTestVariant? TestVariant { get; init; }

    /// <summary>True when the variant's own ranking method failed, so this search used the standard ranking and does not count toward the test.</summary>
    internal bool TestRankingFailed { get; init; }

    /// <summary>The site's registered access filters as the search applied them, for the query tester; empty when the index has none.</summary>
    internal IReadOnlyList<SiteAccessRule> SiteAccess { get; init; } = [];

    /// <summary>True when the request's <see cref="SuiteSearchRequest.AsTyped"/> search ran instead of it because it found nothing.</summary>
    internal bool RanAsTyped { get; init; }

    /// <summary>
    /// The filters the site's chat client read from the visitor's sentence and the words searched instead of it; null when the search ran as
    /// typed. Set by the Widgets search endpoints and pages of an index with natural-language filters on.
    /// </summary>
    public SuiteInterpretation? Interpretation { get; init; }
}

/// <summary>How a sentence-like search was turned into filters.</summary>
/// <param name="Filters">The filters applied, in declaration order.</param>
/// <param name="Text">The words searched instead of the visitor's text; empty when only the filters were searched. Visitor text: encode it when rendering.</param>
public sealed record SuiteInterpretation(IReadOnlyList<SuiteInterpretedFilter> Filters, string Text);

/// <summary>One filter applied from a sentence-like search.</summary>
/// <param name="Name">The declared filter name, as in the URL.</param>
/// <param name="Label">The filter's declared label.</param>
/// <param name="Values">The raw values bound, in the filter's URL format.</param>
public sealed record SuiteInterpretedFilter(string Name, string Label, IReadOnlyList<string> Values);

/// <summary>A synonym substitution used by a search.</summary>
/// <param name="SynonymId">Synonym that supplied it.</param>
/// <param name="Term">The query words it matched, as typed.</param>
/// <param name="Replacement">What they were replaced with in the variant.</param>
public sealed record SuiteAppliedSynonym(int SynonymId, string Term, string Replacement);

/// <summary>A typo correction used by a search.</summary>
/// <param name="Word">The query word as typed, edge punctuation trimmed.</param>
/// <param name="Correction">The index term it was replaced with in the corrected variant; for a stemmed field this may be the stem.</param>
public sealed record SuiteAppliedCorrection(string Word, string Correction);

/// <summary>Custom data returned by a fired rule.</summary>
/// <param name="RuleId">Rule that returned it.</param>
/// <param name="Data">A JSON object of at most 1 KB.</param>
public sealed record SuiteRuleUserData(int RuleId, JsonElement Data);

/// <summary>A rule a search skipped instead of failing.</summary>
/// <param name="RuleId">The skipped rule.</param>
/// <param name="Type">Identifier of the condition or action type that caused the skip, as stored in the rule.</param>
/// <param name="Reason">Why the rule was skipped.</param>
public sealed record SuiteSkippedRule(int RuleId, string Type, SuiteRuleSkipReason Reason);

/// <summary>Why a search skipped a rule.</summary>
public enum SuiteRuleSkipReason
{
    /// <summary>No condition or action type is registered under the stored identifier.</summary>
    Unregistered,

    /// <summary>The stored settings cannot be read into the type's properties class, or name a field the index does not have.</summary>
    InvalidProperties,

    /// <summary>The condition or action threw, could not be created, or recorded an effect the search cannot apply.</summary>
    Failed,

    /// <summary>The search's time for custom conditions and actions ran out, or the request was canceled.</summary>
    Timeout,
}

/// <summary>One search hit.</summary>
/// <param name="ItemGuid">The document's ItemGuid, or null when missing or unparsable.</param>
/// <param name="Score">Relevance score; 0 for a pinned hit that did not rank organically within the fetched window.</param>
/// <param name="Fields">Stored fields; multi-valued fields keep every value.</param>
public sealed record SuiteSearchHit(
    Guid? ItemGuid,
    float Score,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Fields)
{
    /// <summary>Id of the rule that pinned this hit to its position, or null for an organic hit.</summary>
    public int? PinnedByRuleId { get; init; }
}

/// <summary>Counts for one facet dimension.</summary>
/// <param name="Dimension">Facet dimension name.</param>
/// <param name="Values">Top values with their counts.</param>
public sealed record SuiteFacet(string Dimension, IReadOnlyList<SuiteFacetValue> Values);

/// <summary>A facet value and its document count.</summary>
/// <param name="Label">Facet value.</param>
/// <param name="Count">Number of matching documents.</param>
public sealed record SuiteFacetValue(string Label, int Count);
