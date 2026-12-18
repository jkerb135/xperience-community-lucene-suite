using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

using XperienceCommunity.Lucene.Suite.Widgets.Assets;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components.Interpretation;

/// <summary>
/// <c>&lt;lucene-suite-interpretation search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.InterpretationAsync"/>, the notice that a
/// declared search turned the visitor's sentence into filters, with a link that searches the words instead.
/// </summary>
/// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
[HtmlTargetElement("lucene-suite-interpretation", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteInterpretationTagHelper(IHtmlHelper html) : TagHelper
{
    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the notice, or with nothing when the search ran as typed.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the notice is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).InterpretationAsync(Search));
    }
}
