using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Widgets.Components;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Assets;

/// <summary>
/// Writes the widgets' stylesheet and script tags from the site's layout, like Kentico's <c>page-builder-styles</c> and
/// <c>page-builder-scripts</c>, and renders the search components of declared searches. Get one with <see cref="HtmlHelperExtensions.LuceneSuite"/>.
/// The components and widgets stop printing their own tags only when <see cref="SuiteWidgetsOptions.AssetsInLayout"/> is on; the helpers write the same tags either way.
/// </summary>
public sealed class LuceneSuiteHtmlHelper
{
    private const string AssetsPath = "/_content/XperienceCommunity.Lucene.Suite.Widgets/";

    /// <summary>The search box view; a site overrides it by placing a view at the same path.</summary>
    private const string SearchBoxView = "~/Views/Shared/LuceneSuite/SearchBox.cshtml";

    /// <summary>The hits view; a site overrides it by placing a view at the same path.</summary>
    private const string HitsView = "~/Views/Shared/LuceneSuite/Hits.cshtml";

    /// <summary>The filters view; a site overrides it by placing a view at the same path.</summary>
    private const string FiltersView = "~/Views/Shared/LuceneSuite/Filters.cshtml";

    /// <summary>The single filter view; a site overrides it by placing a view at the same path.</summary>
    private const string FilterView = "~/Views/Shared/LuceneSuite/Filter.cshtml";

    /// <summary>The result count view; a site overrides it by placing a view at the same path.</summary>
    private const string StatsView = "~/Views/Shared/LuceneSuite/Stats.cshtml";

    /// <summary>The Did you mean view; a site overrides it by placing a view at the same path.</summary>
    private const string DidYouMeanView = "~/Views/Shared/LuceneSuite/DidYouMean.cshtml";

    /// <summary>The natural-language notice view; a site overrides it by placing a view at the same path.</summary>
    private const string InterpretationView = "~/Views/Shared/LuceneSuite/Interpretation.cshtml";

    /// <summary>The pagination view; a site overrides it by placing a view at the same path.</summary>
    private const string PaginationView = "~/Views/Shared/LuceneSuite/Pagination.cshtml";

    /// <summary>The rule output view; a site overrides it by placing a view at the same path.</summary>
    private const string RuleOutputView = "~/Views/Shared/LuceneSuite/RuleOutput.cshtml";

    /// <summary>Filter templates are looked up as this prefix plus the filter type's class name, under the normal view locations.</summary>
    private const string FilterTemplatePrefix = "LuceneSuite/Filters/";

    /// <summary>The search core, which runs plugins on search roots.</summary>
    private const string CoreScript = "lucene-suite-search.js";

    // Every widget module, in load order: suggestions, results click tracking, then the search core.
    private static readonly string[] ScriptFiles = ["lucene-suite-suggest.js", "lucene-suite-results.js", CoreScript];

    private static readonly object StylesWritten = new();
    private static readonly object ScriptsWritten = new();
    private static readonly object CoreWritten = new();
    private static readonly object FilterIds = new();

    private readonly HttpContext context;

    /// <summary>The view's HTML helper, which renders the components; null for the layout tag helpers, which only write asset tags.</summary>
    private readonly IHtmlHelper? html;

    /// <summary>Creates the helper for one request, for the asset tags only.</summary>
    /// <param name="context">The current request.</param>
    internal LuceneSuiteHtmlHelper(HttpContext context) => this.context = context;

    /// <summary>Creates the helper for a view.</summary>
    /// <param name="html">The view's HTML helper, already contextualized.</param>
    internal LuceneSuiteHtmlHelper(IHtmlHelper html)
        : this(html.ViewContext.HttpContext) => this.html = html;

