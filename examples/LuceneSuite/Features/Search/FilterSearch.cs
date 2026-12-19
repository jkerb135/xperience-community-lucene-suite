using System.Globalization;

using Kentico.Content.Web.Mvc.Routing;

using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;
using Heartwood.Resources;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace Heartwood.Features.Search;

/// <summary>One hit of a registered-filter search as the storefront shows it, read from the hit bound to <see cref="HeartwoodDocument"/>.</summary>
/// <param name="Title">Product name or article title.</param>
/// <param name="Url">Link to the page.</param>
/// <param name="Type">"Product" or "Journal": chooses the view.</param>
/// <param name="Summary">Short summary.</param>
/// <param name="Image">Image URL; null when the item has none.</param>
/// <param name="Price">Formatted price in the currency its index stores; null for articles.</param>
/// <param name="Category">Product category; null for articles.</param>
/// <param name="Published">Publication date of an article; null for products.</param>
/// <param name="ItemGuid">The item's GUID, which a click beacon names; null when the hit has none.</param>
public sealed record HitView(string Title, string Url, string Type, string Summary, string? Image, string? Price, string? Category, DateTime? Published = null, Guid? ItemGuid = null)
{
    /// <summary>Whether this hit is a product (otherwise a journal page).</summary>
    public bool IsProduct => Type == HeartwoodIndexingStrategy.ProductType;

    /// <summary>Maps a bound hit; null when it has no title or no URL a browser may safely follow.</summary>
    /// <param name="hit">The search hit, bound with <c>Hits.Bind&lt;HeartwoodDocument&gt;()</c>.</param>
    /// <param name="request">The request, whose PathBase Kentico's "~/" paths resolve against.</param>
    /// <returns>The view, or null.</returns>
    public static HitView? From(SuiteSearchHit<HeartwoodDocument> hit, HttpRequest request)
    {
        var document = hit.Document;
        // Stored URLs go through the Suite's safe-link rule, so a javascript: or off-site "//host" value never becomes an href or src.
        return SuiteSearchUrl.SafeLink(document.Url, request) is not { } link || string.IsNullOrEmpty(document.Title) ? null : new HitView(document.Title, link,
            document.Type ?? HeartwoodIndexingStrategy.ArticleType, document.Summary ?? string.Empty, SuiteSearchUrl.SafeLink(document.Image, request),
            document.Price is { } price ? HeartwoodFormat.FormatPrice(price, CultureInfo.CurrentCulture, document.CurrencySymbol ?? HeartwoodMarket.UnitedStates.Symbol) : null,
            document.Category.FirstOrDefault(), document.Published, hit.Hit.ItemGuid);
    }
}

/// <summary>The results of a registered-filter search, ready for the shared results partial.</summary>
/// <param name="Hits">Result panels, in order.</param>
/// <param name="TotalHits">Matching documents in all pages.</param>
/// <param name="Panel">The filter panel.</param>
public sealed record FilterResultsView(IReadOnlyList<HitView> Hits, int TotalHits, FilterPanelView Panel);

/// <summary>The filter search page.</summary>
/// <param name="Query">Query text as searched; empty for none.</param>
/// <param name="Results">Results and filters.</param>
public sealed record FilterSearchModel(string Query, FilterResultsView Results);

/// <summary>
/// Runs a registered-filter search from request values for the shop category pages, the journal and the filter search, in the page's language.
/// These searches are browsing, not searching: they are never recorded in analytics.
/// </summary>
/// <param name="binder">Binds request values to a search definition.</param>
/// <param name="search">Runs the bound search.</param>
/// <param name="language">The page's language, which the search is limited to.</param>
/// <param name="strings">Translates the filter headings and sort labels into the page's language.</param>
/// <param name="storeStrings">Translates the store's own filter choices into the page's language.</param>
/// <param name="logger">Logs hits whose stored document cannot be read.</param>
public sealed class FilterSearch(ISuiteSearchBinder binder, ISuiteSearchService search, IPreferredLanguageRetriever language, LuceneSuiteText strings,
    IStringLocalizer<HeartwoodSearchStrings> storeStrings, ILogger<FilterSearch> logger)
{
    /// <summary>Most results one page shows; more than any category or the journal holds.</summary>
    public const int PageSize = 48;

    /// <summary>The store index of the page's language: British English pages have their own, priced in pounds.</summary>
    public string StoreIndex => HeartwoodMarket.For(language.Get()).IndexName;

    /// <summary>Binds <paramref name="values"/> to <paramref name="definition"/>, runs the search and builds the results and filter panel.</summary>
    /// <param name="definition">The search definition.</param>
    /// <param name="values">Request values: the query string, plus any value the page supplies itself.</param>
    /// <param name="baseRequest">
    /// Settings the filters add to; <see cref="SuiteSearchRequest.TrackAnalytics"/> is turned off, and a <see cref="SuiteSearchRequest.LanguageName"/>
    /// it does not set becomes the page's language.
    /// </param>
    /// <param name="url">The page's URL helper, whose request resolves stored "~/" URLs.</param>
    /// <param name="path">Path the filter links point to.</param>
    /// <param name="fixedFilter">The filter whose value the page supplies, left out of every link; null for none.</param>
    /// <param name="cancellationToken">Canceled when the page request is aborted.</param>
    /// <returns>The results view. Values that do not bind are ignored, so a bad link still renders the page.</returns>
    public async Task<FilterResultsView> RunAsync(SuiteSearchDefinition definition, IEnumerable<KeyValuePair<string, StringValues>> values, SuiteSearchRequest baseRequest,
        IUrlHelper url, string path, string? fixedFilter = null, CancellationToken cancellationToken = default)
    {
        // Bound searches have no search id or click tracking, so recording them would log searches nobody typed.
        // Code that runs a bound search itself limits it to the page's language; the Suite's own components do that on their own.
        var bound = binder.Bind(definition, values, baseRequest with { TrackAnalytics = false, PageSize = PageSize, LanguageName = baseRequest.LanguageName ?? (language.Get() is { Length: > 0 } name ? name : null) });
        var response = await search.SearchAsync(bound.Request, cancellationToken);
        var hits = response.Hits.Bind<HeartwoodDocument>(logger).Select(hit => HitView.From(hit, url.ActionContext.HttpContext.Request)).OfType<HitView>().ToList();

        // Describe hides filters for content types that are not in the results; the headings and sort labels then follow the page's language.
        var panel = FilterPanelView.Build(bound, strings.Filters(bound, binder.Describe(bound, response)).Where(entry => entry.Visible),
            HeartwoodSearches.Presets(storeStrings, HeartwoodMarket.For(bound.Request.LanguageName)), path, bound.Request.Query, fixedFilter);
        return new FilterResultsView(hits, response.TotalHits, panel);
    }
}
