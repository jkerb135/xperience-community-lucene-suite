using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc;

namespace LuceneSuiteExample.Features.Search;

/// <summary>One way of building the search page; every interface reads the same URL, so a search can move between them.</summary>
/// <param name="Name">Label in the switcher.</param>
/// <param name="Path">Page path.</param>
/// <param name="Description">What the interface is built with.</param>
public sealed record SearchInterface(string Name, string Path, string Description)
{
    /// <summary>The interfaces, in switcher order. The first is the Page Builder page that Kentico routes.</summary>
    public static readonly IReadOnlyList<SearchInterface> All =
    [
        new("Widgets", "/search", "Page Builder widgets placed by editors"),
        new("MVC", "/search/mvc", "Controller, view model and Razor partials"),
        new("Tag helpers", "/search/tag-helpers", "The Suite's view components as <vc:> tag helpers"),
        new("htmx", "/search/htmx", "Server-rendered partials swapped in place by htmx"),
        new("JavaScript", "/search/js", "A JSON endpoint rendered in the browser")
    ];
}

/// <summary>
/// The search page built four ways besides the Page Builder widgets. All of them run the Suite's URL-driven page search,
/// so filters, paging, Did you mean and click analytics behave the same in each.
/// </summary>
/// <param name="search">Maps the request's search for the views and the JSON endpoint.</param>
[Route("search")]
public sealed class SearchController(StorefrontSearch search) : Controller
{
    /// <summary>Web defaults (camelCase) with enum names, so the script reads "Searched" rather than a number.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>MVC: the controller builds the model and the view renders it with partials.</summary>
    [HttpGet("mvc")]
    public IActionResult Mvc() => View(search.Build(HttpContext, Url));

    /// <summary>Tag helpers: the view places the Suite's view components; the controller passes nothing.</summary>
    [HttpGet("tag-helpers")]
    public IActionResult TagHelpers() => View();

    /// <summary>htmx: the full page, or only the results region when htmx asks for it.</summary>
    [HttpGet("htmx")]
    public IActionResult Htmx()
    {
        var model = search.Build(HttpContext, Url);

        // htmx sends HX-Request on its own requests; Vary keeps caches from serving one answer for the other.
        Response.Headers.Vary = "HX-Request";
        return Request.Headers.ContainsKey("HX-Request") ? PartialView("_Region", model) : View(model);
    }

    /// <summary>JavaScript: an empty shell; the script fetches <see cref="Api"/> and renders in the browser.</summary>
    [HttpGet("js")]
    public IActionResult JavaScript() => View();

    /// <summary>The search as JSON for the JavaScript interface; same query string as the pages.</summary>
    [HttpGet("api")]
    public IActionResult Api() => Json(search.Build(HttpContext, Url), JsonOptions);
}
