using CMS;
using CMS.Websites;

using Kentico.Builder.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Websites.FormAnnotations;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Widgets.Assets;
using XperienceCommunity.Lucene.Suite.Widgets.Components.PageSearch;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

[assembly: AssemblyDiscoverable]
[assembly: RegisterWidget(LuceneSuiteSearchBoxWidget.Identifier, typeof(LuceneSuiteSearchBoxWidget), "{$lucenesuite.widget.searchbox.name$}", typeof(LuceneSuiteSearchBoxWidgetProperties),
    Description = "{$lucenesuite.widget.searchbox.description$}", IconClass = "icon-magnifier", AllowCache = false)]
[assembly: RegisterWidget(LuceneSuiteResultsWidget.Identifier, typeof(LuceneSuiteResultsWidget), "{$lucenesuite.widget.results.name$}", typeof(LuceneSuiteResultsWidgetProperties),
    Description = "{$lucenesuite.widget.results.description$}", IconClass = "icon-list-bullets", AllowCache = false)]
[assembly: RegisterWidget(LuceneSuiteFiltersWidget.Identifier, typeof(LuceneSuiteFiltersWidget), "{$lucenesuite.widget.filters.name$}", typeof(LuceneSuiteFiltersWidgetProperties),
    Description = "{$lucenesuite.widget.filters.description$}", IconClass = "icon-funnel", AllowCache = false)]

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

/// <summary>Properties of the search box widget.</summary>
public sealed class LuceneSuiteSearchBoxWidgetProperties : IWidgetProperties
{
    /// <summary>The declared search whose suggestions the box offers; empty uses the page's search.</summary>
    [DropDownComponent(Label = "{$lucenesuite.widget.searchbox.search.label$}", ExplanationText = "{$lucenesuite.widget.searchbox.search.explain$}",
        DataProviderType = typeof(LuceneSuiteWidgetSearchOptionsProvider), Order = 1)]
    public string Search { get; set; } = string.Empty;

    /// <summary>Page showing the results; empty submits to the current page.</summary>
    [WebPageSelectorComponent(Label = "{$lucenesuite.widget.searchbox.resultspage.label$}", ExplanationText = "{$lucenesuite.widget.searchbox.resultspage.explain$}",
        MaximumPages = 1, Order = 2)]
    public IEnumerable<WebPageRelatedItem> ResultsPage { get; set; } = [];

    /// <summary>Input label and button text; empty uses the shipped string "Search" in the visitor's language.</summary>
    [TextInputComponent(Label = "{$lucenesuite.widget.searchbox.label.label$}", ExplanationText = "{$lucenesuite.widget.searchbox.label.explain$}", Order = 3)]
    public string? Label { get; set; }

    /// <summary>Input placeholder.</summary>
    [TextInputComponent(Label = "{$lucenesuite.widget.searchbox.placeholder.label$}", ExplanationText = "{$lucenesuite.widget.searchbox.placeholder.explain$}", Order = 4)]
    public string? Placeholder { get; set; }
}

/// <summary>Properties of the search results widget.</summary>
public sealed class LuceneSuiteResultsWidgetProperties : IWidgetProperties
{
    /// <summary>The declared search whose results the widget shows; empty uses the page's search.</summary>
    [DropDownComponent(Label = "{$lucenesuite.widget.results.search.label$}", ExplanationText = "{$lucenesuite.widget.results.search.explain$}",
        DataProviderType = typeof(LuceneSuiteWidgetSearchOptionsProvider), Order = 1)]
    public string Search { get; set; } = string.Empty;

    /// <summary>Whether to show the rule output ("Also searched", "Ignored", and a site's own rule output such as a banner).</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.widget.results.showruleoutput.label$}", ExplanationText = "{$lucenesuite.widget.results.showruleoutput.explain$}", Order = 2)]
    public bool ShowRuleOutput { get; set; } = true;

