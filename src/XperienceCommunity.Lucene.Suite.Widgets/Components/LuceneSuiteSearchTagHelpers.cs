using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Widgets.Assets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components;

/// <summary>
/// <c>&lt;lucene-suite-search search="…"&gt;…&lt;/lucene-suite-search&gt;</c>: the search root of a declared search around its content, the same
/// markup as <see cref="LuceneSuiteHtmlHelper.BeginSearchAsync"/>: a <c>&lt;div data-lucene-suite-page&gt;</c> holding the content and the page's
/// data block, which plugins inside it read instead of searching again.
/// </summary>
[HtmlTargetElement("lucene-suite-search")]
public sealed class LuceneSuiteSearchTagHelper : TagHelper
{
    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the root around its content.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the search has run and the root's markup is set.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (start, end) = await new LuceneSuiteHtmlHelper(ViewContext.HttpContext).SearchRootAsync(Search);
        output.TagName = null;
        output.PreContent.SetHtmlContent(start);
        output.PostContent.SetHtmlContent(end);
    }
}

/// <summary>
/// <c>&lt;lucene-suite-search-box search="…" action="…" label="…" placeholder="…" /&gt;</c>: replaced by
/// <see cref="LuceneSuiteHtmlHelper.SearchBoxAsync"/>, a GET search form for a declared search. It runs no search.
/// </summary>
[HtmlTargetElement("lucene-suite-search-box", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteSearchBoxTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteSearchBoxTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>Where the form submits; null submits to the current page.</summary>
    public string? Action { get; set; }

    /// <summary>The input's visible label and the button text; null or blank uses the visitor string <see cref="Localization.LuceneSuiteStringKeys.SearchBoxLabel"/> ("Search").</summary>
    public string? Label { get; set; }

    /// <summary>The input's placeholder, if any.</summary>
    public string? Placeholder { get; set; }

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the search box.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the box is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).SearchBoxAsync(Search, Action, Label, Placeholder));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-hits search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.HitsAsync"/>, the hits of a declared search, each
/// rendered through its hit template.
/// </summary>
[HtmlTargetElement("lucene-suite-hits", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteHitsTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteHitsTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the hits.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the hits are rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).HitsAsync(Search));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-filters search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.FiltersAsync(string)"/>, the filters of a declared
/// search, each rendered through its filter type's template.
/// </summary>
[HtmlTargetElement("lucene-suite-filters", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteFiltersTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteFiltersTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the filters.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the filters are rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).FiltersAsync(Search));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-filter search="…" name="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.FilterAsync"/>, one filter of a declared
/// search through its filter type's template.
/// </summary>
[HtmlTargetElement("lucene-suite-filter", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteFilterTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteFilterTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The filter's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the filter.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the filter is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>, or it declares no filter <see cref="Name"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).FilterAsync(Search, Name));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-stats search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.StatsAsync"/>, the result count of a declared search.
/// </summary>
[HtmlTargetElement("lucene-suite-stats", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteStatsTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteStatsTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the count.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the count is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).StatsAsync(Search));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-did-you-mean search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.DidYouMeanAsync"/>, the suggested correction of a declared search.
/// </summary>
[HtmlTargetElement("lucene-suite-did-you-mean", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteDidYouMeanTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteDidYouMeanTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the suggestion.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the suggestion is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).DidYouMeanAsync(Search));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-pagination search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.PaginationAsync"/>, the pagination of a declared search.
/// </summary>
[HtmlTargetElement("lucene-suite-pagination", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuitePaginationTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuitePaginationTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the pagination.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the pagination is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).PaginationAsync(Search));
    }
}

/// <summary>
/// <c>&lt;lucene-suite-rule-output search="…" /&gt;</c>: replaced by <see cref="LuceneSuiteHtmlHelper.RuleOutputAsync"/>, what synonyms, stopwords
/// and rules did to a declared search.
/// </summary>
[HtmlTargetElement("lucene-suite-rule-output", TagStructure = TagStructure.WithoutEndTag)]
public sealed class LuceneSuiteRuleOutputTagHelper : TagHelper
{
    private readonly IHtmlHelper html;

