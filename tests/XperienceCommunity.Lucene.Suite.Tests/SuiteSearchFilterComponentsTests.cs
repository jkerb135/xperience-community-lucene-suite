using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Components;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using static XperienceCommunity.Lucene.Suite.Filters.SearchFilterCondition;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The filter components of a declared search and their shipped templates, rendered by MVC on an in-process host over a real in-memory index.</summary>
public sealed partial class SuiteSearchFilterComponentsTests
{
    private const string Index = "filter-components-test";
    private const string Page = "/test/filters";
    private const string EditHeader = "X-Test-Edit";
    private const string CultureHeader = "X-Test-Culture";

    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, InStock = true, Added = new DateTime(2026, 6, 30, 10, 0, 0, DateTimeKind.Utc), Url = "/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 10.5m, InStock = false, Added = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), Url = "/tools/mallet" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, InStock = true, Added = new DateTime(2026, 6, 29, 23, 0, 0, DateTimeKind.Utc), Url = "/tools/gouge" },
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    // topic and stock apply only with brand Crown; project applies to articles, which the results never hold, so it is never visible; maker (Term) has no template.
    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<BooleanFilter>("instock", d => d.InStock)
        .Filter<RangeFilter>("price", d => d.Price, new RangeFilterProperties { Min = 0.5m, Max = 1000m })
        .Filter<RangeFilter>("added", d => d.Added)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price), label: "Price: low to high"))
        .AppliesWhen(AnyOf("brand", "Crown"), crown => crown
            .Filter<FacetFilter>("topic", d => d.Projects)
            .Filter<RangeFilter>("stock", d => d.Stock))
        .ForContentTypes([SuiteDocumentWriterTests.ArticleType], articles => articles.Filter<FacetFilter>("project", d => d.Projects))
        .Label("brand", "Brand")
        .Label("instock", "In stock")
        .Label("price", "Price")
        .Label("added", "Added")
        .Label("sort", "Sort")
        .Label("topic", "Topic")
        .Label("stock", "Stock")
        .Label("project", "Project"));

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task Filters_RenderEachActiveVisibleFilterThroughItsTypesTemplate_InOneNav_AndATypeWithoutATemplateRendersNothing(string helper)
    {
        await using var host = await Start();

        string filters = Region(await Get(host, $"?q=chisel&sort=price&helper={helper}"), "filters");

        Assert.StartsWith("<nav class=\"lucene-suite-facets\" aria-label=\"Filters\">", filters);
        Assert.Equal(["Brand", "In stock"], Headings().Matches(filters).Select(match => match.Groups[1].Value));
        Assert.Equal(["Price", "Added"], Legends().Matches(filters).Select(match => match.Groups[1].Value));
        Assert.Contains("<select class=\"lucene-suite-sort__select\"", filters);
        Assert.DoesNotContain("maker", filters);
        Assert.DoesNotContain("<script", filters);
        Assert.DoesNotContain("style=", filters);
    }

    [Fact]
    public async Task SiteTemplate_AtTheTypesPath_WinsOverTheShippedOne()
    {
        await using var host = await Start(siteFirst: true);

        string filters = Region(await Get(host, "?q=chisel"), "filters");

        Assert.Contains("<p class=\"site-sort\">Sort</p>", filters);
        Assert.DoesNotContain("lucene-suite-sort__select", filters);
    }

    [Theory]
    [InlineData("?q=chisel", new[] { "Brand", "In stock" })]
    [InlineData("?q=chisel&brand=Crown", new[] { "Brand", "In stock" })]
    [InlineData("?q=chisel&brand=Hart", new[] { "Brand", "In stock" })]
    [InlineData("?q=bowls&brand=Crown", new[] { "Brand", "In stock", "Topic" })]
    [InlineData("?q=bowls", new[] { "Brand", "In stock" })]
    public async Task InactiveInvisibleAndOptionlessFilters_RenderNothing(string query, string[] headings)
    {
        await using var host = await Start();

        string filters = Region(await Get(host, query), "filters");

        Assert.Equal(headings, Headings().Matches(filters).Select(match => match.Groups[1].Value));
        Assert.Equal(query.Contains("brand=Crown", StringComparison.Ordinal), filters.Contains(">Stock</legend>", StringComparison.Ordinal));
        Assert.DoesNotContain("Project", filters);
    }

    [Fact]
    public async Task Sort_BeforeTheSearchRuns_RendersNothing_AndNeitherDoOptionLists()
    {
        await using var host = await Start();

        string filters = Region(await Get(host, ""), "filters");

        Assert.Empty(Headings().Matches(filters));
        Assert.DoesNotContain("lucene-suite-sort", filters);
        Assert.Contains("lucene-suite-range__form", filters);
    }

    [Fact]
    public async Task Facet_MarksSelectedValues_ShowsCounts_TogglesThem_AndClearsOnlyItself()
    {
        await using var host = await Start();

        string filters = Region(await Get(host, "?q=chisel&brand=Hart&brand=Gone&instock=true"), "filters");

        Guid searchId = Assert.Single(host.Drain()).SearchId;
        string next = $"sid={searchId:N}&amp;seq=2";
        Assert.Contains($"<a class=\"lucene-suite-facets__link lucene-suite-facets__link--selected\" href=\"?q=chisel&amp;brand=Gone&amp;instock=true&amp;{next}\" rel=\"nofollow\" aria-current=\"true\">", filters);
        Assert.Contains("<span class=\"lucene-suite-facets__label\">Hart</span>", filters);
        Assert.Contains("<span class=\"lucene-suite-facets__count\">(2)</span>", filters);
        Assert.Contains("<span class=\"lucene-suite-facets__label\">Gone</span>", filters);
        Assert.Contains("<span class=\"lucene-suite-facets__count\">(0)</span>", filters);
        Assert.Equal(3, Regex.Count(filters, "<span class=\"lucene-suite-facets__state\">selected</span>"));
        Assert.Contains($"<a class=\"lucene-suite-facets__link\" href=\"?q=chisel&amp;brand=Hart&amp;brand=Gone&amp;brand=Crown&amp;instock=true&amp;{next}\" rel=\"nofollow\">", filters);
        Assert.Contains($"<a class=\"lucene-suite-facets__clear\" href=\"?q=chisel&amp;instock=true&amp;{next}\" rel=\"nofollow\">Clear Brand</a>", filters);
        Assert.Contains($"<a class=\"lucene-suite-facets__clear\" href=\"?q=chisel&amp;brand=Hart&amp;brand=Gone&amp;{next}\" rel=\"nofollow\">Clear In stock</a>", filters);
        Assert.Contains($"href=\"?q=chisel&amp;brand=Hart&amp;brand=Gone&amp;{next}\" rel=\"nofollow\" aria-current=\"true\">", filters);
    }

    [Fact]
    public async Task RangeForm_CarriesTheSearch_AndSubmittingItNarrowsTheSearchContinued()
    {
        await using var host = await Start();

        string form = Form(Region(await Get(host, "?q=chisel&instock=true&price=1..200"), "filters"), "price");
        var first = Assert.Single(host.Drain());

        Assert.Contains("<legend class=\"lucene-suite-range__legend\">Price</legend>", form);
        Assert.Matches("<label class=\"lucene-suite-range__label\" for=\"(lucene-suite-price-\\d+)-min\">From</label>\\s*<input class=\"lucene-suite-range__input\" id=\"\\1-min\" type=\"number\" name=\"price.min\" value=\"1\" min=\"0.5\" max=\"1000\" step=\"any\" inputmode=\"decimal\" />", form);
        Assert.Contains("name=\"price.max\" value=\"200\"", form);
        Assert.Contains("<button class=\"lucene-suite-range__submit\" type=\"submit\" aria-label=\"Apply Price\">Apply</button>", form);
        Assert.Equal(["q=chisel", "instock=true", $"sid={first.SearchId:N}", "seq=2"], Hidden(form));

        string hits = Region(await Get(host, "?" + string.Join('&', Hidden(form)) + "&price.min=50&price.max=&helper=html"), "hits");

        var second = Assert.Single(host.Drain());
        Assert.Equal((first.SearchId, 2, false), (second.SearchId, second.Sequence, second.IsSubmit));
        Assert.Contains("Oak chisel", hits);
    }

    [Fact]
    public async Task SortForm_ListsRelevanceFirst_SelectsTheCurrentOrder_AndSubmittingRelevanceContinuesTheSearch()
    {
        await using var host = await Start();

        string form = Form(Region(await Get(host, "?q=chisel&sort=price"), "filters"), "sort");
        var first = Assert.Single(host.Drain());

        Assert.Matches("<label class=\"lucene-suite-sort__label\" for=\"(lucene-suite-sort-\\d+)\">Sort</label>\\s*<select class=\"lucene-suite-sort__select\" id=\"\\1\" name=\"sort\">\\s*<option value=\"\">Relevance</option>\\s*<option value=\"price\" selected=\"selected\">Price: low to high</option>", form);
        Assert.Contains("<button class=\"lucene-suite-sort__submit\" type=\"submit\" aria-label=\"Apply Sort\">Apply</button>", form);
        Assert.Equal(["q=chisel", $"sid={first.SearchId:N}", "seq=2"], Hidden(form));

        string own = await Get(host, "?" + string.Join('&', Hidden(form)) + "&sort=");

        var second = Assert.Single(host.Drain());
        Assert.Equal((first.SearchId, 2), (second.SearchId, second.Sequence));
        Assert.Contains("<p class=\"own\">Ok</p>", own);
        Assert.Contains("<option value=\"\" selected=\"selected\">Relevance</option>", Region(own, "filters"));
    }

    [Fact]
    public async Task FiltersHitsAndOwnComponents_RecordOneSearch_AndAnUndeclaredFilterThrowsNamingIt()
    {
        await using var host = await Start();

        string html = await Get(host, "?q=chisel&single=price,colour");

        Assert.Single(host.Drain());
        Assert.Contains("<p class=\"error\">The Lucene Suite search &#x27;Store&#x27; declares no filter named &#x27;colour&#x27;.</p>", Region(html, "single"));
    }

    [Fact]
    public async Task ClearAll_AppearsOnlyWithAFilterApplied_AndKeepsTheQuery()
    {
        await using var host = await Start();

        string without = Region(await Get(host, "?q=chisel"), "filters");
        string with = Region(await Get(host, "?q=chisel&instock=true"), "filters");

        var recorded = host.Drain()[1];
        Assert.DoesNotContain("Clear all filters", without);
        Assert.Contains($"<a class=\"lucene-suite-facets__clear-all\" href=\"?q=chisel&amp;sid={recorded.SearchId:N}&amp;seq=2\" rel=\"nofollow\">Clear all filters</a>", with);
    }

    [Fact]
    public async Task EditMode_RendersThePlaceholder_AndNoLinks()
    {
        await using var host = await Start();

        string html = await Get(host, "?q=chisel&instock=true&single=price", edit: true);

        foreach (string region in new[] { Region(html, "filters"), Region(html, "single") })
        {
            Assert.Equal("<p class=\"lucene-suite-facets__placeholder\">Filters appear here when a visitor searches.</p>", region);
        }
    }

    [Fact]
    public async Task Ids_AreUniqueOnThePage_WhenTheSameFiltersRenderTwice_AndEveryLabelPointsAtOne()
    {
        await using var host = await Start();

        string html = await Get(host, "?q=chisel&single=price,sort,added");

        var ids = Ids().Matches(html).Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(10, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(LabelTargets().Matches(html), match => Assert.Contains(match.Groups[1].Value, ids));
    }

    [Fact]
    public async Task RangeForm_UnderAnotherCulture_WritesInvariantNumbersAndIsoDates_AndResubmitsTheSameSearch()
    {
        await using var host = await Start();

        string filters = Region(await Get(host, "?q=chisel&price=10.5..200&added=2026-01-01..2026-06-30", culture: "de-DE"), "filters");

        string price = Form(filters, "price");
        string added = Form(filters, "added");
        Assert.Contains("name=\"price.min\" value=\"10.5\" min=\"0.5\"", price);
        Assert.Contains("type=\"date\" name=\"added.min\" value=\"2026-01-01\"", added);
        Assert.Contains("type=\"date\" name=\"added.max\" value=\"2026-06-30\"", added);

        string again = Region(await Get(host, "?" + string.Join('&', Hidden(price)) + "&price.min=10.5&price.max=200", culture: "de-DE"), "filters");

        Assert.Contains("name=\"price.min\" value=\"10.5\"", Form(again, "price"));
        Assert.Contains("type=\"date\" name=\"added.max\" value=\"2026-06-30\"", Form(again, "added"));
    }

    [Fact]
    public async Task InvalidPage_KeepsTheRangeFormEmptyWithItsBounds_AndRendersNoOptionLists()
    {
        await using var host = await Start();

        string filters = Region(await Get(host, "?q=chisel&price=1..200&added=abc&instock=true"), "filters");

        string price = Form(filters, "price");
        Assert.Contains("name=\"price.min\" min=\"0.5\" max=\"1000\"", price);
        Assert.Contains("name=\"price.max\" min=\"0.5\" max=\"1000\"", price);
        Assert.Empty(Headings().Matches(filters));
        Assert.DoesNotContain("lucene-suite-sort", filters);
    }

    [Theory]
    [InlineData(false, "<form class=\"lucene-suite-sort\" method=\"get\">")]
    [InlineData(true, "<form class=\"lucene-suite-sort\" method=\"get\" data-lucene-suite-submit-on-change>")]
    public async Task SortForm_AsksToSubmitOnChange_OnlyWhenConfigured(bool submitsOnChange, string start)
    {
        await using var host = await Start(widgets: o => o.SortSubmitsOnChange = submitsOnChange);

        string form = Form(Region(await Get(host, "?q=chisel&sort=price"), "filters"), "sort");

        Assert.StartsWith(start, form);
        Assert.Contains("<button class=\"lucene-suite-sort__submit\" type=\"submit\" aria-label=\"Apply Sort\">Apply</button>", form);
    }

    // Bug: facet values, which are indexed data, get translated like declared labels, or a Boolean filter's option keeps the English heading.
    [Fact]
    public async Task Facet_ValuesStayAsIndexed_WhileHeadingsAndTheBooleanOption_ComeFromTheSiteStrings()
    {
        var site = new LocalizationTests.DictionaryLocalizer(new() { ["de-DE"] = new() { ["Brand"] = "Marke", ["In stock"] = "Auf Lager", ["Hart"] = "Hart (de)" } });
        await using var host = await Start(services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string filters = Region(await Get(host, "?q=chisel", culture: "de-DE"), "filters");

        Assert.Equal(["Marke", "Auf Lager"], Headings().Matches(filters).Select(match => match.Groups[1].Value));
        Assert.Contains("<span class=\"lucene-suite-facets__label\">Hart</span>", filters);
        Assert.Contains("<span class=\"lucene-suite-facets__label\">Auf Lager</span>", filters);
    }

    /// <summary>Starts a host that declares "Store" over <see cref="Products"/>, with MVC, the events endpoint and the test page's culture and edit-mode switches.</summary>
    /// <param name="siteFirst">Whether the test assembly's views come before the package's, as an application's own views do.</param>
    /// <param name="widgets">Sets the widgets options.</param>
    /// <param name="services">Adds the test's services after the host's own, so it can replace them.</param>
    private static Task<Host> Start(bool siteFirst = false, Action<SuiteWidgetsOptions>? widgets = null, Action<IServiceCollection>? services = null) => Host.Start(
        configure: widgets,
        index: Index,
        searcher: Searcher,
        map: app =>
        {
            // The page renders under the culture the test asks for, as a site with request localization would.
            app.Use(async (context, next) =>
            {
                if (context.Request.Headers[CultureHeader].ToString() is { Length: > 0 } culture)
                {
                    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                }

                await next();
            });
            app.MapControllers();
            app.MapLuceneSuiteEvents();
        },
        services: collection =>
        {
            collection.AddSingleton<ISuitePreviewState>(new EditModePreview())
                .AddSingleton<ISuiteEditorStrings>(new EnglishEditorStrings())
                .AddSingleton<IFileVersionProvider>(new NoFileVersion())
                .AddLuceneSuiteSearch("Store", Definition, o => o.UseSearch<FacetingSearch>());
            var mvc = collection.AddControllersWithViews();
            var package = typeof(LuceneSuiteFilterModel).Assembly;
            var site = typeof(SuiteSearchFilterComponentsTests).Assembly;
            foreach (var part in siteFirst ? new[] { site, package } : [package, site])
            {
                mvc.AddApplicationPart(part);
            }

            services?.Invoke(collection);
        });

    /// <summary>The test page with <paramref name="query"/>, optionally in Page Builder edit mode or under a culture.</summary>
    private static async Task<string> Get(Host host, string query, bool edit = false, string? culture = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Page + query);
        if (edit)
        {
            request.Headers.Add(EditHeader, "edit");
        }

        if (culture is not null)
        {
            request.Headers.Add(CultureHeader, culture);
        }

        var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>The text between <c>&lt;!--name--&gt;</c> and <c>&lt;!--/name--&gt;</c>, trimmed.</summary>
    private static string Region(string html, string name)
    {
        int start = html.IndexOf($"<!--{name}-->", StringComparison.Ordinal) + name.Length + 7;
        return html[start..html.IndexOf($"<!--/{name}-->", StringComparison.Ordinal)].Trim();
    }

    /// <summary>The first form in <paramref name="html"/> that holds an input or select for filter <paramref name="name"/>.</summary>
    private static string Form(string html, string name) =>
        Forms().Matches(html).Select(match => match.Value).First(form => form.Contains($"name=\"{name}.min\"", StringComparison.Ordinal)
            || form.Contains($"<select class=\"lucene-suite-sort__select\" id=\"lucene-suite-{name}-", StringComparison.Ordinal));

    /// <summary>The hidden fields of a form as <c>name=value</c>, HTML-decoded and URL-encoded again for a query string.</summary>
    private static List<string> Hidden(string form) =>
        [.. HiddenFields().Matches(form).Select(match => $"{Uri.EscapeDataString(WebUtility.HtmlDecode(match.Groups[1].Value))}={Uri.EscapeDataString(WebUtility.HtmlDecode(match.Groups[2].Value))}")];

    [GeneratedRegex("<h2 class=\"lucene-suite-facets__title\">([^<]*)</h2>")]
    private static partial Regex Headings();

    [GeneratedRegex("<legend class=\"lucene-suite-range__legend\">([^<]*)</legend>")]
    private static partial Regex Legends();

    [GeneratedRegex("<form[^>]*>.*?</form>", RegexOptions.Singleline)]
    private static partial Regex Forms();

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]*)\" value=\"([^\"]*)\" />")]
    private static partial Regex HiddenFields();

    [GeneratedRegex(" id=\"([^\"]+)\"")]
    private static partial Regex Ids();

    [GeneratedRegex(" for=\"([^\"]+)\"")]
    private static partial Regex LabelTargets();

    /// <summary>Kentico's preview state for the tests: the edit header is Page Builder edit mode, which is also a preview.</summary>
    private sealed class EditModePreview : ISuitePreviewState
    {
        public SuitePreview Get(HttpContext context) => context.Request.Headers.ContainsKey(EditHeader) ? new(true, true) : new(false, false);
    }

    /// <summary>
    /// A per-search service in place of an index with a facets configuration: the facet selections are taken out before the (facet-less) Lucene
    /// call, and the response reports brand counts, Projects counts for the text "bowls", and the content types found (products only).
    /// </summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class FacetingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
            request with { Facets = new Dictionary<string, IReadOnlyList<string>>() };

        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) => response with
        {
            Facets =
            [
                new SuiteFacet("Brand", [new SuiteFacetValue("Hart", 2), new SuiteFacetValue("Crown", 1)]),
                new SuiteFacet("ContentTypeName", [new SuiteFacetValue(SuiteDocumentWriterTests.ProductType, 3)]),
                .. request.Query == "bowls" ? [new SuiteFacet("Projects", [new SuiteFacetValue("Bowls", 2)])] : Array.Empty<SuiteFacet>(),
            ],
        };
    }

    /// <summary>Leaves asset URLs unversioned, so they do not depend on the files on disk.</summary>
    private sealed class NoFileVersion : IFileVersionProvider
    {
        public string AddFileVersionToPath(PathString requestPathBase, string path) => path;
    }
}

/// <summary>Renders the declared search's filter components for <see cref="SuiteSearchFilterComponentsTests"/>.</summary>
public sealed class SearchFiltersTestController : Controller
{
    [HttpGet("/test/filters")]
    public IActionResult Filters() => View("~/Views/SearchFilters.cshtml");
}
