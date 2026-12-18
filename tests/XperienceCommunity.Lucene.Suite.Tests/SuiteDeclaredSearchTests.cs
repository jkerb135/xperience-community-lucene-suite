using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using HeaderPreview = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.HeaderPreview;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Searches declared by name: startup checks, the endpoint mapped from a name, and the page model, on an in-process host over a real in-memory index.</summary>
public sealed class SuiteDeclaredSearchTests
{
    private const string Index = "declared-test";
    private const string Store = "Store";
    private const string PagePath = "/search";
    private const string ApiPath = "/api/store";

    // Sorted by price: Mallet (20, //host link), Carving gouge (75, another site), Oak chisel (129.99, site path).
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, Url = "~/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, Url = "//evil.example/mallet" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, Url = "https://external.example/gouge" },
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price))));

    public static TheoryData<string, bool, string> InvalidDeclarations => new()
    {
        { "definition", false, "display: ProductDocument.Display is not an indexed field" },
        { "definition", true, "display: ProductDocument.Display is not an indexed field" },
        { "projector", false, "projects ArticleDocument documents" },
        { "options", false, "PageSize must be between 1 and 100" },
    };

    [Theory]
    [MemberData(nameof(InvalidDeclarations))]
    public async Task InvalidDeclaration_StopsStartup_NamingTheSearch_EvenWhenNeverMapped(string problem, bool mapped, string expected)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Start(
            services => _ = problem switch
            {
                "definition" => services.AddLuceneSuiteSearch(Store, SuiteSearchDefinition<ProductDocument>.Create(Index, b => b.Filter<RangeFilter>("display", d => d.Display))),
                "projector" => services.AddLuceneSuiteSearch(Store, Definition, o => o.UseProjector<SuiteProjectionTests.ArticleTitles>()),
                _ => services.AddLuceneSuiteSearch(Store, Definition, o => o.PageSize = 0),
            },
            app =>
            {
                if (mapped)
                {
                    app.MapLuceneSuiteSearch(ApiPath, Store);
                }
            }));

        Assert.Contains($"Lucene Suite search '{Store}' is invalid", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("store", true)]
    [InlineData(" ", true)]
    [InlineData("", true)]
    [InlineData("101", true)]
    [InlineData("100", false)]
    public async Task SecondName_ThatRepeatsTheFirstIgnoringCase_IsBlank_OrIsOverOneHundredCharacters_FailsNamingIt(string second, bool fails)
    {
        string name = second switch
        {
            "101" => new string('n', 101),
            "100" => new string('n', 100),
            _ => second,
        };
        var start = () => Start(services => services.AddLuceneSuiteSearch(Store, Definition).AddLuceneSuiteSearch(name, Definition));

        if (fails)
        {
            var error = await Assert.ThrowsAnyAsync<ArgumentException>(start);
            Assert.Contains(name.Trim().Length > 0 ? $"'{name}'" : "name", error.Message);
        }
        else
        {
            await using var host = await start();
        }
    }

    [Fact]
    public async Task Names_ListEveryDeclaredSearchOnce_TheTemplateProviderOffersThemSortedIgnoringCase_AndTheWidgetProviderOffersThePagesSearchFirst()
    {
        await using var host = await Start(services => services.AddLuceneSuiteSearch("wishlist", Definition).AddLuceneSuiteSearch(Store, Definition).AddLuceneSuiteSearch("articles", Definition));

        var names = host.App.Services.GetRequiredService<SuiteSearchPages>().Names;
        var options = await ActivatorUtilities.CreateInstance<LuceneSuiteSearchOptionsProvider>(host.App.Services).GetOptionItems();
        var widgetOptions = (await ActivatorUtilities.CreateInstance<LuceneSuiteWidgetSearchOptionsProvider>(host.App.Services).GetOptionItems()).ToList();

        Assert.Equal(new[] { Store, "articles", "wishlist" }, names.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "articles", Store, "wishlist" }, options.Select(option => option.Value));
        Assert.All(options, option => Assert.Equal(option.Value, option.Text));
        Assert.Equal(("", $"{{${WidgetSearch.PageSearchKey}$}}"), (widgetOptions[0].Value, widgetOptions[0].Text));
        Assert.Equal(options.Select(option => (option.Value, option.Text)), widgetOptions.Skip(1).Select(option => (option.Value, option.Text)));
    }

    [Fact]
    public async Task MappedByName_AnswersAsTheInlineEndpoint_AndRecordsTheDeclaredNameWhateverTheRouteName()
    {
        await using var host = await Start(services => services.AddLuceneSuiteSearch(Store, Definition, o => o.PageSize = 2), app =>
        {
            app.MapLuceneSuiteSearch("/api/inline", Definition, o => o.PageSize = 2);
            app.MapLuceneSuiteSearch(ApiPath, Store).WithName("Other");
        });

        string inline = await host.Client.GetStringAsync("/api/inline?price=..1000&sort=price&page=2");
        string declared = await host.Client.GetStringAsync(ApiPath + "?price=..1000&sort=price&page=2");

        Assert.Equal(WithoutSearchId(inline), WithoutSearchId(declared));
        Assert.Equal(["/api/inline", Store], host.Drain().Select(recorded => recorded.Endpoint));
    }

    [Fact]
    public async Task MappingAnUndeclaredName_ThrowsWhenMapped_NamingIt()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(services => services.AddLuceneSuiteSearch(Store, Definition), app => app.MapLuceneSuiteSearch(ApiPath, "Stroe")));

        Assert.Contains("'Stroe'", error.Message);
    }

    [Fact]
    public async Task AskingForAnUndeclaredName_ThrowsNamingIt()
    {
        await using var host = await StartPage();

        var pages = host.App.Services.GetRequiredService<SuiteSearchPages>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pages.GetAsync(new DefaultHttpContext { RequestServices = host.App.Services }, "Stroe"));

        Assert.Contains("'Stroe'", error.Message);
    }

    [Fact]
    public async Task SeveralComponentsOnOnePage_ShareOneSearch_AndRecordOneRow()
    {
        await using var host = await StartPage();

        var page = await GetPage(host, "?q=chisel");

        Assert.True(page.Shared);
        var recorded = Assert.Single(host.Drain());
        Assert.Equal((page.SearchId, page.Sequence, Store), (recorded.SearchId, recorded.Sequence, recorded.Endpoint));
    }

    [Fact]
    public async Task PageHits_CarrySafeLinks_AndAResultReferenceOnlyOnSameSiteLinks()
    {
        await using var host = await StartPage();

        var page = await GetPage(host, "?price=..1000&sort=price");

        Assert.Equal(("Ok", 1, 1), (page.Status, page.Page, page.TotalPages));
        Guid searchId = page.SearchId!.Value;
        Assert.Equal([1, 2, 3], page.Hits.Select(hit => hit.Position));
        Assert.Equal(["Mallet", "Carving gouge", "Oak chisel"], page.Hits.Select(hit => hit.Title));
        Assert.Equal([null, "https://external.example/gouge", "/tools/oak-chisel"], page.Hits.Select(hit => hit.Url));
        Assert.Equal([null, "https://external.example/gouge", $"/tools/oak-chisel?sr={searchId:N}.1.3"], page.Hits.Select(hit => hit.Href));
        Assert.Equal([false, false, true], page.Hits.Select(hit => hit.Tracked));
        Assert.Equal([Products[1].ItemGuid, Products[2].ItemGuid, Products[0].ItemGuid], page.Hits.Select(hit => hit.ItemGuid));
    }

    [Theory]
    [InlineData("?q=chisel&utm_source=x&colour=red&f.Brand=Hart&sr=anything", "Ok")]
    [InlineData("?q=chisel&sid=zqx&seq=zqx&dym=zqx&submit=zqx", "Ok")]
    [InlineData("?q=chisel&page=zqx", "Invalid")]
    [InlineData("?q=chisel&price=zqx", "Invalid")]
    public async Task Page_IgnoresKeysItDoesNotOwn_AndShowsRejectedValuesAsInvalid_WithStatus200(string query, string status)
    {
        await using var host = await StartPage();

        var response = await host.Client.GetAsync(PagePath + query);
        var page = await response.Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(status, page!.Status);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Preview_IsNeverRecorded_AndItsLinksCarryNoReference()
    {
        await using var host = await StartPage();
        using var request = new HttpRequestMessage(HttpMethod.Get, PagePath + "?q=chisel");
        request.Headers.Add(HeaderPreview.Header, "preview");

        var page = await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web);

        Assert.Equal("Ok", page!.Status);
        Assert.Empty(host.Drain());
        Assert.Equal((null, null), (page.SearchId, page.Sequence));
        Assert.All(page.Hits, hit => Assert.False(hit.Tracked));
        Assert.Equal("/tools/oak-chisel", Assert.Single(page.Hits).Href);
    }

    [Fact]
    public async Task CrossSiteLinkWithSid_StartsANewSearch_InsteadOfContinuingIt()
    {
        await using var host = await StartPage();
        var forged = Guid.NewGuid();
        using var request = new HttpRequestMessage(HttpMethod.Get, PagePath + $"?q=chisel&sid={forged:N}&seq=4");
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var page = await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web);

        var recorded = Assert.Single(host.Drain());
        Assert.NotEqual(forged, recorded.SearchId);
        Assert.Equal((recorded.SearchId, 1, true), (page!.SearchId!.Value, recorded.Sequence, recorded.IsSubmit));
    }

    [Fact]
    public async Task FailingSearch_RendersUnavailable()
    {
        await using var host = await StartPage(o => o.UseSearch<ThrowingSearch>());

        var response = await host.Client.GetAsync(PagePath + "?q=chisel");
        var page = await response.Content.ReadFromJsonAsync<PageView>(JsonSerializerOptions.Web);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Unavailable", 0), (page!.Status, page.Hits.Count));
    }

    [Fact]
    public async Task Projectors_GetTheDeclaredName_OnThePageAndTheMappedEndpoint_AndThePageKeepsTheirObjects()
    {
        var log = new SuiteProjectionTests.ProjectorLog();
        await using var host = await Start(
            services => services.AddSingleton(log).AddLuceneSuiteSearch(Store, Definition, o => o.UseProjector<SuiteProjectionTests.ProductCards>()),
            app =>
            {
                MapPage(app);
                app.MapLuceneSuiteSearch(ApiPath, Store).WithName("Other");
            });

        var page = await GetPage(host, "?q=chisel");
        await host.Client.GetStringAsync(ApiPath + "?q=chisel");

        Assert.Equal([Store, Store], log.Contexts.Select(context => context.EndpointName));
        Assert.Equal(nameof(SuiteProjectionTests.ProductCard), Assert.Single(page.Hits).DataType);
    }

    [Fact]
    public async Task ReloadingAPage_RecordsNoSecondSubmit_AndAReusedSequenceForAnotherSearchIsRenumbered()
    {
        await using var host = await StartPage();
        var first = await GetPage(host, "?q=chisel");
        string next = $"&sid={first.SearchId:N}&seq=2&submit=1";

        await GetPage(host, "?q=gouge" + next);
        await GetPage(host, "?q=gouge" + next);
        var renumbered = await GetPage(host, "?q=mallet" + next);

        Assert.Equal([(1, true), (2, true), (2, false), (3, true)], host.Drain().Select(recorded => (recorded.Sequence, recorded.IsSubmit)));
        Assert.Equal(3, renumbered.Sequence);
    }

    /// <summary>Starts a host over <see cref="Products"/> with the test's declarations and mappings.</summary>
    private static Task<Host> Start(Action<IServiceCollection> services, Action<WebApplication>? map = null) =>
        Host.Start(map: map ?? (_ => { }), index: Index, searcher: Searcher, services: services);

    /// <summary>Starts a host that declares <see cref="Store"/> and renders it at <see cref="PagePath"/>.</summary>
    private static Task<Host> StartPage(Action<SuiteSearchEndpointOptions>? configure = null) =>
        Start(services => services.AddLuceneSuiteSearch(Store, Definition, configure), MapPage);

    /// <summary>Maps <see cref="PagePath"/>: a page whose search box, hits and own component each ask for <see cref="Store"/>, answered as JSON for the test.</summary>
    private static void MapPage(WebApplication app) => app.MapGet(PagePath, async (HttpContext context) =>
    {
        var pages = context.RequestServices.GetRequiredService<SuiteSearchPages>();
        var page = await pages.GetAsync(context, Store);
        bool shared = ReferenceEquals(page, await pages.GetAsync(context, "STORE")) && ReferenceEquals(page, await pages.GetAsync(context, Store));
        return Results.Json(new PageView(page.Status.ToString(), page.Query, page.Page, page.TotalPages, page.SearchId, page.Sequence, shared,
            [.. page.Hits.Select(hit => new HitView(hit.ItemGuid, hit.Position, hit.Href, hit.Tracked, hit.Title, hit.Url, hit.Data.GetType().Name))]));
    });

    /// <summary>The page at <see cref="PagePath"/> with <paramref name="query"/>.</summary>
    private static async Task<PageView> GetPage(Host host, string query) =>
        (await host.Client.GetFromJsonAsync<PageView>(PagePath + query, JsonSerializerOptions.Web))!;

    /// <summary>An envelope with its search ID, in both formats, replaced, so two searches' envelopes compare equal.</summary>
    private static string WithoutSearchId(string body)
    {
        Guid id = JsonDocument.Parse(body).RootElement.GetProperty("searchId").GetGuid();
        return body.Replace(id.ToString("D"), "SID").Replace(id.ToString("N"), "SID");
    }

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(string Status, string Query, int Page, int TotalPages, Guid? SearchId, int? Sequence, bool Shared, List<HitView> Hits);

    /// <summary>A hit as the test page writes it; <paramref name="DataType"/> is the projected object's type name.</summary>
    private sealed record HitView(Guid? ItemGuid, int Position, string? Href, bool Tracked, string? Title, string? Url, string DataType);

    /// <summary>A per-search service whose hook fails.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class ThrowingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => throw new InvalidOperationException("member lookup failed");
    }
}