    /// <summary>
    /// A GET search form for the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/SearchBox.cshtml</c>: a
    /// labelled input named <c>q</c> holding the request's trimmed query text, disabled in Kentico preview. When the search's index is in
    /// <see cref="SuiteWidgetsOptions.SuggestionIndexes"/> and MapLuceneSuiteSuggestions was called, it carries the suggest data attributes, and the
    /// first such box of the request references the suggest assets unless <see cref="SuiteWidgetsOptions.AssetsInLayout"/> is on. It runs no search.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <param name="action">Where the form submits; null submits to the current page.</param>
    /// <param name="label">The input's visible label and the button text; null or blank uses the visitor string <see cref="LuceneSuiteStringKeys.SearchBoxLabel"/> ("Search") in the page's language.</param>
    /// <param name="placeholder">The input's placeholder, if any.</param>
    /// <returns>The form.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> SearchBoxAsync(string search, string? action = null, string? label = null, string? placeholder = null)
    {
        var view = View();
        var declared = context.RequestServices.GetRequiredService<SuiteSearchRegistry>().Get(context, search);
        // A blank label would leave the input unnamed, so it takes the visitor string as a missing one does.
        if (string.IsNullOrWhiteSpace(label))
        {
            label = context.RequestServices.GetRequiredService<LuceneSuiteText>().Plain(LuceneSuiteStringKeys.SearchBoxLabel);
        }

        var model = LuceneSuiteSearchBoxModel.Build(context, action, label, placeholder, declared.IndexName);
        return view.PartialAsync(SearchBoxView, model);
    }

    /// <summary>
    /// The hits of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/Hits.cshtml</c>. Each hit renders
    /// through the view <c>LuceneSuite/Hits/{type name of its projected data}</c> when the site has one under its view locations, else through the
    /// shipped <c>LuceneSuite/Hits/Default</c>, with the <see cref="SuiteSearchPageHit"/> as the model. A tracked list carries the click-tracking
    /// attributes. Without hits it shows the status: nothing to search, invalid, unavailable, no results, or no results on a page past the
    /// last one with a link to page 1.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The hits.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public async Task<IHtmlContent> HitsAsync(string search)
    {
        var view = View();
        var services = context.RequestServices;
        var page = await PageAsync(search);
        var templates = HitTemplates(view.ViewContext, page.Hits);
        string? eventsUrl = page.SearchId is null ? null : services.GetRequiredService<SuiteSearchPages>().EventsUrl(context);
        var model = new LuceneSuiteHitsModel(templates)
        {
            Search = page,
            Query = SuiteSearchUrl.TypedQuery(context.Request.Query),
            IsEditMode = IsEditMode(),
            EventsUrl = eventsUrl,
            // With AssetsInLayout the layout's scripts helper loads the module instead.
            IncludeScript = eventsUrl is not null && page.Hits.Any(hit => hit.Tracked)
                && !services.GetRequiredService<IOptions<SuiteWidgetsOptions>>().Value.AssetsInLayout,
        };
        return await view.PartialAsync(HitsView, model);
    }

    /// <summary>
    /// The filters of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/Filters.cshtml</c> inside one
    /// <c>&lt;nav aria-label="Filters"&gt;</c> with a "Clear all filters" link when any filter is applied. Each active, visible filter renders
    /// through the view <c>LuceneSuite/Filters/{filter type class name}</c> when one exists under the view locations (the site's wins over the
    /// shipped <c>FacetFilter</c>, <c>BooleanFilter</c>, <c>RangeFilter</c> and <c>SortFilter</c>); a filter without one renders nothing. In Page
    /// Builder edit mode it shows a placeholder and no links.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The filters.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> FiltersAsync(string search) => FiltersAsync(search, null);

    /// <summary>
    /// One filter of the declared search <paramref name="search"/> through its template, as <see cref="FiltersAsync(string)"/> renders it, but
    /// without the nav and without "Clear all filters"; rendered by <c>~/Views/Shared/LuceneSuite/Filter.cshtml</c>.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <param name="name">The filter's name, matched ignoring case.</param>
    /// <returns>The filter, or nothing when it is inactive, hidden, has no template or its template renders nothing.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="ArgumentNullException">When <paramref name="name"/> is null.</exception>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>, or it declares no filter <paramref name="name"/>.</exception>
    public Task<IHtmlContent> FilterAsync(string search, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return FiltersAsync(search, name);
    }

