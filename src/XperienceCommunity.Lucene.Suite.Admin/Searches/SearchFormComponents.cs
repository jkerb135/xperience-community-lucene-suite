using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;

namespace XperienceCommunity.Lucene.Suite.Admin.Searches;

/// <summary>A field of the index's document definition as the search editor offers it.</summary>
/// <param name="Name">The field's Lucene name, stored in the search.</param>
/// <param name="DisplayName">The name shown to people.</param>
/// <param name="Kinds">The filter kinds the field supports: <c>values</c>, <c>range</c>, <c>yesNo</c>, <c>sort</c>.</param>
/// <param name="IsDate">Whether the field holds dates, so a range's bounds are ISO dates (<c>yyyy-MM-dd</c>, UTC).</param>
public sealed record SearchFieldOption(string Name, string DisplayName, IReadOnlyList<string> Kinds, bool IsDate);

/// <summary>Client properties of the search editor's row components (show only, filters for visitors, sort options).</summary>
public sealed class SearchRowsClientProperties : FormComponentClientProperties<string>
{
    /// <summary>The fields a row may use, in the document definition's order.</summary>
    public IReadOnlyList<SearchFieldOption> Fields { get; set; } = [];

    /// <summary>Most rows.</summary>
    public int MaxRows { get; set; }

    /// <summary>Most values per show-only row.</summary>
    public int MaxValues { get; set; } = SuiteShowOnly.MaxValues;

    /// <summary>Longest show-only value, in characters.</summary>
    public int MaxValueLength { get; set; } = SuiteShowOnly.MaxValueLength;

    /// <summary>Longest label, in characters.</summary>
    public int MaxLabelLength { get; set; } = StoredSearchLimits.MaxLabelLength;

    /// <summary>The callout shown, with the rows empty and read-only, when the index's strategy has no registered document; null otherwise.</summary>
    public string? Unregistered { get; set; }

    /// <summary>The problems of the stored or submitted search, by JSON path (for example <c>filters[2].field</c>); empty when there are none.</summary>
    public IReadOnlyList<RuleError> Errors { get; set; } = [];
}

/// <summary>Shared server side of the search editor's row components: the page gives each its fields, the registration callout and the problems.</summary>
public abstract class SearchRowsFormComponent : FormComponent<SearchRowsClientProperties, string>
{
    /// <summary>The fields a row may use; set by the search edit pages from the page's index.</summary>
    internal IReadOnlyList<SearchFieldOption> Fields { get; set; } = [];

    /// <summary>The callout text without a registered document, or null; set by the search edit pages.</summary>
    internal string? Unregistered { get; set; }

    /// <summary>The problems at this component's paths; set by the search edit pages.</summary>
    internal IReadOnlyList<RuleError> Errors { get; set; } = [];

    /// <summary>The JSON member the component edits: <c>showOnly</c>, <c>filters</c> or <c>sorts</c>.</summary>
    internal abstract string Path { get; }

    /// <summary>Most rows of this kind.</summary>
    private protected abstract int MaxRows { get; }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(SearchRowsClientProperties clientProperties)
    {
        clientProperties.Fields = Fields;
        clientProperties.MaxRows = MaxRows;
        clientProperties.Unregistered = Unregistered;
        clientProperties.Errors = LuceneSuiteAdminResources.Localized(Errors);
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Edits a search's show-only rows: a JSON array of <c>{ "field", "values": [] }</c>.</summary>
[ComponentAttribute(typeof(SearchShowOnlyComponentAttribute))]
public sealed class SearchShowOnlyFormComponent : SearchRowsFormComponent
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/SearchShowOnly";

    /// <inheritdoc />
    internal override string Path => "showOnly";

    /// <inheritdoc />
    private protected override int MaxRows => SuiteShowOnly.MaxFields;
}

/// <summary>Edits a search's visitor filters: a JSON array of <c>{ "key", "field", "kind", "label", "min", "max" }</c>.</summary>
[ComponentAttribute(typeof(SearchFiltersComponentAttribute))]
public sealed class SearchFiltersFormComponent : SearchRowsFormComponent
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/SearchFilters";

    /// <inheritdoc />
    internal override string Path => "filters";

    /// <inheritdoc />
    private protected override int MaxRows => StoredSearchLimits.MaxFilters;
}

