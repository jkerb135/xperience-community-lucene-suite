using System.Reflection;
using System.Text.RegularExpressions;

using Kentico.Content.Web.Mvc;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The related items tag helper and widget, rendered by MVC over a real in-memory index where the oak chisel shares words with four items and the
/// walnut bowl with none.
/// </summary>
public sealed partial class SuiteSearchComponentsTests
{
    private const string RelatedPage = "/test/related";

    private static readonly (ProductDocument Document, string ContentType)[] RelatedDocuments =
    [
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Price = 30m, Url = "~/shop/oak-chisel" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak mallet", Price = 10m, Url = "~/shop/oak-mallet" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Chisel guide", Brand = "Notes & tips", Price = 20m, Url = "~/journal/chisel-guide" }, SuiteDocumentWriterTests.ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak plane", Price = 40m, Url = "~/shop/oak-plane" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak saw", Price = 50m, Url = "~/shop/oak-saw" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Walnut bowl", Price = 60m, Url = "~/shop/walnut-bowl" }, SuiteDocumentWriterTests.ProductType),
    ];

    private static readonly Lazy<IndexSearcher> RelatedSearcher = new(() => SuiteSearchEndpointTests.Build(RelatedDocuments));

    private static Guid Chisel => RelatedDocuments[0].Document.ItemGuid;

    private static Guid Bowl => RelatedDocuments[^1].Document.ItemGuid;

    [Theory]
    [InlineData("")]
    [InlineData("&widget=1")]
    public async Task Related_ShowsItemsLikeTheItem_NeverTheItem_AtMostCount_WhateverThePageQueryString(string kind)
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        // The page's own search text and filters would exclude every item, or fail a related search, if they reached it.
        string related = Region(await Get(host, $"?q=walnut&price=..1&item={Chisel}&count=3{kind}", path: RelatedPage), "related");

        Assert.Equal(3, Regex.Count(related, "<li class=\"lucene-suite-related__item\">"));
        Assert.DoesNotContain("Oak chisel", related);
        Assert.DoesNotContain("Walnut bowl", related);
    }

    [Fact]
    public async Task Related_WithoutItem_UsesTheCurrentPage_AndOutsideAPageRendersNothing()
    {
        await using var host = await Start(searcher: RelatedSearcher.Value, services: collection => collection.AddSingleton<IWebPageDataContextRetriever>(new PageFromQuery()));

        string onPage = Region(await Get(host, $"?page={Chisel}", path: RelatedPage), "related");
        string outside = Region(await Get(host, string.Empty, path: RelatedPage), "related");

        Assert.Equal(4, Regex.Count(onPage, "<li class=\"lucene-suite-related__item\">"));
        Assert.DoesNotContain("Oak chisel", onPage);
        Assert.Equal(string.Empty, outside);
    }

    /// <summary>
    /// The page data context Kentico's router sets: the page whose web page item GUID is in <c>?page</c>, none without it. Kentico creates the
    /// context internally, so the double does too.
    /// </summary>
    private sealed class PageFromQuery : IWebPageDataContextRetriever
    {
        private static readonly IHttpContextAccessor Accessor = new HttpContextAccessor();

        public WebPageDataContext Retrieve() => TryRetrieve(out var context) ? context : throw new InvalidOperationException("Not a page.");

        public bool TryRetrieve(out WebPageDataContext pageDataContext)
        {
            pageDataContext = null!;
            if (!Guid.TryParse(Accessor.HttpContext?.Request.Query["page"], out var page))
            {
                return false;
            }

            pageDataContext = (WebPageDataContext)Activator.CreateInstance(typeof(WebPageDataContext), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                [new RoutedWebPage { WebPageItemGUID = page, LanguageName = "en" }], null)!;
            return true;
        }
    }

    [Theory]
    [InlineData("", false, "")]
    [InlineData("&widget=1", false, "")]
    [InlineData("&widget=1", true, "<p class=\"lucene-suite-related__placeholder\">Related items appear here when the search finds items like this page. Visitors see nothing until it does.</p>")]
    public async Task Related_WithoutRelatedItems_RendersNothing_ButTheWidgetShowsEditorsANotice(string kind, bool edit, string expected)
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        string related = Region(await Get(host, $"?item={Bowl}{kind}", edit: edit, path: RelatedPage), "related");

        Assert.Equal(expected, related);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1000, 4)]
    public async Task Related_CountOutsideTheRange_IsClampedToIt(int count, int expected)
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        string related = Region(await Get(host, $"?item={Chisel}&count={count}", path: RelatedPage), "related");

        Assert.Equal(expected, Regex.Count(related, "<li class=\"lucene-suite-related__item\">"));
    }

    [Fact]
    public async Task RelatedWidget_WithRelatedTo_ShowsThatPagesRelatedItems_NotItsOwn()
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        // On the bowl's page, which has no related items, but set to the chisel.
        string related = Region(await Get(host, $"?item={Bowl}&relatedto={Chisel}&widget=1", path: RelatedPage), "related");

        Assert.Equal(4, Regex.Count(related, "<li class=\"lucene-suite-related__item\">"));
        Assert.DoesNotContain("Oak chisel", related);
    }

    [Fact]
    public async Task RelatedWidget_HeadingIsEncodedText()
    {
        await using var host = await Start(searcher: RelatedSearcher.Value);

        string related = Region(await Get(host, $"?item={Chisel}&widget=1&heading={Uri.EscapeDataString("Tools <b>")}", path: RelatedPage), "related");

        Assert.StartsWith("<section class=\"lucene-suite-related\">\n    <h2 class=\"lucene-suite-related__heading\">Tools &lt;b&gt;</h2>", related.ReplaceLineEndings("\n"));
    }
}

/// <summary>Renders the related items page for <see cref="SuiteSearchComponentsTests"/>.</summary>
public sealed class RelatedItemsTestController : Controller
{
    [HttpGet("/test/related")]
    public IActionResult Related() => View("~/Views/RelatedItems.cshtml");
}