    /// <summary>Whether to show the Did you mean suggestion.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.widget.results.showdidyoumean.label$}", ExplanationText = "{$lucenesuite.widget.results.showdidyoumean.explain$}", Order = 3)]
    public bool ShowDidYouMean { get; set; } = true;

    /// <summary>Whether to show the result count.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.widget.results.showcount.label$}", ExplanationText = "{$lucenesuite.widget.results.showcount.explain$}", Order = 4)]
    public bool ShowCount { get; set; } = true;

    /// <summary>Whether to show the pagination.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.widget.results.showpagination.label$}", ExplanationText = "{$lucenesuite.widget.results.showpagination.explain$}", Order = 5)]
    public bool ShowPagination { get; set; } = true;
}

/// <summary>Properties of the search filters widget.</summary>
public sealed class LuceneSuiteFiltersWidgetProperties : IWidgetProperties
{
    /// <summary>The declared search whose filters the widget shows; empty uses the page's search.</summary>
    [DropDownComponent(Label = "{$lucenesuite.widget.filters.search.label$}", ExplanationText = "{$lucenesuite.widget.filters.search.explain$}",
        DataProviderType = typeof(LuceneSuiteWidgetSearchOptionsProvider), Order = 1)]
    public string Search { get; set; } = string.Empty;
}

/// <summary>Page Builder widget rendering <see cref="LuceneSuiteHtmlHelper.SearchBoxAsync"/> for a declared search.</summary>
/// <param name="pages">The declared searches.</param>
/// <param name="html">An HTML helper, contextualized to the widget's view when it renders.</param>
/// <param name="urls">Resolves the results page.</param>
/// <param name="logger">Logs a results page that cannot be resolved, at most once a minute.</param>
public sealed class LuceneSuiteSearchBoxWidget(SuiteSearchPages pages, IHtmlHelper html, IWebPageUrlRetriever urls, ILogger<LuceneSuiteSearchBoxWidget> logger) : ViewComponent
{
    /// <summary>Widget identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.SearchBox";

    private static readonly LogThrottle Failures = new(TimeProvider.System, TimeSpan.FromMinutes(1));

    /// <summary>
    /// Renders the search box, submitting to the results page resolved in the current page's language, or to the current page when none is chosen
    /// or it cannot be resolved; without a declared search, the editor message.
    /// </summary>
    /// <param name="widget">The widget's page and properties.</param>
    /// <returns>The box, the editor message, or nothing.</returns>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<LuceneSuiteSearchBoxWidgetProperties> widget)
    {
        var properties = widget.Properties;
        string search = WidgetSearch.Resolve(HttpContext, properties.Search);
        if (!WidgetSearch.IsDeclared(pages, search))
        {
            return WidgetSearch.Unconfigured(this, logger, properties.Search, search);
        }

        string? action = null;
        if (properties.ResultsPage?.FirstOrDefault() is { } page)
        {
            try
            {
                var url = await urls.Retrieve(page.WebPageGuid, widget.Page.LanguageName, LuceneSuiteHtmlHelper.Preview(HttpContext).KenticoPreview, HttpContext.RequestAborted);
                action = url?.RelativePath is { Length: > 0 } path ? Url.Content(path) : null;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (Failures.ShouldLog())
                {
                    logger.LogWarning(exception, "Lucene Suite search box could not resolve its results page {Page}; submitting to the current page.", page.WebPageGuid);
                }
            }
        }

        return new HtmlContentViewComponentResult(await WidgetSearch.Helper(this, html).SearchBoxAsync(search, action, properties.Label, properties.Placeholder));
    }
}

/// <summary>
/// Page Builder widget rendering a declared search's results: the search root around rule output, Did you mean, the count, the hits and the
/// pagination, each part but the hits optional.
/// </summary>
/// <param name="pages">The declared searches.</param>
/// <param name="html">An HTML helper, contextualized to the widget's view when it renders.</param>
/// <param name="logger">Logs a search that is not declared, at most once a minute.</param>
public sealed class LuceneSuiteResultsWidget(SuiteSearchPages pages, IHtmlHelper html, ILogger<LuceneSuiteResultsWidget> logger) : ViewComponent
{
    /// <summary>Widget identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.SearchResults";