/// <summary>Edits a search's sort options besides relevance: a JSON array of <c>{ "key", "field", "direction", "label" }</c>.</summary>
[ComponentAttribute(typeof(SearchSortsComponentAttribute))]
public sealed class SearchSortsFormComponent : SearchRowsFormComponent
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/SearchSorts";

    /// <inheritdoc />
    internal override string Path => "sorts";

    /// <inheritdoc />
    private protected override int MaxRows => StoredSearchLimits.MaxSorts;
}

/// <summary>A message shown above the search form.</summary>
/// <param name="Type"><c>warning</c> or <c>error</c>.</param>
/// <param name="Text">Plain text.</param>
public sealed record SearchNotice(string Type, string Text);

/// <summary>Client properties of <see cref="SearchStatusFormComponent"/>.</summary>
public sealed class SearchStatusClientProperties : FormComponentClientProperties<string>
{
    /// <summary>The messages to show above the form, in order.</summary>
    public IReadOnlyList<SearchNotice> Notices { get; set; } = [];

    /// <summary>Whether the last save was refused because someone else changed the search.</summary>
    public bool Conflict { get; set; }
}

/// <summary>Display only: the shadowed, not-served and unreadable messages and the stale-save notice above the search form; never stored.</summary>
[ComponentAttribute(typeof(SearchStatusComponentAttribute))]
public sealed class SearchStatusFormComponent : FormComponent<SearchStatusClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/SearchStatus";

    /// <summary>The messages to show; set by the search edit pages.</summary>
    internal IReadOnlyList<SearchNotice> Notices { get; set; } = [];

    /// <summary>Set by the search edit pages when a save was refused because someone else changed the search.</summary>
    internal bool Conflict { get; set; }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(SearchStatusClientProperties clientProperties)
    {
        clientProperties.Notices = Notices;
        clientProperties.Conflict = Conflict;
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Client properties of <see cref="SearchSampleFormComponent"/>.</summary>
public sealed class SearchSampleClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Longest Preview query, in characters.</summary>
    public int MaxQueryLength { get; set; } = SearchExecutor.MaxTextLength;

    /// <summary>The index's languages Preview can search in, with their display names; empty for an index with one or none, which hides the choice.</summary>
    public IReadOnlyList<SearchLanguageChoice> Languages { get; set; } = [];
}

