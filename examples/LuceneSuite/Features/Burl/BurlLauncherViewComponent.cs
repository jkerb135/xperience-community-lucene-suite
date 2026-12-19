using CMS.Websites.Routing;

using Heartwood.Features.Pages;
using Heartwood.Indexing;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace Heartwood.Features.Burl;

/// <summary>
/// Renders Burl's mount point for the client script: an empty <c>div</c> with <c>data-burl</c> holding the endpoint URL, <c>data-provider</c>
/// (<c>anthropic</c> or <c>local</c>, the model provider the panel names), <c>data-language</c> (the page's language, which the script sends) and
/// <c>data-events</c> (where the panel sends the click beacons of result rows; absent when the Suite's events endpoint is not mapped).
/// Renders nothing when Burl is off or no chat client is registered, in Page Builder edit mode or preview, and on British English pages, whose
/// store search runs over another index.
/// </summary>
/// <param name="channel">Tells whether the request is a preview.</param>
/// <param name="language">The page's language.</param>
/// <param name="pages">Gives the Suite's events URL.</param>
public sealed class BurlLauncherViewComponent(IWebsiteChannelContext channel, PageLanguage language, SuiteSearchPages pages) : ViewComponent
{
    /// <summary>Renders the mount point, or nothing.</summary>
    /// <returns>The mount point's markup, or empty content.</returns>
    public IViewComponentResult Invoke()
    {
        // Edit mode only exists inside preview, so this covers both.
        if (channel.IsPreview || BurlEndpoints.ChatClient(HttpContext.RequestServices) is not { } chat
            || HeartwoodMarket.For(language.Name) != HeartwoodMarket.UnitedStates)
        {
            return Content(string.Empty);
        }

        var mount = new TagBuilder("div");
        mount.Attributes["data-burl"] = Request.PathBase + BurlEndpoints.Path;
        // Claude's client names its provider; the local Ollama client names none.
        mount.Attributes["data-provider"] = chat.GetService<ChatClientMetadata>()?.ProviderName == "anthropic" ? "anthropic" : "local";
        mount.Attributes["data-language"] = language.Name;
        if (pages.EventsUrl(HttpContext) is { } events)
        {
            mount.Attributes["data-events"] = events;
        }

        return new HtmlContentViewComponentResult(mount);
    }
}
