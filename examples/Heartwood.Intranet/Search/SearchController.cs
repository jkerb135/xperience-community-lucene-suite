using Microsoft.AspNetCore.Mvc;

namespace Heartwood.Intranet.Search;

/// <summary>The intranet's search pages: the federated page across pages and documents, and one paged page per declared search.</summary>
public sealed class SearchController : Controller
{
    /// <summary>Shows the federated search page; its script reads the text from the URL and asks the federated search.</summary>
    [HttpGet("search")]
    public IActionResult Index() => View();

    /// <summary>Shows every page the member may open that matches, with Did you mean and paging.</summary>
    [HttpGet(IntranetSearch.PagesPath)]
    public IActionResult Pages() => View("Single", new SingleSearchPage("Pages", IntranetSearch.SearchName, IntranetSearch.PagesPath));

    /// <summary>Shows every document the member may open that matches, with Did you mean and paging.</summary>
    [HttpGet(IntranetSearch.DocumentsPath)]
    public IActionResult Documents() => View("Single", new SingleSearchPage("Documents", IntranetSearch.DocumentsSearchName, IntranetSearch.DocumentsPath));
}

/// <summary>What the single-search view shows.</summary>
/// <param name="Title">The page's heading, such as "Pages".</param>
/// <param name="Search">The declared search the page runs.</param>
/// <param name="Path">The page's own path, which its search box submits to.</param>
public sealed record SingleSearchPage(string Title, string Search, string Path);