/// <summary>Display only: the sample results under the result fields and the Preview button and panel; never stored.</summary>
[ComponentAttribute(typeof(SearchSampleComponentAttribute))]
public sealed class SearchSampleFormComponent : FormComponent<SearchSampleClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/SearchSample";

    /// <summary>The index's languages for Preview; set by the search edit pages.</summary>
    internal IReadOnlyList<SearchLanguageChoice> Languages { get; set; } = [];

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(SearchSampleClientProperties clientProperties)
    {
        clientProperties.Languages = Languages;
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Edits the property with <see cref="SearchShowOnlyFormComponent"/>.</summary>
public sealed class SearchShowOnlyComponentAttribute : FormComponentAttribute;

/// <summary>Edits the property with <see cref="SearchFiltersFormComponent"/>.</summary>
public sealed class SearchFiltersComponentAttribute : FormComponentAttribute;

/// <summary>Edits the property with <see cref="SearchSortsFormComponent"/>.</summary>
public sealed class SearchSortsComponentAttribute : FormComponentAttribute;

/// <summary>Shows the property with <see cref="SearchStatusFormComponent"/>.</summary>
public sealed class SearchStatusComponentAttribute : FormComponentAttribute;

/// <summary>Shows the property with <see cref="SearchSampleFormComponent"/>.</summary>
public sealed class SearchSampleComponentAttribute : FormComponentAttribute;

/// <summary>The search form's current (unsaved) values, as the client holds them; the arguments of the search edit pages' commands.</summary>
public class SearchDraftArguments
{
    /// <summary>The search name.</summary>
    public string? Name { get; set; }

    /// <summary>Results per page.</summary>
    public int? PageSize { get; set; }

    /// <summary>Whether searches are recorded in Search reports.</summary>
    public bool Track { get; set; } = true;

    /// <summary>The title field.</summary>
    public string? TitleField { get; set; }

    /// <summary>The link field.</summary>
    public string? UrlField { get; set; }

    /// <summary>The summary field; empty for none.</summary>
    public string? SummaryField { get; set; }

    /// <summary>The show-only rows' JSON.</summary>
    public string? ShowOnly { get; set; }

    /// <summary>The visitor filters' JSON.</summary>
    public string? Filters { get; set; }

    /// <summary>The sort options' JSON.</summary>
    public string? Sorts { get; set; }
}

/// <summary>Arguments of the Preview command: the form's values plus what the panel's visitor entered.</summary>
public sealed class SearchPreviewArguments : SearchDraftArguments
{
    /// <summary>The query text; at most 256 characters.</summary>
    public string? Query { get; set; }

    /// <summary>The panel's filter and sort values by URL key, as a visitor's query string holds them.</summary>
    public Dictionary<string, string[]> Values { get; set; } = [];

    /// <summary>Code name of the language searched, as on a visitor's page in that language; null searches every language. Must be one the index lists.</summary>
    public string? LanguageName { get; set; }
}

/// <summary>Arguments of the CheckName command.</summary>
public sealed class SearchNameArguments
{
    /// <summary>The proposed name.</summary>
    public string? Name { get; set; }
}

/// <summary>Arguments of the FieldValues command.</summary>
public sealed class SearchFieldValuesArguments
{
    /// <summary>The field's Lucene name.</summary>
    public string? Field { get; set; }

    /// <summary>Text the values must contain, ignoring case; empty for the most frequent values. At most 256 characters.</summary>
    public string? Search { get; set; }

    /// <summary>
    /// Exact, case-sensitive values to look up in the index, such as the chosen ones and the typed text. Only the first 21 (a condition's 20
    /// values and the typed one) are read, and of those none over 256 characters.
    /// </summary>
    public string[]? Check { get; set; }
}

/// <summary>One result as the admin shows it: only the mapped title, link and summary.</summary>
/// <param name="Title">The title; the item's GUID when the title field is empty.</param>
/// <param name="Url">A safe link (root-relative path or absolute http or https URL), or null.</param>
/// <param name="Summary">The summary, or null.</param>
public sealed record SearchHitView(string Title, string? Url, string? Summary);

/// <summary>Result of the SampleDocuments command.</summary>
public sealed class SearchSampleResult
{
    /// <summary>The first documents that match the form's show-only conditions, with the form's result fields when they pass the checks, else the default fields.</summary>
    public IReadOnlyList<SearchHitView> Hits { get; init; } = [];

    /// <summary>Why the sample could not be loaded, or null.</summary>
    public string? Error { get; init; }

    /// <summary>Why there are no documents although nothing failed (the show-only conditions are incomplete or match nothing), or null.</summary>
    public string? Note { get; init; }
}

/// <summary>One filter or the sort control of a Preview, as the default widgets would offer it.</summary>
/// <param name="Name">The URL key.</param>
/// <param name="Label">The heading.</param>
/// <param name="Kind"><c>values</c>, <c>range</c>, <c>yesNo</c> or <c>sort</c>.</param>
/// <param name="Value">The bound value, or null.</param>
/// <param name="Data">The filter type's data (a range's bounds), or null.</param>
/// <param name="Options">The choices with counts, or null for filter types without options.</param>
/// <param name="IsDate">Whether the filter is a range on a date field, so the panel asks for dates.</param>
public sealed record SearchPreviewFilter(string Name, string Label, string Kind, object? Value, object? Data, IReadOnlyList<SuiteFilterOption>? Options, bool IsDate);

/// <summary>Result of the Preview command; nothing is saved or recorded.</summary>
public sealed class SearchPreviewResult
{
    /// <summary>Why the search did not run (the query is too long, the form can't be served, the search failed), or null.</summary>
    public string? Error { get; init; }

    /// <summary>The form's problems by JSON path when it can't be served; empty otherwise.</summary>
    public IReadOnlyList<RuleError> Errors { get; init; } = [];

    /// <summary>Matching documents.</summary>
    public int TotalHits { get; init; }

    /// <summary>The first page of results.</summary>
    public IReadOnlyList<SearchHitView> Hits { get; init; } = [];

    /// <summary>The visible filters and the sort control, in the form's order.</summary>
    public IReadOnlyList<SearchPreviewFilter> Filters { get; init; } = [];
}

/// <summary>Result of the FieldValues command.</summary>
public sealed class SearchFieldValuesResult
{
    /// <summary>The values with their document counts, most frequent first.</summary>
    public IReadOnlyList<SearchFieldValueView> Values { get; init; } = [];

    /// <summary>The values of <see cref="SearchFieldValuesArguments.Check"/> no document holds; a value that was not looked up is not listed.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>Why nothing was loaded, or null.</summary>
    public string? Error { get; init; }
}

/// <summary>One indexed value of a field.</summary>
/// <param name="Value">The value.</param>
/// <param name="Count">Live documents holding it.</param>
public sealed record SearchFieldValueView(string Value, int Count);
