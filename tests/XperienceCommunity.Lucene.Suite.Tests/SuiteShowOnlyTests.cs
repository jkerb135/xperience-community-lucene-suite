using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using static XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Show-only restrictions: fixed values a search's results must hold, which visitors never see or change.</summary>
public sealed class SuiteShowOnlyTests
{
    private const string Index = "show-only-test";
    private const string Store = "Journal";
    private const string ApiPath = "/api/journal";
    private const string PagePath = "/journal";

    // "oak" finds the product "Oak chisel" and the article "Oak chisel care"; a journal search shows the article only.
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Url = "/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Url = "/tools/mallet" },
    ];

    private static readonly ProductDocument Article = new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel care", Brand = "Hart", Url = "/journal/care" };

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(
        [.. Products.Select(product => (product, ProductType)), (Article, ArticleType)]);

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b.Filter<TermFilter>("maker", d => d.Brand));

    [Fact]
    public async Task EveryRequestOfTheSearch_ShowsOnlyMatchingDocuments_AndNoRequestValueReachesOrRemovesTheRestriction()
    {
        await using var host = await Start();

        string body = await host.Client.GetStringAsync(ApiPath + "?q=oak");
        var bypass = await host.Client.GetAsync(ApiPath + $"?q=oak&{BaseDocumentProperties.CONTENT_TYPE_NAME}={ProductType}");
        var page = await host.Client.GetFromJsonAsync<PageView>(PagePath + $"?q=oak&{BaseDocumentProperties.CONTENT_TYPE_NAME}={ProductType}", JsonSerializerOptions.Web);

        using var json = JsonDocument.Parse(body);
        Assert.Equal(1, json.RootElement.GetProperty("totalHits").GetInt32());
        Assert.Equal(["maker"], json.RootElement.GetProperty("filters").EnumerateArray().Select(filter => filter.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, bypass.StatusCode);

        Assert.Equal(("Ok", 1), (page!.Status, page.TotalHits));
        Assert.Equal(["Oak chisel care"], page.Titles);
        Assert.Equal(["maker"], page.Filters);
        Assert.Empty(page.State);

        // The restriction never reaches the visitor: not in the envelope, the page's data block or its links.
        Assert.All([body, page.PageData, page.Link], text => Assert.DoesNotContain(BaseDocumentProperties.CONTENT_TYPE_NAME, text));
        Assert.DoesNotContain(ArticleType, page.PageData.Replace($"\"type\":\"{ArticleType}\"", string.Empty));
    }

    [Fact]
    public async Task TheRestriction_IsNotAFilter_ForTheRecordedCountOrTheNothingToSearchDecision()
    {
        await using var host = await Start();

        using var empty = JsonDocument.Parse(await host.Client.GetStringAsync(ApiPath));
        await host.Client.GetStringAsync(ApiPath + "?q=oak");

        Assert.Equal("notSearched", empty.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, Assert.Single(host.Drain()).FacetFilterCount);
    }

    [Fact]
    public async Task ATypeAheadEndpoint_AppliesTheRestriction()
    {
        await using var host = await Host.Start(index: Index, searcher: Searcher, map: app =>
        {
            app.MapLuceneSuiteSearch("/api/all", Definition, o => o.UseTypeAhead());
            app.MapLuceneSuiteSearch("/api/journal-ahead", Definition, o => o.UseTypeAhead().ShowOnly(BaseDocumentProperties.CONTENT_TYPE_NAME, ArticleType));
        });

        Assert.Equal(2, await TotalHits(host, "/api/all?q=oa"));
        Assert.Equal(1, await TotalHits(host, "/api/journal-ahead?q=oa"));
    }

    public static TheoryData<string, string> InvalidRestrictions => new()
    {
        { nameof(ProductDocument.Title), "'Title' is not a Keyword string field" },
        { nameof(ProductDocument.Price), "'Price' is not a Keyword string field" },
        { nameof(ProductDocument.InStock), "'InStock' is not a Keyword string field" },
        { "Colour", "'Colour' is not a Keyword string field" },
        { "no values", "needs 1 to 20 values" },
        { "21 values", "needs 1 to 20 values" },
        { "long value", "longer than 256 characters" },
        { "empty value", "has an empty value" },
        { "twice", "'Brand' is given twice" },
        { "six fields", "at most 5 fields" },
    };

    [Theory]
    [MemberData(nameof(InvalidRestrictions))]
    public async Task MappingAnInvalidRestriction_FailsAtStartup_NamingTheProblem(string problem, string expected)
    {
        Action<SuiteSearchEndpointOptions> configure = problem switch
        {
            "no values" => o => o.ShowOnly("Brand"),
            "21 values" => o => o.ShowOnly("Brand", [.. Enumerable.Range(0, 21).Select(i => $"b{i}")]),
            "long value" => o => o.ShowOnly("Brand", new string('b', 257)),
            "empty value" => o => o.ShowOnly("Brand", ""),
            "twice" => o => o.ShowOnly("Brand", "Hart").ShowOnly("Brand", "Crown"),
            "six fields" => o => o.ShowOnly("Brand", "Hart").ShowOnly("Projects", "a").ShowOnly(BaseDocumentProperties.CONTENT_TYPE_NAME, "a")
                .ShowOnly("Brand", "b").ShowOnly("Projects", "b").ShowOnly(BaseDocumentProperties.CONTENT_TYPE_NAME, "b"),
            _ => o => o.ShowOnly(problem, "x"),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Host.Start(index: Index, searcher: Searcher, map: app => app.MapLuceneSuiteSearch("/bad", Definition, configure)));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task KeywordStringFields_AndContentTypeName_CanRestrict()
    {
        await using var host = await Host.Start(index: Index, searcher: Searcher, map: app => app.MapLuceneSuiteSearch("/api/ok", Definition, o => o
            .ShowOnly("Brand", "Hart", new string('h', 256)).ShowOnly("Projects", "Workbench").ShowOnly(BaseDocumentProperties.CONTENT_TYPE_NAME, ProductType)));

        Assert.Equal(0, await TotalHits(host, "/api/ok?q=oak"));
    }

    // Tools: Hart, Hart, Crown; toys: Hart, Crown, Crown. Showing only tools, Hart is selected: the toys count in neither dimension value.
    [Fact]
    public void FacetCounts_IncludingTheSelectedDimensionsOtherValues_CountOnlyDocumentsInsideTheRestriction()
    {
        var (searcher, drillSideways, config) = FacetedIndex();
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        var request = new SuiteSearchRequest
        {
            IndexName = Index,
            Facets = new Dictionary<string, IReadOnlyList<string>> { ["Brand"] = ["Hart"] },
            ShowOnly = new TermQuery(new Term("Kind", "tools")),
        };

        var response = new SearchExecutor(new DefaultSearchQueryFactory(Options.Create(options)), EffectiveIndexSettings.Defaults(options, Index))
            .Search(request, Analyzer, searcher, drillSideways, config);

        Assert.Equal(2, response.TotalHits);
        Assert.Equal([("Hart", 2), ("Crown", 1)], response.Facets.Single(facet => facet.Dimension == "Brand").Values.Select(value => (value.Label, value.Count)));
    }

    /// <summary>Starts a host that declares <see cref="Store"/> as a journal search, maps it at <see cref="ApiPath"/> and renders it at <see cref="PagePath"/>.</summary>
    private static Task<Host> Start() =>
        Host.Start(index: Index, searcher: Searcher,
            services: services => services.AddLuceneSuiteSearch(Store, Definition, o => o.ShowOnly(BaseDocumentProperties.CONTENT_TYPE_NAME, ArticleType)),
            map: app =>
            {
                app.MapLuceneSuiteSearch(ApiPath, Store);
                app.MapGet(PagePath, async (HttpContext context) =>
                {
                    var page = await context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, Store);
                    return Results.Json(new PageView(page.Status.ToString(), page.TotalHits, [.. page.Hits.Select(hit => hit.Title)], [.. page.Filters.Select(filter => filter.Name)],
                        page.State, page.PageData(false), page.LinkToPage(1)), JsonSerializerOptions.Web);
                });
            });

    /// <summary>The total of an endpoint's answer.</summary>
    private static async Task<int> TotalHits(Host host, string url) =>
        JsonDocument.Parse(await host.Client.GetStringAsync(url)).RootElement.GetProperty("totalHits").GetInt32();

    /// <summary>Six documents with a Kind keyword and a Brand facet.</summary>
    private static (IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) FacetedIndex()
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomy = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, new StandardAnalyzer(LuceneVersion.LUCENE_48))))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomy))
        {
            foreach (var (kind, brand) in new[] { ("tools", "Hart"), ("tools", "Hart"), ("tools", "Crown"), ("toys", "Hart"), ("toys", "Crown"), ("toys", "Crown") })
            {
                writer.AddDocument(config.Build(taxonomyWriter, new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                    new TextField("Title", $"{brand} {kind}", Field.Store.YES),
                    new StringField("Kind", kind, Field.Store.YES),
                    new FacetField("Brand", brand),
                }));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return (searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomy)), config);
    }

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(string Status, int TotalHits, List<string?> Titles, List<string> Filters, IReadOnlyDictionary<string, IReadOnlyList<string>> State,
        string PageData, string Link);
}
