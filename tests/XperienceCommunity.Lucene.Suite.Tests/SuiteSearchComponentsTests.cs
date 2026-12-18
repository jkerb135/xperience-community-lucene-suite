using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Components;
using XperienceCommunity.Lucene.Suite.Widgets.Components.PageSearch;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using HeaderPreview = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.HeaderPreview;
using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The search box, hits, hit link, result count, Did you mean and pagination of a declared search, rendered by MVC on an in-process host over a
/// real in-memory index of two content types.
/// </summary>
public sealed partial class SuiteSearchComponentsTests
{
    private const string Index = "components-test";
    private const string Store = "Store";
    private const string Page = "/test/components";
    private const string Api = "/api/store";

    // Sorted by price: Mallet (product, javascript: link), Sharpening guide (article, site path), Oak chisel (product, site path),
    // Finishing oils (article, //host link), Gouge (product, another site). Products have the ProductCard projector; articles get the default data.
    private static readonly (ProductDocument Document, string ContentType)[] Documents =
    [
        (new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Price = 10m, Url = "javascript:alert(1)" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Sharpening guide", Brand = "Notes & tips", Price = 20m, Url = "~/journal/sharpening" }, SuiteDocumentWriterTests.ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Price = 30m, Url = "~/shop/oak-chisel" }, SuiteDocumentWriterTests.ProductType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Finishing oils", Price = 40m, Url = "//evil.example/oils" }, SuiteDocumentWriterTests.ArticleType),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Gouge", Price = 50m, Url = "https://external.example/gouge" }, SuiteDocumentWriterTests.ProductType),
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Documents);

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price), label: "Price, low to high")));

    private const string All = "?price=..1000&sort=price";

    // 1,001 products priced 1 to 1,001: one more than the result window holds.
    private static readonly Lazy<IndexSearcher> Bulk = new(() => SuiteSearchEndpointTests.Build(Enumerable.Range(1, 1001).Select(number =>
        (new ProductDocument { ItemGuid = Guid.NewGuid(), Title = $"Tool {number}", Price = number, Url = $"~/shop/tool-{number}" }, SuiteDocumentWriterTests.ProductType))));

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task Hits_RenderEachTypeThroughItsHitTemplate_OthersThroughTheShippedDefault_NeverThroughDisplayOrObjectTemplates(string helper)
    {
        await using var host = await Start();

        string hits = Region(await Get(host, $"{All}&part=hits&helper={helper}"), "hits");

        Assert.Contains("<a class=\"test-card\">Mallet</a>", hits);
        Assert.Contains("<span class=\"lucene-suite-results__title\">Finishing oils</span>", hits);
        Assert.Matches("<a class=\"lucene-suite-results__title\" href=\"/journal/sharpening\\?sr=[0-9a-f]{32}\\.1\\.2\" data-lucene-suite-item=\"[^\"]+\" data-lucene-suite-position=\"2\" data-lucene-suite-title=\"Sharpening guide\">Sharpening guide</a>", hits);
        Assert.Contains("<p class=\"lucene-suite-results__summary\">Notes &amp; tips</p>", hits);
        Assert.Equal(5, Regex.Count(hits, "<li class=\"lucene-suite-results__item\">"));
        Assert.DoesNotContain("display-template", hits);
        Assert.DoesNotContain("display-label", hits);
        Assert.DoesNotContain("site-default", hits);
    }

    [Fact]
    public async Task SiteOverrideOfTheDefaultTemplate_WinsOverTheShippedOne()
    {
        await using var host = await Start(siteFirst: true);

        string hits = Region(await Get(host, $"{All}&part=hits"), "hits");

        Assert.Contains("<p class=\"site-default\">Sharpening guide</p>", hits);
        Assert.Contains("<p class=\"site-default\">Finishing oils</p>", hits);
        Assert.DoesNotContain("lucene-suite-results__title", hits);
    }

    [Fact]
    public async Task TrackedList_CarriesTheResultsContract_AndAPreviewListCarriesNone()
    {
        await using var host = await Start();

        string tracked = Region(await Get(host, "?q=chisel&part=hits"), "hits");
        string preview = await Get(host, "?q=chisel&part=hits", preview: true);

        Guid searchId = Guid.Parse(SearchIdOf().Match(tracked).Groups[1].Value);
        Assert.Contains($"<ol class=\"lucene-suite-results__list\" start=\"1\" data-lucene-suite-results data-lucene-suite-events=\"/lucenesuite/events\" data-lucene-suite-search=\"{searchId}\" data-lucene-suite-sequence=\"1\" data-lucene-suite-query=\"chisel\">", tracked);
        Assert.Contains($"href=\"/shop/oak-chisel?sr={searchId:N}.1.1\"", tracked);
        Assert.Contains("lucene-suite-results.js", tracked);

        Assert.Contains("<ol class=\"lucene-suite-results__list\" start=\"1\">", preview);
        Assert.Contains("<a class=\"test-card\" href=\"/shop/oak-chisel\">Oak chisel</a>", preview);
        Assert.DoesNotContain("data-lucene-suite", preview);
        Assert.DoesNotContain("sr=", preview);
        Assert.DoesNotContain("lucene-suite-results.js", preview);
    }

    [Fact]
    public async Task HitLink_WritesNothingForAnUnsafeUrl_OnlyTheHrefForAnotherSite_AndTheTrackingAttributesForATrackedHit()
    {
        await using var host = await Start();

        string hits = Region(await Get(host, $"{All}&part=hits"), "hits");

        Guid searchId = Guid.Parse(SearchIdOf().Match(hits).Groups[1].Value);
        Assert.Contains("<a class=\"test-card\">Mallet</a>", hits);
        Assert.Contains("<a class=\"test-card\" href=\"https://external.example/gouge\">Gouge</a>", hits);
        Assert.Contains($"<a class=\"test-card\" href=\"/shop/oak-chisel?sr={searchId:N}.1.3\" data-lucene-suite-item=\"{Documents[2].Document.ItemGuid}\" data-lucene-suite-position=\"3\" data-lucene-suite-title=\"Oak chisel\">Oak chisel</a>", hits);
        Assert.DoesNotContain("javascript:", hits);
        Assert.DoesNotContain("evil.example", hits);
    }

    [Theory]
    [InlineData("?q=zqx", "0 results for “zqx”")]
    [InlineData("?q=chisel&page=zqx", "This search could not be run. Try different words or remove some filters.")]
    [InlineData("", null)]
    public async Task HitsWithoutResults_ShowTheStatusLine_AndNoList(string query, string? status)
    {
        await using var host = await Start();

        string hits = Region(await Get(host, query + (query.Length == 0 ? "?" : "&") + "part=hits"), "hits");

        Assert.DoesNotContain("<ol", hits);
        if (status is null)
        {
            Assert.Empty(hits);
        }
        else
        {
            Assert.Contains($"<p class=\"lucene-suite-results__status\">{status}</p>", hits);
        }
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task SearchBox_EchoesTheTrimmedQuery_AndRunsNoSearch(string helper)
    {
        await using var host = await Start();

        string box = Region(await Get(host, "?q=" + Uri.EscapeDataString("  <b>Oak</b> Chisel ") + $"&part=box&helper={helper}"), "box");

        Assert.Contains("<form class=\"lucene-suite-search-box\" role=\"search\" method=\"get\" action=\"/search\" lang=\"en-US\"", box);
        Assert.Contains("name=\"q\" value=\"&lt;b&gt;Oak&lt;/b&gt; Chisel\" placeholder=\"Find tools\"", box);
        Assert.Empty(host.Drain());
    }

    [Theory]
    [InlineData(Index, false, true)]
    [InlineData("other-index", false, false)]
    [InlineData(Index, true, false)]
    public async Task SearchBox_SuggestsOnlyForItsSearchsSuggestionIndex_AndIsDisabledInPreview(string suggestionIndex, bool preview, bool suggests)
    {
        await using var host = await Start(o => o.SuggestionIndexes = [suggestionIndex]);

        string box = Region(await Get(host, "?part=box", preview), "box");

        Assert.Equal(suggests, box.Contains("data-lucene-suite-suggest", StringComparison.Ordinal));
        if (suggests)
        {
            Assert.Contains($"data-lucene-suite-suggest=\"/lucenesuite/suggest\" data-lucene-suite-index=\"{Index}\"", box);
        }

        Assert.Equal(preview, box.Contains("<fieldset class=\"lucene-suite-search-box__fields\" disabled=\"disabled\">", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("?q=Oak", "tag", "1 result for “Oak”")]
    [InlineData("?price=..35", "html", "3 results")]
    [InlineData("?q=zqx", "tag", null)]
    public async Task Stats_ShowTheCountWithTheQueryAsTyped_OnlyWhenTheSearchFoundSomething(string query, string helper, string? line)
    {
        await using var host = await Start();

        string stats = Region(await Get(host, $"{query}&part=stats&helper={helper}"), "stats");

        Assert.Equal(line is null ? "" : $"<p class=\"lucene-suite-results__status\">{line}</p>", stats);
    }

    [Theory]
    [InlineData("?q=chisel&page=zqx", false, false)]
    [InlineData("?q=chisel", true, false)]
    [InlineData("?price=..1000&sort=price", false, true)]
    public async Task StatsDidYouMeanAndPagination_RenderNothing_WhenTheSearchDidNotRun_OrInEditMode(string query, bool failing, bool edit)
    {
        await using var host = await Start(o => o.PageSize = 1,
            search: o => _ = failing ? o.UseSearch<SuiteSearchPageFiltersTests.ThrowingSearch>() : o.UseSearch<HostileSuggestingSearch>());

        string page = await Get(host, $"{query}&part=all", edit: edit);

        Assert.Equal(("", "", ""), (Region(page, "stats"), Region(page, "did-you-mean"), Region(page, "pagination")));
    }

    [Fact]
    public async Task StatsDidYouMeanAndPagination_BeforeAnySearch_RenderNothing()
    {
        await using var host = await Start(search: o => o.UseSearch<HostileSuggestingSearch>());

        string page = await Get(host, "?part=all");

        Assert.Equal(("", "", ""), (Region(page, "stats"), Region(page, "did-you-mean"), Region(page, "pagination")));
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task DidYouMean_RendersTheEncodedSuggestion_LinkingToANewSearchCreditedToThisOne(string helper)
    {
        await using var host = await Start(search: o => o.UseSearch<HostileSuggestingSearch>());

        string page = await Get(host, $"?q=chisel&part=did-you-mean&helper={helper}");

        Guid searchId = Guid.Parse(SearchIdOf().Match(Region(page, "hits")).Groups[1].Value);
        Assert.Equal($"<p class=\"lucene-suite-did-you-mean\">Did you mean <a href=\"?q=%3Cb%3Eoak%3C%2Fb%3E%20chisel&amp;dym={searchId:D}\" rel=\"nofollow\">&lt;b&gt;oak&lt;/b&gt; chisel</a>?</p>",
            Region(page, "did-you-mean"));
    }

    // Bug: the notice shows although the chat client applied nothing, or the results widget leaves a visitor without the notice and its link.
    [Theory]
    [InlineData("""{"filters":{},"text":"mallet"}""", "&part=interpretation", "interpretation", false)]
    [InlineData("""{"filters":{"price":["..25"]},"text":"mallet"}""", "", "results", true)]
    public async Task TheNotice_ShowsOnlyWhenFiltersWereApplied_AlsoInTheResultsWidget(string answer, string part, string region, bool shown)
    {
        await using var host = await StartInterpreting(new FakeChat(_ => answer));

        string page = await Get(host, InterpretedQuery + part, path: region == "results" ? "/test/widget/results/Store/all" : Page);

        Assert.Equal(shown, Region(page, region).Contains("lucene-suite-interpretation", StringComparison.Ordinal));
    }

    // Bug: an open range reads as a raw "..25" or as a negative number, instead of naming the bound that applies.
    [Theory]
    [InlineData("..25", "Showing price: &#x2264; 25 for")]
    [InlineData("10..", "Showing price: &#x2265; 10 for")]
    public async Task TheNotice_NamesAnOpenRangesBound(string range, string expected)
    {
        await using var host = await StartInterpreting(new FakeChat(_ => $$"""{"filters":{"price":["{{range}}"]},"text":"mallet"}"""));

        string page = await Get(host, InterpretedQuery + "&part=interpretation");

        Assert.Contains(expected, Region(page, "interpretation"), StringComparison.Ordinal);
    }

    // Bug: after an interpretation, page 2 or a removed filter runs the visitor's sentence again, so it is not the same search page 1 showed.
    [Fact]
    public async Task AfterAnInterpretation_LinksContinueTheInterpretedSearch()
    {
        var chat = new FakeChat(_ => """{"filters":{"price":["..35"],"sort":["price"]},"text":"chisel mallet"}""");
        await using var host = await StartInterpreting(chat, o => o.PageSize = 1);

        string page = await Get(host, "?q=" + Uri.EscapeDataString("cheap oak chisel or mallet sorted by price") + "&part=interpretation");

        var second = QueryHelpers.ParseQuery(PageLinks(page)[1]);
        Assert.Equal(("chisel mallet", "..35", "price", "off", "2"), (second["q"].ToString(), second["price"].ToString(), second["sort"].ToString(), second["nl"].ToString(), second["page"].ToString()));
        var withoutPrice = QueryHelpers.ParseQuery(Regex.Matches(Region(page, "without"), "href=\"([^\"]+)\"").Select(match => WebUtility.HtmlDecode(match.Groups[1].Value)).First());
        Assert.Equal(("chisel mallet", "price", "off", false), (withoutPrice["q"].ToString(), withoutPrice["sort"].ToString(), withoutPrice["nl"].ToString(), withoutPrice.ContainsKey("price")));
        Assert.Contains(">Mallet<", Region(page, "hits"), StringComparison.Ordinal);
        string next = Region(await Get(host, PageLinks(page)[1] + "&part=hits"), "hits");
        Assert.Contains(">Oak chisel<", next, StringComparison.Ordinal);
        Assert.DoesNotContain(">Mallet<", next, StringComparison.Ordinal);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task DidYouMean_WithoutASuggestion_RendersNothing()
    {
        await using var host = await Start();

        string page = await Get(host, "?q=chisel&part=did-you-mean");

        Assert.Equal("", Region(page, "did-you-mean"));
    }

    [Theory]
    [InlineData(1, "tag", new[] { 1, 2, 3 })]
    [InlineData(3, "html", new[] { 1, 2, 3, 4, 5 })]
    [InlineData(5, "tag", new[] { 3, 4, 5 })]
    public async Task Pagination_LinksTwoPagesEachSide_AndPreviousAndNextOnlyWhereThereIsAPage(int current, string helper, int[] pages)
    {
        await using var host = await Start(o => o.PageSize = 1);

        string page = await Get(host, $"{All}&page={current}&part=pagination&helper={helper}");

        var links = PageLinks(page);
        string Item(string css, int number, string rel, string? currentAttribute = null) =>
            $"<li><a class=\"lucene-suite-pagination__{css}\" href=\"{WebUtility.HtmlEncode(links[number - 1])}\" rel=\"{rel}\"{currentAttribute}>";
        string expected = "<nav class=\"lucene-suite-pagination\" aria-label=\"Search results pages\"><ul class=\"lucene-suite-pagination__list\">"
            + (current > 1 ? Item("previous", current - 1, "prev nofollow") + "Previous</a></li>" : "")
            + string.Concat(pages.Select(number => Item("page", number, "nofollow", number == current ? " aria-current=\"page\"" : null) + number + "</a></li>"))
            + (current < 5 ? Item("next", current + 1, "next nofollow") + "Next</a></li>" : "")
            + "</ul></nav>";
        Assert.Equal(5, links.Count);
        Assert.Equal(expected, Squeeze(Region(page, "pagination")));
    }

    [Theory]
    [InlineData("?q=Oak")]
    [InlineData("?price=..1000&sort=price&page=9")]
    public async Task Pagination_OnASinglePage_OrPastTheLastPage_RendersNothing(string query)
    {
        await using var host = await Start(o => o.PageSize = 1);

        string page = await Get(host, $"{query}&part=pagination");

        Assert.Equal("", Region(page, "pagination"));
    }

    [Fact]
    public async Task Pagination_OnTheLastPageOfTheResultWindow_LinksOnlyPagesThatLoad()
    {
        await using var host = await Start(o => o.PageSize = 100, searcher: Bulk.Value);

        string page = await Get(host, "?price=..100000&sort=price&page=10&part=pagination");

        var hrefs = Regex.Matches(Region(page, "pagination"), "href=\"([^\"]+)\"").Select(match => WebUtility.HtmlDecode(match.Groups[1].Value)).ToList();
        Assert.Equal(10, PageLinks(page).Count);
        Assert.Equal([PageLinks(page)[8], PageLinks(page)[7], PageLinks(page)[8], PageLinks(page)[9]], hrefs);
        foreach (string href in hrefs)
        {
            string followed = Region(await Get(host, href + "&part=hits"), "hits");
            Assert.Contains("<ol class=\"lucene-suite-results__list\"", followed);
        }
    }

    [Fact]
    public async Task HitsOfAPagePastTheLastResult_SayNoResultsOnThisPage_AndLinkToTheFirstPage()
    {
        await using var host = await Start(o => o.PageSize = 1);

        string page = await Get(host, $"{All}&page=9&part=pagination");

        Assert.Equal($"<section class=\"lucene-suite-results\" aria-label=\"Search results\"><p class=\"lucene-suite-results__status\">No results on this page. <a href=\"{WebUtility.HtmlEncode(PageLinks(page)[0])}\" rel=\"nofollow\">Go to the first page</a></p></section>",
            Squeeze(Region(page, "hits")));
    }

    [Fact]
    public async Task HitsOfTheFirstPage_WhenAProjectorLeftEveryHitOut_SayNoResultsOnThisPage_WithoutLinkingToItself()
    {
        await using var host = await Start(o => o.PageSize = 1, log: new SuiteProjectionTests.ProjectorLog { Behavior = SuiteProjectionTests.Behavior.NullForFirst });

        string hits = Region(await Get(host, $"{All}&part=hits"), "hits");

        Assert.Contains("<p class=\"lucene-suite-results__status\">No results on this page.</p>", hits);
    }

    [Fact]
    public async Task SiteOverrideOfPagination_WinsOverTheShippedOne()
    {
        await using var host = await Start(o => o.PageSize = 1, siteFirst: true);

        string pagination = Region(await Get(host, $"{All}&page=2&part=pagination"), "pagination");

        Assert.Equal("<p class=\"site-pagination\">4 pages near 2</p>", pagination);
    }

    [Theory]
    [InlineData("?q=chisel")]
    [InlineData("?q=data")]
    [InlineData("?q=oak")]
    public async Task PageRules_AreTheEndpointsRulesForTheSameRequest_WhenRuleDataIsIncluded(string query)
    {
        await using var host = await Start(search: o =>
        {
            o.UseSearch<RuleOutputSearch>();
            o.IncludeRuleData = true;
        });

        var page = JsonNode.Parse(WebUtility.HtmlDecode(Region(await Get(host, $"{query}&part=rules"), "rules-model")))!;
        var endpoint = JsonNode.Parse(await host.Client.GetStringAsync(Api + query))!["rules"]!;

        Assert.True(JsonNode.DeepEquals(endpoint, page), $"page: {page.ToJsonString()}\nendpoint: {endpoint.ToJsonString()}");
    }

    [Fact]
    public async Task PageRuleData_IsOnThePageModelWithoutIncludeRuleData_WhileThePageDataBlockLeavesItOut()
    {
        await using var host = await Start(search: o => o.UseSearch<RuleOutputSearch>());

        var model = JsonNode.Parse(WebUtility.HtmlDecode(Region(await Get(host, "?q=chisel&part=rules"), "rules-model")))!;
        var data = JsonNode.Parse(PageData(await Get(host, "?q=chisel", path: "/test/root/empty")))!;

        Assert.Equal(7, model["data"]![0]!["ruleId"]!.GetValue<int>());
        Assert.Empty(data["rules"]!["data"]!.AsArray());
        Assert.NotEmpty(data["rules"]!["synonyms"]!.AsArray());
    }

    [Theory]
    [InlineData("?q=chisel", "tag", false, "<p class=\"lucene-suite-rule-output__note\">Also searched: &lt;b&gt;gouge&lt;/b&gt;, carving tool</p><p class=\"lucene-suite-rule-output__note\">Ignored: the</p>")]
    [InlineData("?q=stop", "html", false, "<p class=\"lucene-suite-rule-output__note\">Ignored: the</p>")]
    [InlineData("?q=chisel", "html", true, "")]
    [InlineData("?q=data", "tag", false, "")]
    [InlineData("?q=oak", "html", false, "")]
    [InlineData("?q=chisel&page=zqx", "tag", false, "")]
    public async Task RuleOutput_ShowsTheEncodedLinesThatHaveWords_AndNothingWithoutThem_ForAnInvalidSearch_OrInEditMode(string query, string helper, bool edit, string expected)
    {
        await using var host = await Start(search: o => o.UseSearch<RuleOutputSearch>());

        string rules = Squeeze(Region(await Get(host, $"{query}&part=rules&helper={helper}", edit: edit), "rules"));

        Assert.Equal(expected, rules);
    }

    [Theory]
    [InlineData("?q=data", "<p class=\"site-banner\">7: &lt;i&gt;Sale&lt;/i&gt;</p>")]
    [InlineData("?q=oak", "")]
    public async Task SiteOverrideOfRuleOutput_WinsOverTheShippedOne_AndGetsThePageWhenOnlyRuleDataHasValues(string query, string expected)
    {
        await using var host = await Start(siteFirst: true, search: o => o.UseSearch<RuleOutputSearch>());

        Assert.Equal(expected, Region(await Get(host, $"{query}&part=rules"), "rules"));
    }

    [Theory]
    [InlineData("page", "/search-results")]
    [InlineData("broken", "/test/widget/box/Store/broken")]
    [InlineData("none", "/test/widget/box/Store/none")]
    public async Task SearchBoxWidget_SubmitsToItsResultsPage_OrToTheCurrentPageWhenThereIsNoneOrItCannotBeResolved(string target, string action)
    {
        await using var host = await Start();

        string box = Region(await Get(host, "?q=chisel", path: $"/test/widget/box/Store/{target}"), "box");

        Assert.Contains($"<form class=\"lucene-suite-search-box\" role=\"search\" method=\"get\" action=\"{action}\" lang=\"en-US\"", box);
        Assert.Contains("name=\"q\" value=\"chisel\" placeholder=\"Find tools\"", box);
    }

    [Theory]
    [InlineData(Index, true)]
    [InlineData("other-index", false)]
    public async Task SearchBoxWidget_SuggestsFromItsDeclaredSearchsIndex(string suggestionIndex, bool suggests)
    {
        // Two suggestion indexes, so the box cannot fall back to the only one.
        await using var host = await Start(o => o.SuggestionIndexes = [suggestionIndex, "spare-index"]);

        string box = Region(await Get(host, "", path: "/test/widget/box/Store/none"), "box");

        Assert.Equal(suggests, box.Contains($"data-lucene-suite-suggest=\"/lucenesuite/suggest\" data-lucene-suite-index=\"{Index}\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResultsWidget_RendersTheRootWithEveryPart_AsTheTagHelpersDo_WithTheSitesHitTemplates()
    {
        await using var host = await Start(o => o.PageSize = 1, search: o => o.UseSearch<RuleOutputSearch>());

        string widget = Squeeze(Region(await Get(host, All, path: "/test/widget/results/Store/all"), "results"));
        string tags = Squeeze(Region(await Get(host, All, path: "/test/root/parts"), "root"));

        Assert.All(new[] { "lucene-suite-rule-output__note", "lucene-suite-did-you-mean", "lucene-suite-results__status", "<a class=\"test-card\"", "lucene-suite-pagination" },
            part => Assert.Contains(part, widget));
        // Each request records its own search, so the ids differ.
        Assert.Equal(Ids().Replace(tags, "id"), Ids().Replace(widget, "id"));
    }

    [Theory]
    [InlineData("rule-output", "lucene-suite-rule-output__note")]
    [InlineData("did-you-mean", "lucene-suite-did-you-mean")]
    [InlineData("count", "lucene-suite-results__status")]
    [InlineData("pagination", "lucene-suite-pagination")]
    public async Task ResultsWidget_LeavesOutEachPartWhoseCheckboxIsOff_ButAlwaysRendersTheHits(string hidden, string part)
    {
        await using var host = await Start(o => o.PageSize = 1, search: o => o.UseSearch<RuleOutputSearch>());

        string widget = Region(await Get(host, All, path: $"/test/widget/results/Store/{hidden}"), "results");

        Assert.DoesNotContain(part, widget);
        Assert.Contains("<a class=\"test-card\"", widget);
    }

    [Fact]
    public async Task FiltersWidget_RendersTheDeclaredFilters_AsTheTagHelperDoes()
    {
        await using var host = await Start();

        string widget = Squeeze(Region(await Get(host, All, path: "/test/widget/filters/Store/all"), "filters"));
        string tag = Squeeze(Region(await Get(host, All + "&part=all"), "filters"));

        Assert.Contains("<nav", widget);
        Assert.Equal(Ids().Replace(tag, "id"), Ids().Replace(widget, "id"));
    }

    // Bug: editors get no message, the wrong one for the case (a widget on the page's search told to fix its own Search, or one naming an
    // unknown search told about the page), or visitors see it.
    [Theory]
    [InlineData("box", "-", PageUnconfigured)]
    [InlineData("box", "Stroe", WidgetUnconfigured)]
    [InlineData("results", "-", PageUnconfigured)]
    [InlineData("results", "Stroe", WidgetUnconfigured)]
    [InlineData("filters", "-", PageUnconfigured)]
    [InlineData("filters", "Stroe", WidgetUnconfigured)]
    public async Task Widget_WithoutADeclaredSearch_TellsEditorsInTheirLanguage_AndShowsVisitorsNothing(string kind, string search, string message)
    {
        await using var host = await Start();

        string visitor = Region(await Get(host, "?q=chisel", path: $"/test/widget/{kind}/{search}/all"), kind);
        string editor = Region(await Get(host, "?q=chisel", edit: true, path: $"/test/widget/{kind}/{search}/all"), kind);

        Assert.Equal("", visitor);
        Assert.Equal($"<p class=\"lucene-suite-widget__unconfigured\">{message}</p>", editor);
        Assert.Empty(host.Drain());
    }

    /// <summary>The editor message of a widget whose own Search names no declared search, HTML-encoded.</summary>
    private const string WidgetUnconfigured = "Lucene Suite: choose a search in this widget&#x27;s properties.";

    /// <summary>The editor message of a widget on the page's search when the page sets none or no declared one, HTML-encoded.</summary>
    private const string PageUnconfigured = "Lucene Suite: this widget uses the page&#x27;s search, and the page sets none or one that is not a search. "
        + "Choose a search in this widget&#x27;s properties, or put the page on a page template that sets one.";

    [Fact]
    public async Task BoxFiltersAndResultsWidgets_OnOnePage_RecordOneSearch()
    {
        await using var host = await Start();

        string page = await Get(host, "?q=chisel", path: "/test/widget/all/Store/page");

        Assert.All(new[] { "box", "filters", "results" }, name => Assert.NotEqual("", Region(page, name)));
        Assert.Single(host.Drain());
    }

    // Bug: a widget left on "Use the page's search" ignores the page's search, or renders it differently from a widget naming it.
    [Fact]
    public async Task Widget_OnThePagesSearch_RendersTheScopesSearch_AsAWidgetNamingIt()
    {
        await using var host = await StartWithOther();

        string scoped = Squeeze(Region(await Get(host, "?q=chisel", path: "/test/page-search/scoped"), "a"));
        string named = Squeeze(Region(await Get(host, "?q=chisel", path: "/test/widget/results/Store/all"), "results"));

        Assert.Contains("data-lucene-suite-page=\"Store\"", scoped);
        Assert.Equal(Ids().Replace(named, "id"), Ids().Replace(scoped, "id"));
    }

    // Bug: the page's search overrides a widget that names its own, or a widget naming one changes what its sibling uses.
    [Fact]
    public async Task Widget_NamingASearch_KeepsIt_InsideAPageSearch_AndItsSiblingUsesThePages()
    {
        await using var host = await StartWithOther();

        string page = await Get(host, "?q=chisel", path: "/test/page-search/override");

        Assert.Contains("data-lucene-suite-page=\"Store\"", Region(page, "a"));
        Assert.Contains("data-lucene-suite-page=\"Other\"", Region(page, "b"));
        Assert.Equal(["Other", Store], host.Drain().Select(recorded => recorded.Endpoint).Order(StringComparer.Ordinal));
    }

    // Bug: a page search naming no declared search throws or searches anyway, instead of the page's unconfigured state. (No page search at
    // all is the empty Search case of Widget_WithoutADeclaredSearch_TellsEditorsInTheirLanguage_AndShowsVisitorsNothing.)
    [Fact]
    public async Task Widget_OnAPageSearchThatIsNotDeclared_TellsEditors_AndShowsVisitorsNothing()
    {
        await using var host = await StartWithOther();

        string visitor = Region(await Get(host, "?q=chisel", path: "/test/page-search/unknown"), "a");
        string editor = Region(await Get(host, "?q=chisel", edit: true, path: "/test/page-search/unknown"), "a");

        Assert.Equal("", visitor);
        Assert.Equal($"<p class=\"lucene-suite-widget__unconfigured\">{PageUnconfigured}</p>", editor);
        Assert.Empty(host.Drain());
    }

    // Bug: an inner page search leaks past its end, so later widgets use the inner search.
    [Fact]
    public async Task NestedPageSearches_TheInnerAppliesInsideIt_AndTheOuterAgainAfterIt()
    {
        await using var host = await StartWithOther();

        string page = await Get(host, "?q=chisel", path: "/test/page-search/nested");

        Assert.All(new[] { ("a", "Other"), ("b", Store), ("c", "Other") },
            expected => Assert.Contains($"data-lucene-suite-page=\"{expected.Item2}\"", Region(page, expected.Item1)));
    }

    // Bug: content that throws inside a page search leaves it set, so markup rendered later in the request, such as an error page, uses it.
    // A view cannot catch an exception from inside a tag helper, so the tag helpers run directly here.
    [Fact]
    public async Task PageSearch_WhoseContentThrows_RestoresTheOuterSearch_AndNoneAfterTheOutermost()
    {
        var http = new DefaultHttpContext();
        string? afterInner = null;

        await RunPageSearch(http, "Other", async () =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => RunPageSearch(http, Store, () => throw new InvalidOperationException()));
            afterInner = WidgetSearch.Resolve(http, "");
        });

        Assert.Equal("Other", afterInner);
        Assert.Equal("", WidgetSearch.Resolve(http, ""));
    }

    /// <summary>Runs <c>&lt;lucene-suite-page-search search="<paramref name="search"/>"&gt;</c> over <paramref name="content"/> in <paramref name="http"/>.</summary>
    private static Task RunPageSearch(HttpContext http, string search, Func<Task> content) =>
        new LuceneSuitePageSearchTagHelper { Search = search, ViewContext = new ViewContext { HttpContext = http } }.ProcessAsync(
            new TagHelperContext([], new Dictionary<object, object>(), "page-search"),
            new TagHelperOutput("lucene-suite-page-search", [], async (_, _) =>
            {
                await content();
                return new DefaultTagHelperContent();
            }));

    // Bug: widgets that resolve their search through the page run it once each, so one visitor search is recorded several times.
    [Fact]
    public async Task BoxFiltersAndResultsWidgets_OnThePagesSearch_RecordOneSearch()
    {
        await using var host = await StartWithOther();

        string page = await Get(host, "?q=chisel", path: "/test/page-search/all");

        Assert.All(new[] { "box", "filters", "results" }, name => Assert.NotEqual("", Region(page, name)));
        Assert.Equal(Store, Assert.Single(host.Drain()).Endpoint);
    }

    [Fact]
    public async Task Pages_ShareTheSearchLimitWithTheEndpoint_OnePermitPerPage_NoneInEditModeOrWithoutASearch()
    {
        await using var host = await Start(o => o.SearchesPerMinute = 1);

        await Get(host, "?part=all");
        await Get(host, "?q=chisel&part=all", edit: true);
        string first = await Get(host, "?price=..1000&part=all");
        var endpoint = await host.Client.GetAsync(Api + "?q=chisel");
        string limited = await Get(host, "?q=chisel&part=hits");

        Assert.Contains("lucene-suite-results__list", Region(first, "hits"));
        Assert.Equal(HttpStatusCode.TooManyRequests, endpoint.StatusCode);
        Assert.Contains("Search is unavailable right now.", Region(limited, "hits"));
        Assert.DoesNotContain("<ol", Region(limited, "hits"));
        Assert.Single(host.Drain());
    }

    [Fact]
    public async Task EveryComponentOnOnePage_RecordsOneSearch()
    {
        await using var host = await Start(o => o.PageSize = 1, search: o => o.UseSearch<HostileSuggestingSearch>());

        string page = await Get(host, "?price=..1000&part=all");

        Assert.All(new[] { "stats", "did-you-mean", "pagination", "filters", "hits" }, name => Assert.NotEqual("", Region(page, name)));
        Assert.Single(host.Drain());
    }

    [Theory]
    [InlineData("?q=chisel&sort=price", SuiteProjectionTests.Behavior.Cards, "ok")]
    [InlineData("", SuiteProjectionTests.Behavior.Cards, "notSearched")]
    [InlineData("?q=chisel", SuiteProjectionTests.Behavior.Throw, "unavailable")]
    [InlineData("?q=chisel", SuiteProjectionTests.Behavior.Unserializable, "unavailable")]
    public async Task RootData_ParsesToTheEndpointsBodyForTheSameRequest(string query, SuiteProjectionTests.Behavior behavior, string status)
    {
        await using var host = await Start(search: o => o.UseSearch<HostileSuggestingSearch>(), log: new SuiteProjectionTests.ProjectorLog { Behavior = behavior });

        var page = JsonNode.Parse(PageData(await Get(host, query, path: "/test/root/empty")))!;
        string endpoint = await host.Client.GetStringAsync(Api + query);

        // The page and the endpoint each record their own search; the endpoint's id is swapped for the page's wherever it appears.
        if (page["searchId"]?.GetValue<Guid>() is { } pageId && JsonNode.Parse(endpoint)!["searchId"]?.GetValue<Guid>() is { } endpointId)
        {
            endpoint = endpoint.Replace(endpointId.ToString(), pageId.ToString(), StringComparison.Ordinal).Replace(endpointId.ToString("N"), pageId.ToString("N"), StringComparison.Ordinal);
        }

        Assert.Equal(status, page["status"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(endpoint), page), $"page: {page.ToJsonString()}\nendpoint: {endpoint}");
    }

    [Fact]
    public async Task RootData_ForAnInvalidRequest_SaysInvalid()
    {
        await using var host = await Start();

        Assert.Equal("{\"status\":\"invalid\"}", PageData(await Get(host, "?q=chisel&page=zqx", path: "/test/root/empty")));
    }

    [Fact]
    public async Task RootData_ThatCannotBeSerialized_LogsWithoutTheSearchText()
    {
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Start(log: new SuiteProjectionTests.ProjectorLog { Behavior = SuiteProjectionTests.Behavior.Unserializable },
            services: collection => collection.AddSingleton<Microsoft.Extensions.Logging.ILogger<SuiteSearchEndpoint>>(logger));

        var page = JsonNode.Parse(PageData(await Get(host, "?q=chisel", path: "/test/root/empty")))!;

        Assert.Equal("unavailable", page["status"]!.GetValue<string>());
        var entry = Assert.Single(logger.Entries, entry => entry.Message.Contains("could not serialize its page data", StringComparison.Ordinal));
        Assert.Contains(nameof(InvalidOperationException), entry.Message);
        Assert.DoesNotContain("chisel", entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(logger.Exceptions);
    }

    [Fact]
    public async Task RootData_EscapesMarkupInTheQueryAndHitData_EvenWhenTheHostRelaxesJsonEscaping()
    {
        const string Hostile = "</script><script>alert(1)</script>";
        var searcher = SuiteSearchEndpointTests.Build([(new ProductDocument { ItemGuid = Guid.NewGuid(), Title = "chisel " + Hostile, Price = 1m, Url = "~/shop/x" }, SuiteDocumentWriterTests.ProductType)]);
        await using var host = await Start(searcher: searcher,
            services: services => services.Configure<JsonOptions>(o => o.SerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping));

        string html = await Get(host, "?q=" + Uri.EscapeDataString("chisel " + Hostile), path: "/test/root/tag");

        Assert.DoesNotContain("<script>alert", html);
        var data = JsonNode.Parse(PageData(html))!;
        Assert.Equal("chisel " + Hostile, data["query"]!.GetValue<string>());
        Assert.Equal("chisel " + Hostile, data["hits"]![0]!["data"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task RootInEditMode_SaysNotSearched()
    {
        await using var host = await Start();

        var data = JsonNode.Parse(PageData(await Get(host, "?q=chisel", edit: true, path: "/test/root/empty")))!;

        Assert.Equal("notSearched", data["status"]!.GetValue<string>());
        Assert.Empty(data["hits"]!.AsArray());
    }

    [Fact]
    public async Task RootAroundCountHitsAndPagination_RecordsOneSearch()
    {
        await using var host = await Start(o => o.PageSize = 1);

        string html = await Get(host, All, path: "/test/root/tag");

        Assert.Contains("lucene-suite-results__list", html);
        Assert.Contains("lucene-suite-pagination", html);
        Assert.Single(host.Drain());
    }

    [Fact]
    public async Task Root_WrapsItsContentAndData_TheSameWithTheTagHelperAndBeginSearch()
    {
        await using var host = await Start(o => o.PageSize = 1);

        string tag = Squeeze(Region(await Get(host, All, path: "/test/root/tag"), "root"));
        string html = Squeeze(Region(await Get(host, All, path: "/test/root/html"), "root"));

        Assert.Matches("^<div class=\"lucene-suite-search\" data-lucene-suite-page=\"Store\" data-lucene-suite-events=\"/lucenesuite/events\"><p class=\"lucene-suite-results__status\">.*</nav><script type=\"application/json\" data-lucene-suite-page-data>\\{\"status\":\"ok\".*\\}</script><script type=\"module\" src=\"/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js\"></script></div>$", tag);
        // Each request records its own search, so the ids differ.
        Assert.Equal(Ids().Replace(tag, "id"), Ids().Replace(html, "id"));
    }

    // Bug: clicks a plugin marks in a server-rendered root are lost, or sent to an address that does not exist.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Root_CarriesTheEventsUrlWithThePathBase_OnlyWhenEventsAreMapped(bool mapped)
    {
        await using var host = await Start(
            events: mapped,
            services: services => services.AddSingleton<IStartupFilter>(new PathBaseFilter("/a&b")));

        string root = Regex.Match(await Get(host, "?q=chisel", path: "/test/root/tag"), "<div class=\"lucene-suite-search\"[^>]*>").Value;

        Assert.Equal($"<div class=\"lucene-suite-search\" data-lucene-suite-page=\"Store\"{(mapped ? " data-lucene-suite-events=\"/a&amp;b/lucenesuite/events\"" : string.Empty)}>", root);
    }

    [Fact]
    public async Task RootOfAnUndeclaredSearch_FailsThePage()
    {
        await using var host = await Start();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.Client.GetAsync("/test/root/undeclared"));

        Assert.Contains("'Stroe'", error.Message);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task Roots_WriteTheCoreModuleOncePerRequest_UnlessTheLayoutLoadsTheAssets(bool assetsInLayout, int tags)
    {
        await using var host = await Start(o => o.AssetsInLayout = assetsInLayout);

        string html = await Get(host, "?q=chisel", path: "/test/root/twice");

        Assert.Equal(2, Regex.Count(html, "data-lucene-suite-page-data"));
        Assert.Equal(tags, Regex.Count(html, "<script type=\"module\" src=\"/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js\"></script>"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResultsAttributeHelper_WritesTheShippedListsTrackingAttributes_AndNoneInPreview(bool preview)
    {
        await using var host = await Start();

        string html = await Get(host, "?q=chisel&part=list", preview);

        // The shipped list writes class and start before the contract, so the contract is what follows start.
        string shipped = Regex.Match(Region(html, "hits"), "<ol class=\"lucene-suite-results__list\" start=\"1\"(.*?)>").Groups[1].Value;
        Assert.Equal(preview, shipped.Length == 0);
        Assert.Equal($"<ol class=\"site-list\"{shipped}></ol>", Region(html, "list"));
    }

    [Fact]
    public async Task UnreadablePreviewState_RendersTheSearchAsInPreview_AndRecordsNothing()
    {
        await using var host = await Start(services: collection => collection.AddSingleton<ISuitePreviewState>(new UnreadablePreview()));

        string html = await Get(host, All);

        Assert.Equal(Golden(GoldenPreviewHits), Ids().Replace(Region(html, "hits"), "id"));
        Assert.Contains("<fieldset class=\"lucene-suite-search-box__fields\" disabled=\"disabled\">", Region(html, "box"));
        Assert.Empty(host.Drain());
    }

    [Fact]
    public async Task OldFacetParameters_AreIgnored_TheSearchRunsAsWithoutThem()
    {
        await using var host = await Start(o => o.PageSize = 1);

        string old = await Get(host, $"{All}&f.Type=x&f.Brand=Oak&part=all");
        string current = await Get(host, $"{All}&part=all");

        Assert.Contains("lucene-suite-results__list", Region(old, "hits"));
        Assert.DoesNotContain("f.", Region(old, "pagination"), StringComparison.Ordinal);
        Assert.Equal(Ids().Replace(Region(current, "hits") + Region(current, "pagination"), "id"), Ids().Replace(Region(old, "hits") + Region(old, "pagination"), "id"));
    }

    [Theory]
    [InlineData(256, true)]
    [InlineData(257, false)]
    public async Task SearchBoxAndHits_ShowTheTypedQuery_OnlyUpToTheLengthTheSearchAccepts(int length, bool shown)
    {
        await using var host = await Start();
        string text = new('z', length);

        string html = await Get(host, $"?q=%20{text}%20");

        Assert.Contains($"name=\"q\" value=\"{(shown ? text : "")}\"", Region(html, "box"));
        Assert.Contains(shown ? $"0 results for “{text}”" : "This search could not be run.", Region(html, "hits"));
    }

    [Fact]
    public async Task SearchBox_SuggestMinLength_IsTheSuggestionIndexsEffectiveSetting()
    {
        var options = new SuiteSearchOptions();
        var saved = IndexSettings.EffectiveIndexSettings.Defaults(options, Index) with { SuggestionMinInputLength = 4 };
        await using var host = await Start(o => o.SuggestionIndexes = [Index], services: collection => collection.AddSingleton<IndexSettings.IndexSettingsProvider>(new FixedIndexSettings(options, saved)));

        string box = Region(await Get(host, "?part=box"), "box");

        Assert.Contains($"data-lucene-suite-index=\"{Index}\" data-lucene-suite-min-length=\"4\"", box);
    }

    /// <summary>Where the layout tests' path base puts the packaged assets.</summary>
    private const string AssetsUrl = "/shop/_content/XperienceCommunity.Lucene.Suite.Widgets/";

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task Layout_WithAssetsInLayout_ComponentsWriteNoAssetTags_AndTheHelpersWriteEachAssetOnce(string helper)
    {
        await using var host = await StartLayout(o => o.AssetsInLayout = true);

        string html = await Get(host, $"?q=chisel&helper={helper}", path: "/test/assets-layout");

        string components = Region(html, "components");
        Assert.Contains("data-lucene-suite-suggest=", components);
        Assert.Contains("data-lucene-suite-item=", components);
        Assert.DoesNotContain("<link", components);
        Assert.DoesNotContain("<script type=\"module\"", components);
        Assert.Equal($"<link rel=\"stylesheet\" href=\"{AssetsUrl}lucene-suite-suggest.css\" />", Region(html, "styles"));
        Assert.Equal(
            $"<script type=\"module\" src=\"{AssetsUrl}lucene-suite-suggest.js\"></script>\n<script type=\"module\" src=\"{AssetsUrl}lucene-suite-results.js\"></script>\n<script type=\"module\" src=\"{AssetsUrl}lucene-suite-search.js\"></script>",
            Region(html, "scripts"));
    }

    [Fact]
    public async Task Layout_WithoutAssetsInLayout_ComponentsWriteEachAssetOnce_AtTheHelpersUrls_AndTheBoxesGetUniqueIds()
    {
        await using var host = await StartLayout();

        string html = await Get(host, "?q=chisel", path: "/test/assets-layout");

        string components = Region(html, "components");
        foreach (string file in new[] { "lucene-suite-suggest.css", "lucene-suite-suggest.js", "lucene-suite-results.js", "lucene-suite-search.js" })
        {
            string url = $"\"{AssetsUrl}{file}\"";
            Assert.Equal(1, components.Split(url).Length - 1);
            Assert.Contains(url, Region(html, file.EndsWith(".css", StringComparison.Ordinal) ? "styles" : "scripts"));
        }

        Assert.All(new[] { "lucene-suite-q-1", "lucene-suite-q-1-listbox", "lucene-suite-q-2", "lucene-suite-q-2-status" }, id => Assert.Contains($"id=\"{id}\"", components));
    }

    [Fact]
    public async Task Layout_WithSuggestionStylesOff_NothingWritesTheStylesheet()
    {
        await using var host = await StartLayout(o => o.SuggestionStyles = false);

        string html = await Get(host, "?q=chisel", path: "/test/assets-layout");

        Assert.Equal(string.Empty, Region(html, "styles"));
        Assert.DoesNotContain("lucene-suite-suggest.css", html);
        Assert.Contains("lucene-suite-suggest.js", Region(html, "components"));
    }

    [Fact]
    public async Task LayoutHelpers_PutTheEncodedNonceOnEveryTag_TagAndHtmlHelpersAlike()
    {
        await using var host = await StartLayout(o => o.AssetsInLayout = true);
        string query = "?nonce=" + Uri.EscapeDataString("a\"b<c");

        string tag = await Get(host, query + "&helper=tag", path: "/test/assets-layout");
        string html = await Get(host, query + "&helper=html", path: "/test/assets-layout");

        string assets = Region(tag, "styles") + "\n" + Region(tag, "scripts");
        Assert.Equal(4, assets.Split(" nonce=").Length - 1);
        Assert.Equal(4, assets.Split(" nonce=\"a&quot;b&lt;c\"").Length - 1);
        Assert.Equal(assets, Region(html, "styles") + "\n" + Region(html, "scripts"));
    }

    /// <summary>A host for the layout page: suggestions on for the declared search's index, under the path base <c>/shop</c>.</summary>
    /// <param name="widgets">Sets the widgets options after suggestions are turned on.</param>
    private static Task<Host> StartLayout(Action<SuiteWidgetsOptions>? widgets = null) => Start(
        o =>
        {
            o.SuggestionIndexes = [Index];
            widgets?.Invoke(o);
        },
        services: collection => collection.AddSingleton<IStartupFilter>(new PathBaseFilter("/shop")));

    /// <summary>Sets a fixed path base on every request, as a site under a virtual directory gets.</summary>
    /// <param name="pathBase">The path base.</param>
    private sealed class PathBaseFilter(string pathBase) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Request.PathBase = pathBase;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    /// <summary>Starts a host that declares <see cref="Store"/> over <see cref="Documents"/>, with MVC, the events and suggest endpoints.</summary>
    /// <param name="widgets">Sets the widgets options.</param>
    /// <param name="siteFirst">Whether the test assembly's views come before the package's, as an application's own views do.</param>
    /// <param name="search">Sets the declared search's options beyond its summary field.</param>
    /// <param name="log">The product projector's log, which sets how it behaves; null projects every product.</param>
    /// <param name="searcher">The index; null for <see cref="Documents"/>.</param>
    /// <param name="services">Adds or configures services of the test, after the host's own, so it can replace them.</param>
    /// <param name="map">Maps more endpoints.</param>
    /// <param name="events">Whether to map the events endpoint.</param>
    private static Task<Host> Start(Action<SuiteWidgetsOptions>? widgets = null, bool siteFirst = false, Action<SuiteSearchEndpointOptions>? search = null,
        SuiteProjectionTests.ProjectorLog? log = null, IndexSearcher? searcher = null, Action<IServiceCollection>? services = null, Action<WebApplication>? map = null, bool events = true) => Host.Start(
        configure: widgets,
        index: Index,
        searcher: searcher ?? Searcher,
        map: app =>
        {
            app.MapControllers();
            if (events)
            {
                app.MapLuceneSuiteEvents();
            }

            app.MapLuceneSuiteSuggestions();
            app.MapLuceneSuiteSearch(Api, Store);
            map?.Invoke(app);
        },
        services: collection =>
        {
            collection.AddSingleton(log ?? new SuiteProjectionTests.ProjectorLog())
                .AddSingleton<IFileVersionProvider>(new NoFileVersion())
                .AddSingleton<ISuitePreviewState>(new EditablePreview())
                .AddSingleton<CMS.Websites.IWebPageUrlRetriever>(new OnePageUrl())
                .AddSingleton<ISuiteEditorStrings>(new EnglishEditorStrings())
                .AddLuceneSuiteProjector<SuiteProjectionTests.ProductCards, SuiteProjectionTests.ProductPageModel>(Index)
                .AddLuceneSuiteSearch(Store, Definition, o =>
                {
                    o.SummaryField = nameof(ProductDocument.Brand);
                    search?.Invoke(o);
                });
            var mvc = collection.AddControllersWithViews();
            var package = typeof(LuceneSuiteHitsModel).Assembly;
            var site = typeof(SuiteSearchComponentsTests).Assembly;
            foreach (var part in siteFirst ? new[] { site, package } : [package, site])
            {
                mvc.AddApplicationPart(part);
            }

            // Last, so a test's services replace the doubles above.
            services?.Invoke(collection);
        });

    /// <summary>A sentence of six words whose first word is markup, as natural-language filters receive it.</summary>
    private const string InterpretedQuery = "?q=%3Cscript%3Ealert(1)%3C%2Fscript%3E%20mallet%20under%2025%20dollars%20please";

    /// <summary>A host from <see cref="Start"/> whose index has natural-language filters on, with <paramref name="chat"/> as the site's chat client.</summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="widgets">Sets the widgets options.</param>
    private static Task<Host> StartInterpreting(FakeChat chat, Action<SuiteWidgetsOptions>? widgets = null) => Start(widgets, services: collection =>
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        collection.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(options, EffectiveIndexSettings.Defaults(options, Index) with { NaturalLanguageFilters = true }))
            .AddSingleton<IChatClient>(chat);
    });

    /// <summary>A host from <see cref="Start"/> that also declares the search <c>Other</c>, over the same index.</summary>
    private static Task<Host> StartWithOther() => Start(services: collection => collection.AddLuceneSuiteSearch("Other", Definition));

    /// <summary>The test page (or the page at <paramref name="path"/>) with <paramref name="query"/>, optionally as a Kentico preview or in Page Builder edit mode.</summary>
    private static async Task<string> Get(Host host, string query, bool preview = false, bool edit = false, string path = Page)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path + query);
        if (preview || edit)
        {
            request.Headers.Add(HeaderPreview.Header, edit ? "edit" : "preview");
        }

        var response = await host.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>The text between <c>&lt;!--name--&gt;</c> and <c>&lt;!--/name--&gt;</c>, trimmed.</summary>
    private static string Region(string html, string name)
    {
        int start = html.IndexOf($"<!--{name}-->", StringComparison.Ordinal) + name.Length + 7;
        return html[start..html.IndexOf($"<!--/{name}-->", StringComparison.Ordinal)].Trim();
    }

    /// <summary>The page model's <c>LinkToPage(n)</c> for each page, as the test page writes them, decoded.</summary>
    private static List<string> PageLinks(string html) =>
        [.. Regex.Matches(Region(html, "links"), "href=\"([^\"]+)\"").Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))];

    /// <summary>The text of the first page data block in <paramref name="html"/>.</summary>
    private static string PageData(string html) => Regex.Match(html, "<script type=\"application/json\" data-lucene-suite-page-data>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;

    /// <summary><paramref name="html"/> without the whitespace between tags.</summary>
    private static string Squeeze(string html) => Regex.Replace(html, ">\\s+<", "><");

    /// <summary>Search IDs in either format.</summary>
    [GeneratedRegex("[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}")]
    private static partial Regex Ids();

    /// <summary>The search ID a tracked list carries.</summary>
    [GeneratedRegex("data-lucene-suite-search=\"([0-9a-f-]{36})\"")]
    private static partial Regex SearchIdOf();

    /// <summary>Preview state from the test header: "preview", "edit" (Page Builder edit mode, which is also a preview), or none.</summary>
    private sealed class EditablePreview : ISuitePreviewState
    {
        public SuitePreview Get(HttpContext context) => context.Request.Headers[HeaderPreview.Header].ToString() switch
        {
            "edit" => new(true, true),
            "preview" => new(true, false),
            _ => default,
        };
    }

    /// <summary>A per-search service that always proposes a correction holding markup, as a poisoned index term could.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class HostileSuggestingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            response with { DidYouMean = new SuiteDidYouMean("<b>oak</b> chisel", SuiteDidYouMeanSource.IndexTerms) };
    }

    /// <summary>
    /// A per-search service that reports rule output by query text: "chisel" gets synonyms and stopwords (repeated in other case, one holding
    /// markup) and a rule's data, "stop" only a stopword, "data" only a rule's data, browsing without text a stopword and a Did you mean;
    /// anything else none.
    /// </summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class RuleOutputSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        private static readonly SuiteRuleUserData Banner = new(7, JsonDocument.Parse("""{"banner":"<i>Sale</i>"}""").RootElement);

        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) => request.Query switch
        {
            "chisel" => response with
            {
                AppliedSynonyms = [new(1, "chisel", "<b>gouge</b>"), new(2, "chisel", "<B>GOUGE</B>"), new(3, "chisel", "carving tool")],
                RemovedStopwords = ["the", "THE"],
                UserData = [Banner],
            },
            "stop" => response with { RemovedStopwords = ["the"] },
            "data" => response with { UserData = [Banner] },
            null or "" => response with { RemovedStopwords = ["the"], DidYouMean = new SuiteDidYouMean("oak", SuiteDidYouMeanSource.IndexTerms) },
            _ => response,
        };
    }

    /// <summary>Leaves asset URLs unversioned, so they do not depend on the files on disk.</summary>
    private sealed class NoFileVersion : IFileVersionProvider
    {
        public string AddFileVersionToPath(PathString requestPathBase, string path) => path;
    }
}

/// <summary>Renders the declared search's components for <see cref="SuiteSearchComponentsTests"/>.</summary>
public sealed class SearchComponentsTestController : Controller
{
    [HttpGet("/test/components")]
    public IActionResult Components() => View("~/Views/SearchComponents.cshtml");

    [HttpGet("/test/root/{variant}")]
    public IActionResult Root(string variant) => View("~/Views/SearchRoot.cshtml", (object)variant);

    [HttpGet("/test/widget/{kind}/{search}/{variant}")]
    public IActionResult Widget() => View("~/Views/SearchWidgets.cshtml");

    [HttpGet("/test/page-search/{variant}")]
    public IActionResult PageSearch() => View("~/Views/PageSearchWidgets.cshtml");

    [HttpGet("/test/assets-layout")]
    public IActionResult AssetsLayout() => View("~/Views/AssetsLayout.cshtml");
}