    /// <summary>Renders the results of the page's search, the same markup as the tag helpers in a search root; without a declared search, the editor message.</summary>
    /// <param name="widget">The widget's page and properties.</param>
    /// <returns>The results, the editor message, or nothing.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components and widgets.</remarks>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<LuceneSuiteResultsWidgetProperties> widget)
    {
        var p = widget.Properties;
        string search = WidgetSearch.Resolve(HttpContext, p.Search);
        if (!WidgetSearch.IsDeclared(pages, search))
        {
            return WidgetSearch.Unconfigured(this, logger, p.Search, search);
        }

        var helper = WidgetSearch.Helper(this, html);
        var (start, end) = await helper.SearchRootAsync(search);
        var content = new HtmlContentBuilder().AppendHtml(start);
        if (p.ShowRuleOutput)
        {
            content.AppendHtml(await helper.RuleOutputAsync(search));
        }

        if (p.ShowDidYouMean)
        {
            content.AppendHtml(await helper.DidYouMeanAsync(search));
        }

        // Shown whenever natural-language filters changed the search, so a visitor always sees why and can search the words instead.
        content.AppendHtml(await helper.InterpretationAsync(search));

        if (p.ShowCount)
        {
            content.AppendHtml(await helper.StatsAsync(search));
        }

        content.AppendHtml(await helper.HitsAsync(search));
        if (p.ShowPagination)
        {
            content.AppendHtml(await helper.PaginationAsync(search));
        }

        return new HtmlContentViewComponentResult(content.AppendHtml(end));
    }
}

/// <summary>Page Builder widget rendering <see cref="LuceneSuiteHtmlHelper.FiltersAsync(string)"/> for a declared search.</summary>
/// <param name="pages">The declared searches.</param>
/// <param name="html">An HTML helper, contextualized to the widget's view when it renders.</param>
/// <param name="logger">Logs a search that is not declared, at most once a minute.</param>
public sealed class LuceneSuiteFiltersWidget(SuiteSearchPages pages, IHtmlHelper html, ILogger<LuceneSuiteFiltersWidget> logger) : ViewComponent
{
    /// <summary>Widget identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.SearchFilters";

    /// <summary>Renders the filters of the page's search; without a declared search, the editor message.</summary>
    /// <param name="widget">The widget's page and properties.</param>
    /// <returns>The filters, the editor message, or nothing.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components and widgets.</remarks>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<LuceneSuiteFiltersWidgetProperties> widget)
    {
        string search = WidgetSearch.Resolve(HttpContext, widget.Properties.Search);
        return WidgetSearch.IsDeclared(pages, search)
            ? new HtmlContentViewComponentResult(await WidgetSearch.Helper(this, html).FiltersAsync(search))
            : WidgetSearch.Unconfigured(this, logger, widget.Properties.Search, search);
    }
}

/// <summary>What the widgets share: the declared-search check, the component helper and the unconfigured state.</summary>
internal static class WidgetSearch
{
    /// <summary>The resource key of the message editors see on a widget whose own Search names no declared search.</summary>
    internal const string UnconfiguredKey = "lucenesuite.widget.unconfigured";

    /// <summary>The resource key of the message editors see on a widget on the page's search when the page sets none, or no declared one.</summary>
    internal const string UnconfiguredPageKey = "lucenesuite.widget.unconfigured.page";

    /// <summary>The resource key of the placeholder editors see in place of the filters in Page Builder edit mode.</summary>
    internal const string FiltersPlaceholderKey = "lucenesuite.widget.filters.placeholder";

    /// <summary>The resource key of the placeholder editors see in place of the results in Page Builder edit mode.</summary>
    internal const string ResultsPlaceholderKey = "lucenesuite.widget.results.placeholder";

    /// <summary>The view that shows editors <see cref="UnconfiguredKey"/> or <see cref="UnconfiguredPageKey"/>, the key being its model.</summary>
    private const string UnconfiguredView = "~/Views/Shared/LuceneSuite/Widgets/Unconfigured.cshtml";