    /// <summary>
    /// The result count of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/Stats.cshtml</c> with the
    /// <see cref="SuiteSearchPage"/> as the model: <c>&lt;p class="lucene-suite-results__status"&gt;</c> with the visitor string
    /// <see cref="LuceneSuiteStringKeys.ResultsCount"/> ("{N} results"), or <see cref="LuceneSuiteStringKeys.ResultsCountFor"/> ("{N} results for
    /// “{query as typed}”") when there is query text, in the plural form and number format of the page's language. Renders nothing unless the search ran and found something, and nothing in Page Builder
    /// edit mode; the hits show the other states.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The count line, or empty content.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> StatsAsync(string search) =>
        PartAsync(search, StatsView, page => page.Status == SuiteSearchPageStatus.Ok && page.TotalHits > 0 ? page : null);

    /// <summary>
    /// The suggested correction of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/DidYouMean.cshtml</c>
    /// with the <see cref="SuiteSearchPage"/> as the model: "Did you mean {suggestion}?" linking to <see cref="SuiteSearchPage.DidYouMeanLink"/>.
    /// Renders nothing without a suggestion, and nothing in Page Builder edit mode.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The suggestion line, or empty content.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> DidYouMeanAsync(string search) => PartAsync(search, DidYouMeanView, page => page.DidYouMean is null ? null : page);

    /// <summary>
    /// The natural-language notice of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/Interpretation.cshtml</c>
    /// with the <see cref="SuiteSearchPage"/> as the model: "Showing {filters} for “{text}”" with a link to <see cref="SuiteSearchPage.SearchWordsLink"/>.
    /// Renders nothing when the search ran as typed, and nothing in Page Builder edit mode.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The notice, or empty content.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> InterpretationAsync(string search) => PartAsync(search, InterpretationView, page => page.Interpretation is null ? null : page);

    /// <summary>
    /// The pagination of the declared search <paramref name="search"/>, rendered by <c>~/Views/Shared/LuceneSuite/Pagination.cshtml</c> with a
    /// <see cref="LuceneSuitePaginationModel"/>: Previous, the pages from two before to two after the current one, and Next. Renders nothing
    /// unless the search ran and has more than one page, nothing on a page past the last one, and nothing in Page Builder edit mode.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The pagination, or empty content.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> PaginationAsync(string search) => PartAsync(search, PaginationView, LuceneSuitePaginationModel.For);

    /// <summary>
    /// What synonyms, stopwords and rules did to the declared search <paramref name="search"/>, rendered by
    /// <c>~/Views/Shared/LuceneSuite/RuleOutput.cshtml</c> with the <see cref="SuiteSearchPage"/> as the model. The shipped view writes
    /// <c>&lt;p class="lucene-suite-rule-output__note"&gt;</c> lines "Also searched: …" (<see cref="SuiteSearchPage.Synonyms"/>) and "Ignored: …"
    /// (<see cref="SuiteSearchPage.Stopwords"/>), each only when it has words, and nothing for <see cref="SuiteSearchPage.RuleData"/>, which a site's
    /// view at the same path can render. Renders nothing unless the search ran and one of the three has values, and nothing in Page Builder edit mode.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The rule output, or empty content.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/>, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public Task<IHtmlContent> RuleOutputAsync(string search) =>
        // All three are empty unless the search ran, so this also covers every status but Ok.
        PartAsync(search, RuleOutputView, page => page.Synonyms.Count > 0 || page.Stopwords.Count > 0 || page.RuleData.Count > 0 ? page : null);

