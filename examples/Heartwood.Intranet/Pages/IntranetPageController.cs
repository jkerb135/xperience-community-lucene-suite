using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;

using Heartwood.Intranet;
using Heartwood.Intranet.Pages;

using Microsoft.AspNetCore.Mvc;

[assembly: RegisterWebPageRoute(IntranetPage.CONTENT_TYPE_NAME, typeof(IntranetPageController))]

namespace Heartwood.Intranet.Pages;

/// <summary>Renders an intranet page to the visitors its membership access lets in.</summary>
/// <param name="content">Retrieves the current page.</param>
public sealed class IntranetPageController(IContentRetriever content) : Controller
{
    /// <summary>
    /// Returns the page; 404 when it cannot be retrieved. A secured page the visitor may not see is never rendered: an anonymous visitor is sent
    /// to sign in and a signed-in member gets 403.
    /// </summary>
    /// <param name="cancellationToken">Cancels the retrieval.</param>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        // Secured pages are retrieved so the access check below decides, rather than a missing page answering 404.
        var page = await content.RetrieveCurrentPage<IntranetPage>(new RetrieveCurrentPageParameters { IncludeSecuredItems = true }, cancellationToken);
        if (page is null)
        {
            return NotFound();
        }

        // Kentico's router already answers 401 or 403 for a secured page; this check keeps the page unrendered if that ever changes.
        if (!page.HasAccess(User))
        {
            return User.Identity?.IsAuthenticated == true ? Forbid() : Challenge();
        }

        return View(page);
    }
}