    /// <summary>Creates the tag helper; Razor supplies the HTML helper.</summary>
    /// <param name="html">An HTML helper, contextualized to the view when the tag renders.</param>
    public LuceneSuiteRuleOutputTagHelper(IHtmlHelper html) => this.html = html;

    /// <summary>The declared search's name.</summary>
    public string Search { get; set; } = string.Empty;

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Replaces the element with the rule output.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    /// <returns>A task that completes when the rule output is rendered.</returns>
    /// <exception cref="InvalidOperationException">When no search is declared as <see cref="Search"/>.</exception>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await new LuceneSuiteHtmlHelper(html).RuleOutputAsync(Search));
    }
}

/// <summary>
/// <c>&lt;a lucene-suite-hit="@Model"&gt;…&lt;/a&gt;</c> in a hit template: writes the hit's safe <c>href</c> (with its result reference when
/// tracked) and, for a tracked hit, the click-tracking attributes <c>data-lucene-suite-item</c>, <c>-position</c> and <c>-title</c>. A hit whose
/// URL is missing or unsafe gets no <c>href</c> and no tracking attributes.
/// </summary>
[HtmlTargetElement("a", Attributes = AttributeName)]
public sealed class LuceneSuiteHitTagHelper : TagHelper
{
    /// <summary>The attribute that carries the hit.</summary>
    private const string AttributeName = "lucene-suite-hit";

    /// <summary>The hit the link opens.</summary>
    [HtmlAttributeName(AttributeName)]
    public SuiteSearchPageHit? Hit { get; set; }

    /// <summary>Writes the link and tracking attributes from <see cref="Hit"/>.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        // The library's link replaces any href the template wrote, so a template cannot bypass the safe-link rule by accident.
        output.Attributes.RemoveAll("href");
        if (Hit?.Href is not { } href)
        {
            return;
        }

        output.Attributes.SetAttribute("href", href);
        if (Hit.Tracked)
        {
            output.Attributes.SetAttribute("data-lucene-suite-item", Hit.ItemGuid);
            output.Attributes.SetAttribute("data-lucene-suite-position", Hit.Position);
            if (Hit.Title is { } title)
            {
                output.Attributes.SetAttribute("data-lucene-suite-title", title);
            }
        }
    }
}

/// <summary>
/// <c>&lt;ol lucene-suite-results="@page"&gt;</c> on a custom result list: writes the click-tracking contract of the shipped hits list for a
/// tracked search (<c>data-lucene-suite-results</c>, <c>-events</c>, <c>-search</c>, <c>-sequence</c> and <c>-query</c> with the scrubbed query
/// text), so clicks on the list's <c>lucene-suite-hit</c> links are recorded. An untracked search (preview, tracking off, not run) gets none.
/// </summary>
[HtmlTargetElement(Attributes = AttributeName)]
public sealed class LuceneSuiteResultsTagHelper : TagHelper
{
    /// <summary>The attribute that carries the search.</summary>
    private const string AttributeName = "lucene-suite-results";

    /// <summary>The declared search as it ran for this request.</summary>
    [HtmlAttributeName(AttributeName)]
    public SuiteSearchPage? Search { get; set; }

    /// <summary>The view being rendered; set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Writes the tracking attributes from <see cref="Search"/> when it is tracked.</summary>
    /// <param name="context">The tag helper context.</param>
    /// <param name="output">The element's output.</param>
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (Search is not { SearchId: { } searchId, Sequence: { } sequence })
        {
            return;
        }

        var http = ViewContext.HttpContext;
        output.Attributes.Add(new TagHelperAttribute("data-lucene-suite-results"));
        // The same values, in the same order, as the shipped hits view writes.
        if (http.RequestServices.GetRequiredService<SuiteSearchPages>().EventsUrl(http) is { } events)
        {
            output.Attributes.SetAttribute("data-lucene-suite-events", events);
        }

        output.Attributes.SetAttribute("data-lucene-suite-search", searchId);
        output.Attributes.SetAttribute("data-lucene-suite-sequence", sequence);
        if (Search.Query.Length > 0)
        {
            output.Attributes.SetAttribute("data-lucene-suite-query", Search.Query);
        }
    }
}