    /// <summary>
    /// Opens the search root of the declared search <paramref name="search"/>, like <c>Html.BeginForm</c>: writes
    /// <c>&lt;div class="lucene-suite-search" data-lucene-suite-page="{search}"&gt;</c> now, and on dispose the page's data block
    /// (<c>&lt;script type="application/json" data-lucene-suite-page-data&gt;</c> holding the search endpoint's JSON body for this request, or
    /// <c>{"status":"invalid"}</c>) and <c>&lt;/div&gt;</c>. When <c>MapLuceneSuiteEvents</c> was called, the opening tag also has the events
    /// endpoint's URL in <c>data-lucene-suite-events</c>. Plugins inside the root read that data instead of searching again. In Page Builder edit
    /// mode the data says notSearched. Unless <see cref="SuiteWidgetsOptions.AssetsInLayout"/> is on, the first root of the request also writes the
    /// search core's module tag. The markup is the same as <c>&lt;lucene-suite-search search="…"&gt;</c>.
    /// </summary>
    /// <param name="search">The declared search's name, matched ignoring case.</param>
    /// <returns>The open root; dispose it (with <c>@using</c>) to close it.</returns>
    /// <remarks>Runs the search through <see cref="SuiteSearchPages.GetAsync"/> before writing, once per request for all components.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    public async Task<IDisposable> BeginSearchAsync(string search)
    {
        var writer = View().ViewContext.Writer;
        var (start, end) = await SearchRootAsync(search);
        start.WriteTo(writer, HtmlEncoder.Default);
        return new SearchRootEnd(writer, end);
    }

    /// <summary>
    /// The <c>&lt;link rel="stylesheet"&gt;</c> of the shipped suggestions stylesheet, with a file-version query string. Place it in
    /// <c>&lt;head&gt;</c>. Writes once per request; a second call, or any call with <see cref="SuiteWidgetsOptions.SuggestionStyles"/> off,
    /// returns empty content.
    /// </summary>
    /// <param name="nonce">Content Security Policy nonce added to the tag, if any.</param>
    /// <returns>The tag, or empty content.</returns>
    public IHtmlContent Styles(string? nonce = null) =>
        context.RequestServices.GetRequiredService<IOptions<SuiteWidgetsOptions>>().Value.SuggestionStyles && context.Items.TryAdd(StylesWritten, true)
            ? new HtmlString($"<link rel=\"stylesheet\" href=\"{Url("lucene-suite-suggest.css")}\"{Nonce(nonce)} />")
            : HtmlString.Empty;

    /// <summary>
    /// The <c>&lt;script type="module"&gt;</c> tags of the suggestions module, the results click-tracking module and the search core, each with a file-version
    /// query string. All three are always written, like Kentico's <c>page-builder-scripts</c>, so widgets swapped in after the page loaded still work;
    /// each module binds only to widget markup. Place it before <c>&lt;/body&gt;</c>. Writes once per request; a second call returns empty content.
    /// </summary>
    /// <param name="nonce">Content Security Policy nonce added to each tag, if any.</param>
    /// <returns>The tags, or empty content.</returns>
    public IHtmlContent Scripts(string? nonce = null) =>
        context.Items.TryAdd(ScriptsWritten, true)
            ? new HtmlString(string.Join('\n', ScriptFiles.Select(file => $"<script type=\"module\" src=\"{Url(file)}\"{Nonce(nonce)}></script>")))
            : HtmlString.Empty;

    /// <summary>The opening and closing markup of a search root, as <see cref="BeginSearchAsync"/> describes it.</summary>
    /// <param name="search">The declared search's name.</param>
    /// <returns>The opening tag, and the data block, the core's module tag when due, and the closing tag.</returns>
    /// <exception cref="InvalidOperationException">When the search is not declared.</exception>
    internal async Task<(IHtmlContent Start, IHtmlContent End)> SearchRootAsync(string search)
    {
        var page = await PageAsync(search);
        bool core = !context.RequestServices.GetRequiredService<IOptions<SuiteWidgetsOptions>>().Value.AssetsInLayout && context.Items.TryAdd(CoreWritten, true);
        string events = context.RequestServices.GetRequiredService<SuiteSearchPages>().EventsUrl(context) is { } url
            ? $" data-lucene-suite-events=\"{HtmlEncoder.Default.Encode(url)}\""
            : string.Empty;
        // The data is JSON with <, > and & escaped, so it is written raw; a JSON script is never executed.
        return (new HtmlString($"<div class=\"lucene-suite-search\" data-lucene-suite-page=\"{HtmlEncoder.Default.Encode(search)}\"{events}>"),
            new HtmlString($"<script type=\"application/json\" data-lucene-suite-page-data>{page.PageData(IsEditMode())}</script>"
                + (core ? $"<script type=\"module\" src=\"{Url(CoreScript)}\"></script>" : string.Empty) + "</div>"));
    }

