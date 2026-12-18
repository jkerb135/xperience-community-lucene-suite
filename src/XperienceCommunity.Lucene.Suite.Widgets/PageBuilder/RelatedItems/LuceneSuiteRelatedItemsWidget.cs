using Kentico.PageBuilder.Web.Mvc;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Widgets.Assets;
using XperienceCommunity.Lucene.Suite.Widgets.Components.Related;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder.RelatedItems;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

[assembly: RegisterWidget(LuceneSuiteRelatedItemsWidget.Identifier, typeof(LuceneSuiteRelatedItemsWidget), "{$lucenesuite.widget.related.name$}", typeof(LuceneSuiteRelatedItemsWidgetProperties),
    Description = "{$lucenesuite.widget.related.description$}", IconClass = "icon-chain", AllowCache = false)]

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder.RelatedItems;

/// <summary>
/// Page Builder widget rendering the items related to a chosen page, or to the page it is on, through <see cref="LuceneSuiteRelatedTagHelper"/>'s view.
/// </summary>
/// <param name="pages">The declared searches.</param>
/// <param name="html">An HTML helper, contextualized to the widget's view when it renders.</param>
/// <param name="logger">Logs a search that is not declared, at most once a minute.</param>
public sealed class LuceneSuiteRelatedItemsWidget(SuiteSearchPages pages, IHtmlHelper html, ILogger<LuceneSuiteRelatedItemsWidget> logger) : ViewComponent
{
    /// <summary>Widget identifier.</summary>
    public const string Identifier = "XperienceCommunity.LuceneSuite.RelatedItems";

    /// <summary>The resource key of the notice editors see in place of an empty list in Page Builder edit mode.</summary>
    internal const string PlaceholderKey = "lucenesuite.widget.related.placeholder";

    /// <summary>
    /// Renders the items related to the chosen page or else the widget's page, under the heading when one is set; with none, the editor notice in edit mode and nothing for
    /// visitors; without a declared search, the editor message.
    /// </summary>
    /// <param name="widget">The widget's page and properties.</param>
    /// <returns>The list, the editor notice or message, or nothing.</returns>
    /// <remarks>Searches untracked, taking a permit of the per-IP search limit outside edit mode.</remarks>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<LuceneSuiteRelatedItemsWidgetProperties> widget)
    {
        var p = widget.Properties;
        string search = WidgetSearch.Resolve(HttpContext, p.Search);
        if (!WidgetSearch.IsDeclared(pages, search))
        {
            return WidgetSearch.Unconfigured(this, logger, p.Search, search);
        }

        ((IViewContextAware)html).Contextualize(ViewContext);
        var heading = string.IsNullOrWhiteSpace(p.Heading) ? null : new HtmlContentBuilder().AppendHtml("<h2 class=\"lucene-suite-related__heading\">").Append(p.Heading).AppendHtml("</h2>");
        // A page's web page item GUID is the ItemGuid Kentico Lucene indexes it under.
        var item = p.RelatedTo?.FirstOrDefault()?.WebPageGuid ?? widget.Page.WebPageItemGUID;
        if (await LuceneSuiteRelatedTagHelper.RenderAsync(html, search, item, p.Count, heading) is { } list)
        {
            return new HtmlContentViewComponentResult(list);
        }

        if (!LuceneSuiteHtmlHelper.Preview(HttpContext).IsEditMode)
        {
            return Content(string.Empty);
        }

        string notice = HttpContext.RequestServices.GetRequiredService<ISuiteEditorStrings>().Get(HttpContext, PlaceholderKey);
        return new HtmlContentViewComponentResult(new HtmlContentBuilder().AppendHtml("<p class=\"lucene-suite-related__placeholder\">").Append(notice).AppendHtml("</p>"));
    }
}
