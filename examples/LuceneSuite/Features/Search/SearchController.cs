using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace Heartwood.Features.Search;

/// <summary>One way of building the search page; every interface reads the same URL, so a search can move between them.</summary>
/// <param name="Name">Label in the switcher.</param>
/// <param name="Path">Page path.</param>
/// <param name="Description">What the interface is built with, in English: the key of its translation in the store's strings.</param>
/// <param name="SearchesOnServer">Whether the page runs the declared store search while rendering, so the switcher can continue that search.</param>
/// <param name="IsPage">Whether Kentico routes the interface as a page, which has a URL per language; the others are routes with one URL.</param>
public sealed record SearchInterface(string Name, string Path, string Description, bool SearchesOnServer, bool IsPage = false)
{
    /// <summary>The interface's path on a page in another language: a Kentico page's path gets the language prefix, a route's stays as it is.</summary>
    /// <param name="prefix">The page language's path prefix, for example "/de"; empty for the primary language.</param>
    /// <returns>The path.</returns>
    public string PathIn(string prefix) => IsPage ? prefix + Path : Path;

    /// <summary>The interfaces, in switcher order. The first is the Page Builder page that Kentico routes.</summary>
    public static readonly IReadOnlyList<SearchInterface> All =
    [
        new("Widgets", "/search", "Page Builder widgets placed by editors", true, IsPage: true),
        new("MVC", "/search/mvc", "A controller and Heartwood's own views over the declared store search's page model", true),
        new("Tag helpers", "/search/tag-helpers", "The Suite's server components over the declared store search", true),
        new("htmx", "/search/htmx", "The Suite's server components, swapped in place by htmx", true),
        new("JavaScript", "/search/js", "A JSON endpoint rendered in the browser", false),
        new("Sections", "/search/sections", "Products with a journal section that follows the same search", false)
    ];
}

/// <summary>
/// The search page built five ways besides the Page Builder widgets. MVC, tag helpers, htmx and JavaScript run the declared store search, so
/// filters, paging, Did you mean and click analytics behave the same in each and a search moves between them.
/// </summary>
/// <param name="pages">Runs the declared searches for a request.</param>
[Route("search")]
public sealed class SearchController(SuiteSearchPages pages) : Controller
{
    /// <summary>MVC: the controller reads the declared store search's page model, and Heartwood's own views render it without the Suite's components.</summary>
    [HttpGet("mvc")]
    public async Task<IActionResult> Mvc() => View(await pages.GetAsync(HttpContext, HeartwoodSearchRegistration.StoreSearchName));

    /// <summary>
    /// The MVC page in the UK market: the declared store search over the UK index, so prices, price filters and the price sort are in pounds.
    /// A path rather than a query parameter, because the search's own links and forms keep the path but carry only the search's parameters.
    /// </summary>
    [HttpGet("uk")]
    public async Task<IActionResult> Uk()
    {
        ViewData[nameof(HeartwoodMarket)] = HeartwoodMarket.UnitedKingdom;
        return View(nameof(Mvc), await pages.GetAsync(HttpContext, HeartwoodSearchRegistration.StoreUkSearchName));
    }

    /// <summary>Tag helpers: the view places the Suite's search box and hits for the declared store search; the controller passes nothing.</summary>
    [HttpGet("tag-helpers")]
    public IActionResult TagHelpers() => View();

    /// <summary>htmx: the full page, or only the region with the Suite's components when htmx asks for it.</summary>
    [HttpGet("htmx")]
    public IActionResult Htmx()
    {
        // htmx sends HX-Request on its own requests; Vary keeps caches from serving one answer for the other.
        Response.Headers.Vary = "HX-Request";
        return Request.Headers.ContainsKey("HX-Request") ? PartialView("_HtmxRegion") : View();
    }

    /// <summary>
    /// JavaScript: an empty shell; the Suite's search core sends the URL's search to <see cref="HeartwoodSearches.SearchApiPath"/> and
    /// Heartwood's plugins render it in the browser.
    /// </summary>
    [HttpGet("js")]
    public IActionResult JavaScript() => View();

    /// <summary>
    /// Sections: an empty shell with two roots of the Suite's search core, products from <see cref="HeartwoodSearches.ShopApiPath"/> owning the
    /// URL and journal articles from <see cref="HeartwoodSearches.JournalApiPath"/> following their text.
    /// </summary>
    [HttpGet("sections")]
    public IActionResult Sections() => View();

    /// <summary>
    /// Registered filters over the whole store: the section filter for every result, price and brand only while products are in the
    /// results, the year only while journal articles are. Not one of the interfaces above: it shows the filter manifest, not the page search.
    /// </summary>
    /// <param name="filters">Runs the store's registered-filter search.</param>
    /// <param name="q">Query text; blank lists the whole store.</param>
    [HttpGet("filters")]
    public IActionResult Filters([FromServices] FilterSearch filters, [FromQuery] string? q)
    {
        string query = (q ?? string.Empty).Trim();
        if (query.Length > MaxQueryLength)
        {
            query = query[..MaxQueryLength];
        }

        var baseRequest = new SuiteSearchRequest { IndexName = HeartwoodIndexingStrategy.IndexName, Query = query.Length > 0 ? query : null };
        var results = filters.Run(HeartwoodSearches.Store, Request.Query, baseRequest, Url, Request.PathBase + Request.Path);
        return View(new FilterSearchModel(query, results));
    }

    /// <summary>Longest query text the filter search uses, as the search form's limit.</summary>
    private const int MaxQueryLength = 256;
}
