using System.Text.Json;

namespace XperienceCommunity.Lucene.Suite.Ai;

/// <summary>The Lucene indexes and the report segments, as <see cref="SuiteAiFunctions.ListIndexes"/> returns them.</summary>
/// <param name="Indexes">Every Kentico Lucene index, by name.</param>
/// <param name="Segments">The report segments, by name; their IDs filter the report functions.</param>
public sealed record SuiteAiIndexList(IReadOnlyList<SuiteAiIndex> Indexes, IReadOnlyList<SuiteAiSegment> Segments);

/// <summary>A Lucene index with the Suite's settings that shape its results.</summary>
/// <param name="Name">The index name the other functions take.</param>
/// <param name="Languages">The content languages it indexes.</param>
/// <param name="RankingMethod">The ranking method's identifier; null for the standard ranking.</param>
/// <param name="SearchedFields">The searched fields and their weights, highest first; the first is the title field.</param>
/// <param name="TypoTolerance">Whether searches also search a typo-corrected variant of the text.</param>
/// <param name="SynonymMaxExpansions">The most synonym variants one search adds.</param>
public sealed record SuiteAiIndex(
    string Name,
    IReadOnlyList<string> Languages,
    string? RankingMethod,
    IReadOnlyList<SuiteAiFieldWeight> SearchedFields,
    bool TypoTolerance,
    int SynonymMaxExpansions);

/// <summary>A searched field and its weight.</summary>
/// <param name="Field">The field name.</param>
/// <param name="Weight">Its score weight.</param>
public sealed record SuiteAiFieldWeight(string Field, float Weight);

/// <summary>A report segment.</summary>
/// <param name="Id">The ID the report functions take as <c>segment</c>.</param>
/// <param name="Name">Its name.</param>
/// <param name="Enabled">Whether it still records new searches; a disabled segment keeps its history.</param>
public sealed record SuiteAiSegment(int Id, string Name, bool Enabled);

/// <summary>The search totals of a date range. Rates are fractions from 0 to 1, null when their denominator is zero.</summary>
/// <param name="Searches">Searches (a search and its next pages and refinements count once).</param>
/// <param name="NoResultSearches">Searches that found nothing.</param>
/// <param name="NoResultRate">No-result searches ÷ searches.</param>
/// <param name="ClickThroughRate">Searches with a result click ÷ searches.</param>
/// <param name="ConversionRate">Searches followed by a conversion ÷ searches.</param>
/// <param name="AverageClickPosition">Average 1-based position of clicked results.</param>
/// <param name="DidYouMeanShownSearches">Searches that showed a Did you mean suggestion.</param>
/// <param name="DidYouMeanHelpedRate">Searches whose followed suggestion found results ÷ searches that showed one.</param>
/// <param name="PreviousSearches">Searches in the range of the same length just before.</param>
/// <param name="CompleteThrough">The last UTC day counted; later days are not counted yet.</param>
public sealed record SuiteAiOverview(
    long Searches,
    long NoResultSearches,
    double? NoResultRate,
    double? ClickThroughRate,
    double? ConversionRate,
    double? AverageClickPosition,
    long DidYouMeanShownSearches,
    double? DidYouMeanHelpedRate,
    long PreviousSearches,
    DateOnly? CompleteThrough);

/// <summary>The most searched (or worst) queries of a range.</summary>
/// <param name="Queries">The queries, in the requested order.</param>
/// <param name="TotalQueries">How many queries the order holds, beyond the ones returned.</param>
/// <param name="OtherSearches">Searches of queries too rare to be named, which no row shows.</param>
/// <param name="CompleteThrough">The last UTC day counted.</param>
public sealed record SuiteAiQueryPage(IReadOnlyList<SuiteAiQuery> Queries, int TotalQueries, long OtherSearches, DateOnly? CompleteThrough);

/// <summary>One query's numbers over a range. Rates are fractions from 0 to 1.</summary>
/// <param name="Query">The query as recorded, lower-cased, with emails and long numbers masked; empty for searches without text.</param>
/// <param name="Searches">Searches.</param>
/// <param name="NoResultSearches">Searches that found nothing.</param>
/// <param name="ClickThroughRate">Searches with a result click ÷ searches.</param>
/// <param name="AverageClickPosition">Average 1-based position of clicked results.</param>
/// <param name="LatencyP50Ms">Median response time in milliseconds; null when not measured or slower than the slowest bucket.</param>
/// <param name="LatencyP95Ms">95th percentile response time in milliseconds; null as for the median.</param>
/// <param name="DidYouMeanShownSearches">Searches that showed a Did you mean suggestion.</param>
/// <param name="DidYouMeanText">The suggestion shown most, in the <c>did_you_mean</c> order only.</param>
public sealed record SuiteAiQuery(
    string Query,
    long Searches,
    long NoResultSearches,
    double? ClickThroughRate,
    double? AverageClickPosition,
    int? LatencyP50Ms,
    int? LatencyP95Ms,
    long DidYouMeanShownSearches,
    string? DidYouMeanText);

