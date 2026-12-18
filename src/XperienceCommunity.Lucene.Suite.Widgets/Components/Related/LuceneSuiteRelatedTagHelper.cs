using Kentico.Content.Web.Mvc;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Widgets.Assets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components.Related;

/// <summary>
/// <c>&lt;lucene-suite-related search="…"&gt;&lt;h2&gt;…&lt;/h2&gt;&lt;/lucene-suite-related&gt;</c>: replaced by the items related to one
/// item, found by a declared search and rendered by <c>~/Views/Shared/LuceneSuite/Related.cshtml</c> through the hit templates, with the element's
/// content as the heading. Renders nothing when there is no item or no related item, or the search is unavailable.
/// </summary>
/// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
[HtmlTargetElement("lucene-suite-related")]
public sealed class LuceneSuiteRelatedTagHelper(IHtmlHelper html) : TagHelper
{
    /// <summary>The most related items a list shows.</summary>
    public const int MaxCount = 20;

    /// <summary>The related items view; a site overrides it by placing a view at the same path.</summary>
    private const string RelatedView = "~/Views/Shared/LuceneSuite/Related.cshtml";

    /// <summary>The declared search's name; its show-only restriction, language and preview rules apply to the related items.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The ItemGuid of the item whose related items are shown; null uses the current page's web page item GUID.</summary>
    public Guid? Item { get; set; }

    /// <summary>How many related items to show at most, from 1 to <see cref="MaxCount"/>; values outside are moved to the nearest end.</summary>
    public int Count { get; set; } = 4;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the related items, or with nothing.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the items are rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        var heading = await output.GetChildContentAsync();
        output.TagName = null;
        output.Content.SetHtmlContent(await RenderAsync(html, Search, Item, Count, heading.IsEmptyOrWhiteSpace ? null : heading) ?? HtmlString.Empty);
    }

    /// <summary>The items related to <paramref name="item"/>, rendered by the related items view; the tag helper and the widget share it.</summary>
    /// <param name="html">The view's HTML helper, already contextualized.</param>
    /// <param name="search">The declared search's name.</param>
    /// <param name="item">The item's ItemGuid; null or empty uses the current page's.</param>
    /// <param name="count">How many items to show at most; clamped to 1 to <see cref="MaxCount"/>.</param>
    /// <param name="heading">The list's heading markup, or null.</param>
    /// <returns>The list; null when there is no item, the search found nothing or did not run.</returns>
    /// <remarks>Searches untracked, taking a permit of the per-IP search limit outside edit mode, and marks the response no-store.</remarks>
    /// <exception cref="InvalidOperationException">When no search is declared as <paramref name="search"/>.</exception>
    internal static async Task<IHtmlContent?> RenderAsync(IHtmlHelper html, string search, Guid? item, int count, IHtmlContent? heading)
    {
        var context = html.ViewContext.HttpContext;
        if (item is null || item == Guid.Empty)
        {
            // Kentico Lucene indexes a page under its web page item GUID, which the page data context holds; outside a page there is none.
            item = context.RequestServices.GetService<IWebPageDataContextRetriever>() is { } pages && pages.TryRetrieve(out var page) ? page.WebPage.WebPageItemGUID : null;
        }

        if (item is not { } source || source == Guid.Empty)
        {
            return null;
        }

        var related = await context.RequestServices.GetRequiredService<SuiteSearchPages>().RelatedAsync(context, search, source, Math.Clamp(count, 1, MaxCount));
        if (related.Hits.Count == 0)
        {
            return null;
        }

        var model = new LuceneSuiteRelatedModel(LuceneSuiteHtmlHelper.HitTemplates(html.ViewContext, related.Hits)) { Heading = heading, Hits = related.Hits };
        return await html.PartialAsync(RelatedView, model);
    }
}