    /// <summary>Renders the filters of a declared search, or only filter <paramref name="only"/>.</summary>
    /// <param name="search">The declared search's name.</param>
    /// <param name="only">One filter's name; null for every filter.</param>
    /// <returns>The filters view, or the single filter view when <paramref name="only"/> is set.</returns>
    /// <exception cref="InvalidOperationException">When the search or the filter is not declared.</exception>
    private async Task<IHtmlContent> FiltersAsync(string search, string? only)
    {
        var view = View();
        var services = context.RequestServices;
        var page = await PageAsync(search);
        var declarations = page.Bound.Definition!.Filters;
        if (only is not null && !declarations.Any(declaration => string.Equals(declaration.Name, only, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"The Lucene Suite search '{search}' declares no filter named '{only}'.");
        }

        bool editMode = IsEditMode();
        var rendered = new List<IHtmlContent>();
        var engine = services.GetRequiredService<ICompositeViewEngine>();
        // Edit mode shows a placeholder: its links would navigate the Page Builder.
        foreach (var filter in editMode ? Array.Empty<SuiteFilterManifestEntry>() : page.Filters)
        {
            var declaration = declarations.First(candidate => candidate.Name == filter.Name);
            string template = FilterTemplatePrefix + declaration.FilterType.Name;
            if ((only is not null && !string.Equals(filter.Name, only, StringComparison.OrdinalIgnoreCase)) || !filter.Visible
                || !engine.FindView(view.ViewContext, template, isMainPage: false).Success)
            {
                continue;
            }

            // A per-request counter keeps ids unique when several components render the same filter.
            int number = context.Items[FilterIds] is int last ? last + 1 : 1;
            context.Items[FilterIds] = number;
            var content = await view.PartialAsync(template, new LuceneSuiteFilterModel
            {
                Search = page,
                Filter = filter,
                Id = $"lucene-suite-{filter.Name}-{number}",
                IsDate = declaration.Field?.ValueType == SuiteValueType.DateTime,
            });

            // A template that renders nothing (an option list without options) adds nothing, so the nav never holds an empty entry.
            using var writer = new StringWriter();
            content.WriteTo(writer, HtmlEncoder.Default);
            string html = writer.ToString();
            if (!string.IsNullOrWhiteSpace(html))
            {
                rendered.Add(new HtmlString(html));
            }
        }

        return await view.PartialAsync(only is null ? FiltersView : FilterView, new LuceneSuiteFiltersModel { Search = page, IsEditMode = editMode, Rendered = rendered });
    }

    /// <summary>Renders a part of a declared search whose model comes straight from the search, or nothing.</summary>
    /// <param name="search">The declared search's name.</param>
    /// <param name="view">The part's view path.</param>
    /// <param name="model">The part's model for the search; null renders nothing.</param>
    /// <returns>The view, or empty content in Page Builder edit mode or without a model.</returns>
    /// <exception cref="InvalidOperationException">When the search is not declared.</exception>
    private async Task<IHtmlContent> PartAsync(string search, string view, Func<SuiteSearchPage, object?> model)
    {
        var html = View();
        var page = await PageAsync(search);

        // Edit mode renders nothing: the hits show the placeholder, and links would navigate the Page Builder.
        return !IsEditMode() && model(page) is { } built ? await html.PartialAsync(view, built) : HtmlString.Empty;
    }

    /// <summary>The declared search <paramref name="search"/> as it runs for this request, once for all components.</summary>
    /// <param name="search">The declared search's name.</param>
    /// <returns>The page's search.</returns>
    /// <exception cref="InvalidOperationException">When the search is not declared.</exception>
    private Task<SuiteSearchPage> PageAsync(string search) => context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, search);

