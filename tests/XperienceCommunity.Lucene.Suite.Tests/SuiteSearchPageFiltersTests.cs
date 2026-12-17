using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using HeaderPreview = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.HeaderPreview;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The filters of a declared search on a page: the described manifest, the link and form helpers, range inputs, and the total, Did you mean and page
/// links, over a real in-memory index.
/// </summary>
public sealed class SuiteSearchPageFiltersTests
{
    private const string Index = "page-filters-test";
    private const string Store = "Store";
    private const string PagePath = "/search";
    private const string ApiPath = "/api/store";

    // Added dates straddle the end of 2026-06-30 (UTC): the chisel is on that day, the mallet just after it, the gouge just before it.
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, InStock = true, Added = new DateTime(2026, 6, 30, 10, 0, 0, DateTimeKind.Utc), Url = "/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, InStock = false, Added = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), Url = "/tools/mallet" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, InStock = true, Added = new DateTime(2026, 6, 29, 23, 0, 0, DateTimeKind.Utc), Url = "/tools/gouge" },
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<RangeFilter>("added", d => d.Added)
        .Filter<BooleanFilter>("instock", d => d.InStock)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price)))
        .Label("brand", "Brand"));

    [Fact]
    public async Task Filters_OnASearchedPage_AreTheEndpointsFiltersForTheSameRequest()
    {
        await using var host = await Start(o => o.UseSearch<FacetingSearch>());
        const string query = "?instock=true&sort=price&price=..1000";

        var page = await GetPage(host, query);
        using var endpoint = JsonDocument.Parse(await host.Client.GetStringAsync(ApiPath + query));
        var expected = endpoint.RootElement.GetProperty("filters").Deserialize<List<FilterView>>(JsonSerializerOptions.Web)!;

        Assert.Equal("Ok", page.Status);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(page.Filters));
        Assert.Equal([("Hart", 2, false), ("Crown", 1, false)], page.Filters[0].Options!.Select(option => (option.Value, option.Count!.Value, option.Selected)));
        Assert.True(Assert.Single(page.Filters.Single(filter => filter.Name == "instock").Options!).Selected);
    }

    [Theory]
    [InlineData("", false, "NotSearched")]
    [InlineData("?q=chisel&price=zqx", false, "Invalid")]
    [InlineData("?q=chisel&instock=true", true, "Unavailable")]
    public async Task Filters_OnAPageThatDidNotSearch_CarryNoOptions_AndStayVisibleAsBound(string query, bool failing, string status)
    {
        await using var host = await Start(o => _ = failing ? o.UseSearch<ThrowingSearch>() : o.UseSearch<FacetingSearch>());

        var page = await GetPage(host, query);

        Assert.Equal(status, page.Status);
        Assert.Equal(6, page.Filters.Count);
        Assert.All(page.Filters, filter => Assert.Equal((null, filter.Active), (filter.Options, filter.Visible)));
    }

    [Fact]
    public async Task Links_KeepTheRawQueryAndOtherFiltersInDeclarationOrder_DropThePage_AndContinueATrackedSearch()
    {
        await using var host = await Start();

        var page = await GetPage(host, "?price=..1000&q=Oak%20Chisel&maker=Hart&page=2");

        string next = $"&sid={page.SearchId:N}&seq={page.Sequence + 1}";
        Assert.Equal("?q=Oak%20Chisel&maker=Hart&maker=Crown&price=..1000" + next, page.Links.Toggled);
        Assert.Equal("?q=Oak%20Chisel&price=..1000" + next, page.Links.ToggledOff);
        Assert.Equal("?q=Oak%20Chisel&maker=Hart&price=5..50" + next, page.Links.PriceSet);
        Assert.Equal("?q=Oak%20Chisel" + next, page.Links.Cleared);
        Assert.Equal(["q=Oak Chisel", "maker=Hart", $"sid={page.SearchId:N}", $"seq={page.Sequence + 1}"], page.Links.FormFieldsExceptPrice);
        Assert.Equal(["maker=Hart", "price=..1000"], page.Links.FormFieldsOfANewSearch);
    }

    [Fact]
    public async Task Links_OfAnUntrackedSearch_CarryNoContinuation()
    {
        await using var host = await Start();
        using var request = new HttpRequestMessage(HttpMethod.Get, PagePath + "?q=chisel&maker=Hart");
        request.Headers.Add(HeaderPreview.Header, "preview");

        var page = (await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web))!;

        Assert.Equal("?q=chisel&maker=Hart&maker=Crown", page.Links.Toggled);
        Assert.Equal("?q=chisel", page.Links.Cleared);
        Assert.Equal(["q=chisel", "maker=Hart"], page.Links.FormFieldsExceptPrice);
    }

    [Fact]
    public async Task Links_OfASearchWithNothing_StayOnThePage_AndEncodeHostileValues()
    {
        await using var host = await Start();

        var page = await GetPage(host, "");

        Assert.Equal("?maker=%2F%2Fevil.example&maker=javascript%3Ax", page.Links.Hostile);
        Assert.Equal("?", page.Links.Cleared);
    }

    [Fact]
    public async Task Links_AndFormFields_ForAnUndeclaredFilter_ThrowNamingIt()
    {
        await using var host = await Start();

        var page = await GetPage(host, "?q=chisel");

        Assert.Equal(3, page.Links.UndeclaredErrors.Count);
        Assert.All(page.Links.UndeclaredErrors, error => Assert.Contains("\"colour\"", error));
    }

    [Theory]
    [InlineData("?price.min=50&price.max=200", "50..200", "Ok")]
    [InlineData("?price.min=50&price.max=", "50..", "Ok")]
    [InlineData("?price.max=50", "..50", "Ok")]
    [InlineData("?q=chisel&price=10..20&price.min=&price.max=", null, "Ok")]
    [InlineData("?price=10..20&price.min=5", "5..", "Ok")]
    [InlineData("?price.min=abc&price.max=200", null, "Invalid")]
    public async Task RangeInputs_OnAPage_BindAsOneRange_ThatWinsOverTheRangeKey(string query, string? range, string status)
    {
        await using var host = await Start();

        var response = await host.Client.GetAsync(PagePath + query);
        var page = (await response.Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web))!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(status, page.Status);
        Assert.Equal(range, page.State.GetValueOrDefault("price")?.Single());
        if (range is not null)
        {
            Assert.Contains("price=" + range, page.Links.Toggled);
        }
    }

    [Fact]
    public async Task RangeInputs_OnAPage_NarrowTheHits()
    {
        await using var host = await Start();

        var page = await GetPage(host, "?price.min=50&price.max=200&sort=price");

        Assert.Equal(["Carving gouge", "Oak chisel"], page.Titles);
    }

    [Fact]
    public async Task RangeInputs_AreUnknownKeysToTheEndpoint()
    {
        await using var host = await Start();

        var response = await host.Client.GetAsync(ApiPath + "?price.min=10");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("price.min", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(PagePath, "..2026-06-30", new[] { "Carving gouge", "Oak chisel" })]
    [InlineData(ApiPath, "..2026-06-30", new[] { "Carving gouge", "Oak chisel" })]
    [InlineData(PagePath, "..2026-06-30T00:00:00", new[] { "Carving gouge" })]
    [InlineData(ApiPath, "2026-06-30..2026-06-30", new[] { "Oak chisel" })]
    public async Task DateOnlyMaximum_IncludesTheWholeDay_AndAnExplicitTimeStaysExact(string path, string range, string[] titles)
    {
        await using var host = await Start();

        string body = await host.Client.GetStringAsync(path + "?sort=price&added=" + range);
        var root = JsonDocument.Parse(body).RootElement;
        var found = path == PagePath
            ? root.GetProperty("titles").EnumerateArray().Select(title => title.GetString())
            : root.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data").GetProperty("title").GetString());

        Assert.Equal(titles, found);
    }

    [Fact]
    public async Task TotalAndDidYouMean_OnASearchedPage_AreTheEndpointsForTheSameRequest()
    {
        await using var host = await Start(o => o.UseSearch<SuggestingSearch>());
        const string query = "?q=chisel%20mallet%20gouge&maker=Hart";

        var page = await GetPage(host, query);
        using var endpoint = JsonDocument.Parse(await host.Client.GetStringAsync(ApiPath + query));

        Assert.Equal((2, "oak chisel"), (page.Paging.TotalHits, page.Paging.DidYouMean));
        Assert.Equal((endpoint.RootElement.GetProperty("totalHits").GetInt32(), endpoint.RootElement.GetProperty("didYouMean").GetProperty("text").GetString()),
            (page.Paging.TotalHits, page.Paging.DidYouMean));
    }

    [Theory]
    [InlineData("", "NotSearched")]
    [InlineData("?q=chisel&price=zqx", "Invalid")]
    [InlineData("?q=chisel&instock=true", "Unavailable")]
    public async Task TotalAndDidYouMean_OnAPageThatDidNotSearch_AreEmpty_AndPageOneStillLinks(string query, string status)
    {
        // The search runs and suggests, then its projector fails: the page is Unavailable with a response that must not leak.
        await using var host = await Start(o => o.UseSearch<SuggestingSearch>().UseProjector<SuiteProjectionTests.ProductCards>(),
            services => services.AddSingleton(new SuiteProjectionTests.ProjectorLog { Behavior = SuiteProjectionTests.Behavior.Throw }));

        var page = await GetPage(host, query);

        Assert.Equal(status, page.Status);
        Assert.Equal((0, null, null), (page.Paging.TotalHits, page.Paging.DidYouMean, page.Paging.DidYouMeanLink));
        Assert.DoesNotContain("page=", page.Paging.FirstPage);
        Assert.Equal(["page", "page"], page.Paging.OutOfRange);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkToPage_KeepsTheRawQueryAndFiltersInDeclarationOrder_WritesPageBeforeTheContinuation_AndPageOneWithoutIt(bool preview)
    {
        await using var host = await Start(o => o.PageSize = 1);
        using var request = new HttpRequestMessage(HttpMethod.Get, PagePath + "?price=..1000&q=Chisel%20Mallet%20Gouge&maker=Hart&maker=Crown&page=2");
        if (preview)
        {
            request.Headers.Add(HeaderPreview.Header, "preview");
        }

        var page = (await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web))!;

        string next = preview ? "" : $"&sid={page.SearchId:N}&seq={page.Sequence + 1}";
        Assert.Equal((preview, 3), (page.SearchId is null, page.Paging.TotalPages));
        Assert.Equal("?q=Chisel%20Mallet%20Gouge&maker=Hart&maker=Crown&price=..1000&page=3" + next, page.Paging.ThirdPage);
        Assert.Equal("?q=Chisel%20Mallet%20Gouge&maker=Hart&maker=Crown&price=..1000" + next, page.Paging.FirstPage);
        Assert.Equal(["page", "page"], page.Paging.OutOfRange);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DidYouMeanLink_StartsANewSearchForTheSuggestion_CreditedOnlyWhenTracked(bool preview)
    {
        await using var host = await Start(o => (o.PageSize, _) = (2, o.UseSearch<SuggestingSearch>()));
        using var request = new HttpRequestMessage(HttpMethod.Get, PagePath + "?q=chisl%20mallet%20gouge&maker=Hart&maker=Crown&page=2");
        if (preview)
        {
            request.Headers.Add(HeaderPreview.Header, "preview");
        }

        var page = (await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web))!;

        Assert.Equal(preview ? "?q=oak%20chisel" : $"?q=oak%20chisel&dym={page.SearchId:D}", page.Paging.DidYouMeanLink);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("same-origin", true)]
    [InlineData("cross-site", false)]
    public async Task DidYouMeanLink_FollowedSameOrigin_RecordsTheNewSearchAsAccepted(string? fetchSite, bool credited)
    {
        await using var host = await Start(o => o.UseSearch<SuggestingSearch>());
        var shown = await GetPage(host, "?q=chisl");
        host.Drain();
        using var follow = new HttpRequestMessage(HttpMethod.Get, PagePath + shown.Paging.DidYouMeanLink);
        if (fetchSite is not null)
        {
            follow.Headers.Add("Sec-Fetch-Site", fetchSite);
        }

        await host.Client.SendAsync(follow);

        var recorded = Assert.Single(host.Drain());
        Assert.Equal(("oak chisel", credited ? shown.SearchId : null), (recorded.QueryText, recorded.DidYouMeanOf));
        Assert.NotEqual(shown.SearchId, recorded.SearchId);
    }

    /// <summary>Starts a host that declares <see cref="Store"/>, renders it at <see cref="PagePath"/> and maps it at <see cref="ApiPath"/>.</summary>
    /// <param name="configure">Sets the declared search's options.</param>
    /// <param name="services">Adds services of the test, such as a projector's log.</param>
    private static Task<Host> Start(Action<SuiteSearchEndpointOptions>? configure = null, Action<IServiceCollection>? services = null) =>
        Host.Start(index: Index, searcher: Searcher, services: collection =>
        {
            collection.AddLuceneSuiteSearch(Store, Definition, configure);
            services?.Invoke(collection);
        }, map: app =>
        {
            app.MapLuceneSuiteSearch(ApiPath, Store);
            app.MapGet(PagePath, async (HttpContext context) =>
            {
                var page = await context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, Store);
                return Results.Json(new PageView(page.Status.ToString(), page.SearchId, page.Sequence, page.State,
                    [.. page.Filters.Select(filter => new FilterView(filter.Name, filter.Identifier, filter.Label, filter.Active, filter.Visible, filter.Options))],
                    [.. page.Hits.Select(hit => hit.Title)], Links(page), Paging(page)), JsonSerializerOptions.Web);
            });
        });

    /// <summary>The links and form fields the test page writes for <paramref name="page"/>, and the messages of the calls naming an undeclared filter.</summary>
    private static LinksView Links(SuiteSearchPage page)
    {
        var errors = new List<string>();
        foreach (var call in new Action[] { () => page.LinkWith("colour", ["red"]), () => page.LinkToggled("colour", "red"), () => page.FormFields("colour") })
        {
            try
            {
                call();
            }
            catch (ArgumentException error)
            {
                errors.Add(error.Message);
            }
        }

        return new LinksView(page.LinkToggled("maker", "Crown"), page.LinkToggled("MAKER", "Hart"), page.LinkWith("price", ["5..50"]), page.LinkWithoutFilters(),
            page.LinkWith("maker", ["//evil.example", "javascript:x"]), [.. page.FormFields("price").Select(field => $"{field.Key}={field.Value}")],
            [.. page.FormFields("q", "SID", "seq").Select(field => $"{field.Key}={field.Value}")], errors);
    }

    /// <summary>
    /// The total, Did you mean and page links the test page writes for <paramref name="page"/>, and the parameter names of the page links
    /// asked for just outside 1 to max(<see cref="SuiteSearchPage.TotalPages"/>, 1).
    /// </summary>
    private static PagingView Paging(SuiteSearchPage page)
    {
        var outOfRange = new List<string>();
        foreach (int number in new[] { 0, Math.Max(page.TotalPages, 1) + 1 })
        {
            try
            {
                page.LinkToPage(number);
            }
            catch (ArgumentOutOfRangeException error)
            {
                outOfRange.Add(error.ParamName!);
            }
        }

        return new PagingView(page.TotalHits, page.DidYouMean?.Text, page.TotalPages, page.LinkToPage(1), page.TotalPages >= 3 ? page.LinkToPage(3) : null,
            outOfRange, page.DidYouMeanLink());
    }

    /// <summary>The page at <see cref="PagePath"/> with <paramref name="query"/>.</summary>
    private static async Task<PageView> GetPage(Host host, string query) =>
        (await host.Client.GetFromJsonAsync<PageView>(PagePath + query, JsonSerializerOptions.Web))!;

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(string Status, Guid? SearchId, int? Sequence, IReadOnlyDictionary<string, IReadOnlyList<string>> State, List<FilterView> Filters, List<string?> Titles,
        LinksView Links, PagingView Paging);

    /// <summary>A filter as the endpoint and the test page both write it.</summary>
    private sealed record FilterView(string Name, string Identifier, string Label, bool Active, bool Visible, IReadOnlyList<SuiteFilterOption>? Options);

    /// <summary>
    /// The page model's links: maker Crown toggled on, maker Hart toggled off, price set to 5..50, all filters cleared, hostile maker values; the form
    /// fields except price, and without q, sid and seq; and the messages of the calls for an undeclared filter.
    /// </summary>
    private sealed record LinksView(string Toggled, string ToggledOff, string PriceSet, string Cleared, string Hostile, List<string> FormFieldsExceptPrice,
        List<string> FormFieldsOfANewSearch, List<string> UndeclaredErrors);

    /// <summary>
    /// The page model's total, Did you mean text, total pages, links to pages 1 and 3 (null without a third page), the parameter names of the
    /// out-of-range page links, and the Did you mean link.
    /// </summary>
    private sealed record PagingView(int TotalHits, string? DidYouMean, int TotalPages, string FirstPage, string? ThirdPage, List<string> OutOfRange,
        string? DidYouMeanLink);

    /// <summary>A per-search service that always proposes "oak chisel", as Did you mean would for a misspelled query.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class SuggestingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            response with { DidYouMean = new SuiteDidYouMean("oak chisel", SuiteDidYouMeanSource.IndexTerms) };
    }

    /// <summary>A per-search service that reports brand facet counts, as an index with a facets configuration would.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class FacetingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            response with { Facets = [new SuiteFacet("Brand", [new SuiteFacetValue("Hart", 2), new SuiteFacetValue("Crown", 1)])] };
    }

    /// <summary>A per-search service whose hook fails.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    internal sealed class ThrowingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => throw new InvalidOperationException("member lookup failed");
    }
}