    /// <summary>The resource key of the Search drop-down's first option, which leaves the widget on the page's search.</summary>
    internal const string PageSearchKey = "lucenesuite.widget.search.page";

    private static readonly LogThrottle Warnings = new(TimeProvider.System, TimeSpan.FromMinutes(1));

    /// <summary>The search a widget uses: its own Search property when set, otherwise the page's search.</summary>
    /// <param name="context">The request, which carries the page search set by <see cref="LuceneSuitePageSearchTagHelper"/>.</param>
    /// <param name="search">The widget's Search property; may be empty.</param>
    /// <returns>The search's name; empty when neither the widget nor the page sets one.</returns>
    public static string Resolve(HttpContext context, string? search) =>
        string.IsNullOrEmpty(search) ? LuceneSuitePageSearchTagHelper.Current(context) ?? string.Empty : search;

    /// <summary>Whether <paramref name="search"/> names a declared search.</summary>
    /// <param name="pages">The declared searches.</param>
    /// <param name="search">The widget's resolved search; may be empty.</param>
    /// <returns>True when a search is declared under that name, ignoring case.</returns>
    public static bool IsDeclared(SuiteSearchPages pages, string? search) =>
        !string.IsNullOrEmpty(search) && pages.Names.Contains(search, StringComparer.OrdinalIgnoreCase);

    /// <summary>The components' helper over the widget's view.</summary>
    /// <param name="component">The widget.</param>
    /// <param name="html">The widget's HTML helper; contextualized here.</param>
    /// <returns>The helper.</returns>
    public static LuceneSuiteHtmlHelper Helper(ViewComponent component, IHtmlHelper html)
    {
        ((IViewContextAware)html).Contextualize(component.ViewContext);
        return new LuceneSuiteHtmlHelper(html);
    }

    /// <summary>A widget without a declared search: the localized message for editors in Page Builder edit mode, nothing for visitors.</summary>
    /// <param name="component">The widget.</param>
    /// <param name="logger">Logs a name that is not declared (not an empty one), cut to the longest declared name, at most once a minute.</param>
    /// <param name="own">The widget's own Search property; empty means it is on the page's search, which picks the message.</param>
    /// <param name="search">The widget's resolved search.</param>
    /// <returns>The message view, or empty content.</returns>
    public static IViewComponentResult Unconfigured(ViewComponent component, ILogger logger, string? own, string? search)
    {
        if (!string.IsNullOrEmpty(search) && Warnings.ShouldLog())
        {
            // The name is editor input, so the log gets at most as much of it as a declared name can hold.
            logger.LogWarning("A Lucene Suite widget refers to search '{Search}', which is not declared; it renders nothing.",
                search.Length > SearchEventInfo.EndpointMaxLength ? search[..SearchEventInfo.EndpointMaxLength] : search);
        }

        return LuceneSuiteHtmlHelper.Preview(component.HttpContext).IsEditMode ? component.View(UnconfiguredView, string.IsNullOrEmpty(own) ? UnconfiguredPageKey : UnconfiguredKey) : component.Content(string.Empty);
    }
}

/// <summary>Strings of the widgets' editor-only markup in the editor's admin UI language; replaceable in tests, which run without Kentico.</summary>
internal interface ISuiteEditorStrings
{
    /// <summary>The string registered under <paramref name="key"/>.</summary>
    /// <param name="context">The Page Builder request.</param>
    /// <param name="key">The resource key.</param>
    /// <returns>The localized string.</returns>
    string Get(HttpContext context, string key);
}

/// <summary>Reads the strings through Kentico's builder localization, which picks the editor's admin UI language and falls back to English.</summary>
internal sealed class KenticoEditorStrings : ISuiteEditorStrings
{
    /// <inheritdoc/>
    public string Get(HttpContext context, string key) => context.RequestServices.GetRequiredService<IAdminBuildersLocalizationService>().GetString(key);
}
