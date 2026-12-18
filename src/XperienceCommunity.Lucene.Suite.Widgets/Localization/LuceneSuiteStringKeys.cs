namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>
/// The keys of the Suite's visitor strings, for <see cref="LuceneSuiteText"/> and for a site's own resources. A plural key is a base name; its
/// resource entries add a CLDR category (<c>Results.Count.One</c>, <c>Results.Count.Other</c>), and every set needs <c>Other</c>.
/// </summary>
public static class LuceneSuiteStringKeys
{
    /// <summary>The search box's label and button text: "Search".</summary>
    public const string SearchBoxLabel = "SearchBox.Label";

    /// <summary>The suggestion list's accessible name: "Suggestions".</summary>
    public const string SearchBoxSuggestionsLabel = "SearchBox.SuggestionsLabel";

    /// <summary>The results section's accessible name: "Search results".</summary>
    public const string ResultsAriaLabel = "Results.AriaLabel";

    /// <summary>The status of a search whose URL values were rejected.</summary>
    public const string ResultsInvalid = "Results.Invalid";

    /// <summary>The status of a search that failed or was rate-limited.</summary>
    public const string ResultsUnavailable = "Results.Unavailable";

    /// <summary>The status of a page past the last result: "No results on this page."</summary>
    public const string ResultsEmptyPage = "Results.EmptyPage";

    /// <summary>The link from an empty page to page 1: "Go to the first page".</summary>
    public const string ResultsFirstPage = "Results.FirstPage";

    /// <summary>Plural: the result count without query text, with <c>{count}</c>: "{count} results".</summary>
    public const string ResultsCount = "Results.Count";

    /// <summary>Plural: the result count with the query, with <c>{count}</c> and <c>{query}</c>: "{count} results for “{query}”".</summary>
    public const string ResultsCountFor = "Results.CountFor";

    /// <summary>The suggested correction, with <c>{suggestion}</c> as the link: "Did you mean {suggestion}?".</summary>
    public const string DidYouMean = "DidYouMean";

    /// <summary>The natural-language notice, with <c>{filters}</c> (the applied filters' labels) and <c>{text}</c>: "Showing {filters} for “{text}”".</summary>
    public const string InterpretationShowing = "Interpretation.Showing";

    /// <summary>The natural-language notice when no words were left, with <c>{filters}</c>: "Showing {filters}".</summary>
    public const string InterpretationShowingFilters = "Interpretation.ShowingFilters";

    /// <summary>The natural-language notice's link that searches the text as typed: "Search the words instead".</summary>
    public const string InterpretationSearchWords = "Interpretation.SearchWords";

    /// <summary>The filters' accessible name: "Filters".</summary>
    public const string FiltersAriaLabel = "Filters.AriaLabel";

    /// <summary>The link that removes every filter: "Clear all filters".</summary>
    public const string FiltersClearAll = "Filters.ClearAll";

    /// <summary>The link that removes one filter, with <c>{label}</c>: "Clear {label}".</summary>
    public const string FilterClear = "Filter.Clear";

    /// <summary>The marker of a selected option: "selected".</summary>
    public const string FilterSelected = "Filter.Selected";

    /// <summary>An option's count, with <c>{count}</c>: "({count})".</summary>
    public const string FilterCount = "Filter.Count";

    /// <summary>The range filter's lower bound label: "From".</summary>
    public const string RangeFrom = "Range.From";

    /// <summary>The range filter's upper bound label: "To".</summary>
    public const string RangeTo = "Range.To";

    /// <summary>The button of the range and sort forms: "Apply".</summary>
    public const string FilterApply = "Filter.Apply";

    /// <summary>The accessible name of the range and sort buttons, with <c>{label}</c>: "Apply {label}".</summary>
    public const string FilterApplyAriaLabel = "Filter.ApplyAriaLabel";

    /// <summary>The sort option of relevance order when the declaration sets no label: "Relevance".</summary>
    public const string SortRelevance = "Sort.Relevance";

    /// <summary>The pagination's accessible name: "Search results pages".</summary>
    public const string PaginationAriaLabel = "Pagination.AriaLabel";

    /// <summary>The link to the previous page: "Previous".</summary>
    public const string PaginationPrevious = "Pagination.Previous";

    /// <summary>The link to the next page: "Next".</summary>
    public const string PaginationNext = "Pagination.Next";

    /// <summary>The words synonyms added, with <c>{words}</c>: "Also searched: {words}".</summary>
    public const string RuleOutputAlsoSearched = "RuleOutput.AlsoSearched";

    /// <summary>The words the search ignored, with <c>{words}</c>: "Ignored: {words}".</summary>
    public const string RuleOutputIgnored = "RuleOutput.Ignored";

    /// <summary>The text between the words of a list: ", ".</summary>
    public const string ListSeparator = "List.Separator";

    /// <summary>Plural: the scripts' announcement of the listed suggestions, with <c>{count}</c>: "{count} suggestions available".</summary>
    public const string SuggestionsAvailable = "Suggestions.Available";

    /// <summary>The autocomplete's default name of the query suggestions group: "Suggested searches".</summary>
    public const string AutocompleteSuggestions = "Autocomplete.Suggestions";

    /// <summary>The autocomplete's default name of the type-ahead hits group: "Results".</summary>
    public const string AutocompleteResults = "Autocomplete.Results";

    /// <summary>The accessible name of the autocomplete's Did you mean group: "Did you mean".</summary>
    public const string AutocompleteDidYouMeanLabel = "Autocomplete.DidYouMeanLabel";

    /// <summary>The autocomplete's default name of the recent searches group: "Recent searches".</summary>
    public const string AutocompleteRecent = "Autocomplete.Recent";

    /// <summary>The autocomplete's announcement after the recent searches are cleared: "Recent searches cleared".</summary>
    public const string AutocompleteRecentCleared = "Autocomplete.RecentCleared";

    /// <summary>The plural base keys, whose entries carry a category suffix.</summary>
    internal static readonly string[] Plurals = [ResultsCount, ResultsCountFor, SuggestionsAvailable];
}
