using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components.PageSearch;

/// <summary>
/// <c>&lt;lucene-suite-page-search search="…"&gt;…&lt;/lucene-suite-page-search&gt;</c>: sets the page's search for its content, so the Lucene Suite
/// widgets inside it whose Search property is empty use that search. It writes no markup of its own; an inner one applies inside it, and the outer
/// one applies again after it.
/// </summary>
[HtmlTargetElement("lucene-suite-page-search")]
public sealed class LuceneSuitePageSearchTagHelper : TagHelper
{
    /// <summary>The <see cref="HttpContext.Items"/> key of the page's search; private, so only this tag helper sets it.</summary>
    private static readonly object Key = new();

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Renders the content with <see cref="Search"/> as the request's page search, then restores the outer page search, also when the content throws.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output; replaced by its content.</param>
    /// <returns>A task that completes when the content is rendered.</returns>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var items = ViewContext.HttpContext.Items;
        bool hadOuter = items.TryGetValue(Key, out object? outer);
        items[Key] = Search;
        try
        {
            // The content renders here, widgets included, so they see this search.
            output.Content.SetHtmlContent(await output.GetChildContentAsync());
        }
        finally
        {
            if (hadOuter)
            {
                items[Key] = outer;
            }
            else
            {
                items.Remove(Key);
            }
        }

        output.TagName = null;
    }

    /// <summary>The page search of the innermost scope being rendered.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The search's name, or null outside any scope.</returns>
    internal static string? Current(HttpContext context) => context.Items.TryGetValue(Key, out object? search) ? search as string : null;
}
