using Microsoft.AspNetCore.Mvc;

namespace Heartwood.Features.Wishlist;

/// <summary>
/// The wishlist page. The saved SKUs live in the visitor's browser storage, so the server renders only the frame; the page's script asks the
/// store search endpoint for the saved products and lists them.
/// </summary>
public sealed class WishlistController : Controller
{
    /// <summary>Shows the wishlist frame, with a note for browsers without JavaScript.</summary>
    /// <returns>The page.</returns>
    [HttpGet("/wishlist")]
    public IActionResult Index() => View();
}