    /// <summary>The site's own hit template (<c>LuceneSuite/Hits/{type name}</c>) of each projected data type among <paramref name="hits"/> that has one.</summary>
    /// <param name="view">The view the hits render in, whose view locations are searched.</param>
    /// <param name="hits">The hits.</param>
    /// <returns>The view name by data type name; a type without its own template is missing, so it falls back to the shipped one, never to MVC's display templates.</returns>
    internal static Dictionary<string, string> HitTemplates(ViewContext view, IEnumerable<SuiteSearchPageHit> hits)
    {
        var engine = view.HttpContext.RequestServices.GetRequiredService<ICompositeViewEngine>();
        return hits.Select(hit => hit.Data.GetType().Name).Distinct(StringComparer.Ordinal)
            .Select(name => LuceneSuiteHitsModel.TemplatePrefix + name)
            .Where(name => engine.FindView(view, name, isMainPage: false).Success)
            .ToDictionary(name => name[LuceneSuiteHitsModel.TemplatePrefix.Length..], name => name, StringComparer.Ordinal);
    }

    /// <summary>Whether the request is in Page Builder edit mode.</summary>
    /// <returns>True in edit mode.</returns>
    private bool IsEditMode() => Preview(context).IsEditMode;

    /// <summary>Whether a request is a Kentico preview and in Page Builder edit mode, read once per request; the components and widgets share it.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The preview state; preview without edit mode when it cannot be read.</returns>
    internal static SuitePreview Preview(HttpContext context) => context.RequestServices.GetRequiredService<SuitePreviewReader>().Get(context);

    /// <summary>The view's HTML helper.</summary>
    /// <returns>The helper.</returns>
    /// <exception cref="InvalidOperationException">When this helper was created for asset tags only.</exception>
    private IHtmlHelper View() => html ?? throw new InvalidOperationException("Lucene Suite components render from a view: use Html.LuceneSuite() or the component tag helpers.");

    /// <summary>The HTML-encoded URL of a packaged asset: path base, path and file-version query string, as <c>asp-append-version</c> writes it.</summary>
    /// <param name="file">The file name under the package's static content.</param>
    /// <returns>The encoded URL.</returns>
    private string Url(string file)
    {
        var pathBase = context.Request.PathBase;
        string path = pathBase.Add(AssetsPath + file).Value!;
        return HtmlEncoder.Default.Encode(context.RequestServices.GetRequiredService<IFileVersionProvider>().AddFileVersionToPath(pathBase, path));
    }

    /// <summary>Closes a search root opened by <see cref="BeginSearchAsync"/>.</summary>
    /// <param name="writer">The view's writer.</param>
    /// <param name="end">The root's closing markup.</param>
    private sealed class SearchRootEnd(TextWriter writer, IHtmlContent end) : IDisposable
    {
        private bool disposed;

        /// <summary>Writes the closing markup, once.</summary>
        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                end.WriteTo(writer, HtmlEncoder.Default);
            }
        }
    }

    /// <summary>The <c> nonce="…"</c> attribute, HTML-encoded.</summary>
    /// <param name="nonce">The nonce, or null.</param>
    /// <returns>The attribute with a leading space, or empty when there is no nonce.</returns>
    private static string Nonce(string? nonce) => string.IsNullOrEmpty(nonce) ? string.Empty : $" nonce=\"{HtmlEncoder.Default.Encode(nonce)}\"";
}

/// <summary>Gives Razor views the widgets' layout helpers.</summary>
public static class HtmlHelperExtensions
{
    /// <summary>
    /// The widgets' helpers for the current view: the layout helpers <c>@Html.LuceneSuite().Styles()</c> and <c>@Html.LuceneSuite().Scripts()</c>,
    /// and the components such as <c>@await Html.LuceneSuite().SearchBoxAsync("…")</c> and <c>@await Html.LuceneSuite().HitsAsync("…")</c>.
    /// </summary>
    /// <param name="html">The view's HTML helper.</param>
    /// <returns>The helper.</returns>
    public static LuceneSuiteHtmlHelper LuceneSuite(this IHtmlHelper html)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new LuceneSuiteHtmlHelper(html);
    }
}
