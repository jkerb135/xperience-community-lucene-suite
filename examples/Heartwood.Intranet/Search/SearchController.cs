using Microsoft.AspNetCore.Mvc;

namespace Heartwood.Intranet.Search;

/// <summary>The intranet's search page.</summary>
public sealed class SearchController : Controller
{
    /// <summary>Name of the declared intranet search, which is also its source in Search reports.</summary>
    public const string SearchName = "Intranet";

    /// <summary>Shows the search page; the Suite's components in the view read the search from the URL and run it.</summary>
    [HttpGet("search")]
    public IActionResult Index() => View();
}