/// <summary>The items clicked from searches in a range.</summary>
/// <param name="Items">The items, in the requested order.</param>
/// <remarks>
/// It has no total: counting only the items every visitor may see would mean resolving every clicked item in the index, and a count of all of
/// them would tell how many secured items were clicked.
/// </remarks>
public sealed record SuiteAiItemPage(IReadOnlyList<SuiteAiItem> Items);

/// <summary>One clicked item.</summary>
/// <param name="ItemGuid">The item's GUID in the index (a page's web page item GUID).</param>
/// <param name="Title">Its title in the index.</param>
/// <param name="ContentType">Its content type, when the index stores one.</param>
/// <param name="ClickedSearches">Searches in which it was clicked.</param>
/// <param name="Conversions">Conversions attributed to searches that led to it.</param>
/// <param name="AverageClickPosition">Its average 1-based position when clicked.</param>
public sealed record SuiteAiItem(Guid ItemGuid, string? Title, string? ContentType, long ClickedSearches, long Conversions, double? AverageClickPosition);

/// <summary>The search insights of a range: queries worth acting on.</summary>
/// <param name="Findings">The findings, most important first.</param>
/// <param name="QueriesConsidered">How many queries were examined.</param>
/// <param name="CompleteThrough">The last UTC day counted.</param>
public sealed record SuiteAiInsights(IReadOnlyList<SuiteAiInsight> Findings, int QueriesConsidered, DateOnly? CompleteThrough);

/// <summary>One insight. Rates are fractions from 0 to 1.</summary>
/// <param name="Kind">
/// <c>content_gap</c> (searches find nothing), <c>relevance_miss</c> (results are rarely clicked), <c>buried_answer</c> (clicks go to low
/// positions), <c>slow_query</c> or <c>regression</c> (worse than the previous range).
/// </param>
/// <param name="Query">The query, masked as in <see cref="SuiteAiQuery.Query"/>.</param>
/// <param name="Searches">Its searches in the range.</param>
/// <param name="AffectedSearches">The searches the finding is about (for example the no-result ones).</param>
/// <param name="NoResultRate">No-result searches ÷ searches.</param>
/// <param name="ClickThroughRate">Searches with a result click ÷ searches.</param>
/// <param name="AverageClickPosition">Average 1-based position of clicked results.</param>
/// <param name="LatencyP95Ms">95th percentile response time in milliseconds; null when not measured or slower than the slowest bucket.</param>
/// <param name="PreviousSearches">Its searches in the previous range.</param>
/// <param name="FiredRules">Names of the rules that already fire for the query.</param>
/// <param name="HasSynonyms">Whether a synonym already applies to the query.</param>
public sealed record SuiteAiInsight(
    string Kind,
    string Query,
    long Searches,
    long AffectedSearches,
    double? NoResultRate,
    double? ClickThroughRate,
    double? AverageClickPosition,
    int? LatencyP95Ms,
    long PreviousSearches,
    IReadOnlyList<string> FiredRules,
    bool HasSynonyms);

/// <summary>The synonyms of an index.</summary>
/// <param name="Synonyms">The synonyms, oldest first.</param>
/// <param name="Truncated">True when the index has more than were returned.</param>
public sealed record SuiteAiSynonymList(IReadOnlyList<SuiteAiSynonym> Synonyms, bool Truncated);

/// <summary>A synonym.</summary>
/// <param name="Kind"><c>twoWay</c> (every term finds the others) or <c>oneWay</c> (the input also finds the terms).</param>
/// <param name="Input">The one-way input; null for two-way.</param>
/// <param name="Terms">The terms.</param>
/// <param name="Status"><c>draft</c>, <c>scheduled</c>, <c>published</c> (searches use it now) or <c>unpublished</c>.</param>
/// <param name="Valid">False for a stored synonym that no longer passes validation; searches skip it.</param>
public sealed record SuiteAiSynonym(string Kind, string? Input, IReadOnlyList<string> Terms, string Status, bool Valid);

/// <summary>A stopword set of an index.</summary>
/// <param name="Name">The set's name.</param>
/// <param name="Status"><c>draft</c>, <c>scheduled</c>, <c>published</c> (searches use it now) or <c>unpublished</c>.</param>
/// <param name="Words">Its words; empty when the stored set is not valid.</param>
public sealed record SuiteAiStopwordSet(string Name, string Status, IReadOnlyList<string> Words);

