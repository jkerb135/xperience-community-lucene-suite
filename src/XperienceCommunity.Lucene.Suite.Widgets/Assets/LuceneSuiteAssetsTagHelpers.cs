using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace XperienceCommunity.Lucene.Suite.Widgets.Assets;

/// <summary>
/// <c>&lt;lucene-suite-styles nonce="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.Styles"/>. Place it in the layout's
/// <c>&lt;head&gt;</c>, and turn on <see cref="SuiteWidgetsOptions.AssetsInLayout"/> so the search boxes stop printing the stylesheet themselves.
/// </summary>
[HtmlTargetElement("lucene-suite-styles")]
public sealed class LuceneSuiteStylesTagHelper : TagHelper
{
    /// <summary>Content Security Policy nonce added to the tag, if any.</summary>
    public string? Nonce { get; set; }

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the stylesheet tag, or with nothing.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;
        output.Content.SetHtmlContent(new LuceneSuiteHtmlHelper(ViewContext.HttpContext).Styles(Nonce));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-scripts nonce="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.Scripts"/>. Place it before the layout's
/// <c>&lt;/body&gt;</c>, and turn on <see cref="SuiteWidgetsOptions.AssetsInLayout"/> so the components and widgets stop printing their script tags themselves.
/// </summary>
[HtmlTargetElement("lucene-suite-scripts")]
public sealed class LuceneSuiteScriptsTagHelper : TagHelper
{
    /// <summary>Content Security Policy nonce added to each tag, if any.</summary>
    public string? Nonce { get; set; }

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the script tags, or with nothing.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;
        output.Content.SetHtmlContent(new LuceneSuiteHtmlHelper(ViewContext.HttpContext).Scripts(Nonce));
    }
}