/// <summary>The rules of an index.</summary>
/// <param name="Rules">The rules, by priority.</param>
/// <param name="Truncated">True when the index has more than were returned.</param>
public sealed record SuiteAiRuleList(IReadOnlyList<SuiteAiRule> Rules, bool Truncated);

/// <summary>A rule in the JSON shape <c>validate_rule</c> takes.</summary>
/// <param name="Guid">The rule's GUID.</param>
/// <param name="IndexName">Its index.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description.</param>
/// <param name="PublishedFromUtc">When it goes live, in UTC; null for a draft that never fires, which is what a proposal is saved as.</param>
/// <param name="PublishedUntilUtc">When it stops firing, in UTC; null while it stays live.</param>
/// <param name="Match"><c>any</c> or <c>all</c> of the groups must match.</param>
/// <param name="Groups">The condition groups; none fires on every search.</param>
/// <param name="Actions">What it does when it fires.</param>
public sealed record SuiteAiRule(
    Guid Guid,
    string IndexName,
    string Name,
    string? Description,
    DateTime? PublishedFromUtc,
    DateTime? PublishedUntilUtc,
    string Match,
    IReadOnlyList<SuiteAiRuleGroup> Groups,
    IReadOnlyList<SuiteAiRuleEntry> Actions)
{
    /// <summary>Lower runs first; 10 when a proposal leaves it out.</summary>
    public int Priority { get; init; } = 10;
}

/// <summary>A condition group of a rule.</summary>
/// <param name="Match"><c>any</c> or <c>all</c> of the conditions must match.</param>
/// <param name="Conditions">The conditions.</param>
public sealed record SuiteAiRuleGroup(string Match, IReadOnlyList<SuiteAiRuleEntry> Conditions);

/// <summary>A rule condition or action.</summary>
/// <param name="Type">The registered type identifier, such as <c>queryText</c> or <c>pin</c>.</param>
/// <param name="Properties">Its settings object; null when the type has none.</param>
public sealed record SuiteAiRuleEntry(string Type, JsonElement? Properties);

/// <summary>What applies to a query now.</summary>
/// <param name="Query">The query, masked as in <see cref="SuiteAiQuery.Query"/>.</param>
/// <param name="Synonyms">The synonym substitutions searches make.</param>
/// <param name="RemovedStopwords">The words searches ignore.</param>
/// <param name="Rules">The rules that fire, or might fire, by priority.</param>
public sealed record SuiteAiQueryExplanation(
    string Query,
    IReadOnlyList<SuiteAiSynonymUse> Synonyms,
    IReadOnlyList<string> RemovedStopwords,
    IReadOnlyList<SuiteAiRuleMatch> Rules);

/// <summary>A synonym substitution.</summary>
/// <param name="Term">The words of the query it matches.</param>
/// <param name="Replacement">What the search also looks for.</param>
public sealed record SuiteAiSynonymUse(string Term, string Replacement);

/// <summary>A rule that fires for a query, or might.</summary>
/// <param name="Name">The rule's name.</param>
/// <param name="Status"><c>fires</c>, or <c>not_evaluated</c> when it depends on something the query alone does not decide.</param>
/// <param name="Reason">Why it was not evaluated; null when it fires.</param>
public sealed record SuiteAiRuleMatch(string Name, string Status, string? Reason);

/// <summary>The outcome of validating a proposed synonym; nothing is saved.</summary>
/// <param name="Valid">Whether the admin would accept it.</param>
/// <param name="Errors">What is wrong, by field path.</param>
/// <param name="Synonym">The synonym as it would be saved, normalized; null when not valid.</param>
public sealed record SuiteAiSynonymValidation(bool Valid, IReadOnlyList<SuiteAiValidationError> Errors, SuiteAiSynonym? Synonym);

/// <summary>The outcome of validating a proposed rule; nothing is saved.</summary>
/// <param name="Valid">Whether the admin would accept it.</param>
/// <param name="Errors">What is wrong, by path in the rule's JSON.</param>
public sealed record SuiteAiRuleValidation(bool Valid, IReadOnlyList<SuiteAiValidationError> Errors);

/// <summary>One validation error.</summary>
/// <param name="Path">The field path, such as <c>terms[2]</c> or <c>groups[0].conditions[1].properties</c>.</param>
/// <param name="Message">What is wrong.</param>
public sealed record SuiteAiValidationError(string Path, string Message);

/// <summary>The result a function returns instead of throwing when its input is not valid.</summary>
/// <param name="Error">What is wrong, in words a model can act on.</param>
public sealed record SuiteAiError(string Error);
