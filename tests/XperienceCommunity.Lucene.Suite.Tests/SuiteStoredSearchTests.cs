using System.Net.Http.Json;
using System.Text.Json;

using CMS.Helpers;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Searches stored in the admin, served by pages and widgets next to code searches, over a real in-memory index; only the database read is replaced.</summary>
public sealed class SuiteStoredSearchTests
{
    private const string Index = "stored-test";
    private const string Store = "Store";
    private const string Journal = "Journal";

    /// <summary>Hart only, 1 per page, the brand as title, a labeled list filter, a range and a newest-first-like sort on price.</summary>
    private const string JournalJson = """
        {"v":1,"pageSize":1,"hits":{"title":"Brand"},"showOnly":[{"field":"Brand","values":["Hart"]}],
         "filters":[{"key":"maker","field":"Brand","kind":"values","label":"Maker"},{"key":"price","field":"Price","kind":"range"}],
         "sorts":[{"key":"priciest","field":"Price","direction":"descending","label":"Priciest"}]}
        """;

    // Hart: Oak chisel (129.99, site link) and Mallet (20, unsafe link); Crown: Carving gouge (75).
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, Url = "~/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, Url = "//evil.example/mallet" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, Url = "https://external.example/gouge" },
    ];

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    private static readonly SuiteSearchDefinition<ProductDocument> CodeDefinition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b.Filter<TermFilter>("maker", d => d.Brand));

    // Bug: admin searches don't reach pages, widgets or Search reports, or lose their stored settings on the way.
    [Fact]
    public async Task StoredSearch_IsListedAndServedByName_WithItsStoredSettings_AndRecordedUnderItsName()
    {
        await using var host = await Start(() => [Row(1, Journal, JournalJson)]);

        var page = await GetPage(host, "journal", "?price=..1000&sort=priciest");

        Assert.Contains(Journal, host.App.Services.GetRequiredService<SuiteSearchPages>().Names);
        Assert.Equal(("Ok", 1, 2), (page.Status, page.PageSize, page.TotalHits));
        Assert.Equal(["Hart"], page.Titles);
        Assert.Equal(["/tools/oak-chisel"], page.Urls);
        Assert.Equal(["maker:Maker", "price:Price", "sort:Sort by"], page.Filters);
        Assert.Equal(Journal, Assert.Single(host.Drain()).Endpoint);
    }

    // Bug: an admin silently replaces a developer's search, or the clash floods the log on every request.
    [Fact]
    public async Task CodeSearch_WinsOverAStoredSearchOfTheSameNameIgnoringCase_WhichIsLoggedOncePerLoad()
    {
        var logger = new RecordingLogger<SuiteStoredSearches>();
        await using var host = await Start(() => [Row(1, "store", JournalJson)], services => services.AddLuceneSuiteSearch(Store, CodeDefinition), new KeepingCache(), logger);

        var page = await GetPage(host, "store", "?q=gouge");
        await GetPage(host, "STORE", "?q=gouge");

        // The stored search shows Hart only; the code search finds the Crown gouge.
        Assert.Equal(1, page.TotalHits);
        Assert.Equal([Store], host.App.Services.GetRequiredService<SuiteSearchPages>().Names);
        var warning = Assert.Single(logger.Entries);
        Assert.Contains("store", warning.Message);
        Assert.Contains("shadowed", warning.Message);
    }

    public static TheoryData<string, string, bool, string> Unservable => new()
    {
        { "{", Index, true, "definition" },
        { """{"v":1}""", "gone", true, "indexName" },
        { """{"v":1,"showOnly":[{"field":"Gone","values":["SECRET-VALUE"]}]}""", Index, true, "showOnly[0]" },
        { """{"v":1,"showOnly":[{"field":"ContentTypeName","values":["SECRET-VALUE"]}]}""", Index, false, "showOnly" },
        { """{"v":1,"colour":"SECRET-VALUE"}""", Index, true, "colour" },
        { """{"v":2,"showOnly":[{"field":"Brand","values":["SECRET-VALUE"]}]}""", Index, true, "v" },
        { """{"v":1,"hits":{"title":"Body"}}""", Index, true, "hits.title" },
        // A CI/CD restore of a result field its developer no longer marks for display.
        { """{"v":1,"hits":{"summary":"Projects"}}""", Index, true, "hits.summary" },
    };

    // Bug: one bad row breaks every search page, a CI/CD restore serves a scoped search unscoped, or the log leaks stored values.
    [Theory]
    [MemberData(nameof(Unservable))]
    public async Task UnservableStoredSearch_IsSkippedAndLoggedByPath_WhileOtherSearchesStillWork(string json, string index, bool registered, string path)
    {
        var logger = new RecordingLogger<SuiteStoredSearches>();
        await using var host = await Start(() => [Row(1, "Broken", json, index), Row(2, "Good", """{"v":1}""")], cache: new KeepingCache(), logger: logger, registered: registered);
        var pages = host.App.Services.GetRequiredService<SuiteSearchPages>();

        Assert.Equal(["Good"], pages.Names);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pages.GetAsync(new DefaultHttpContext { RequestServices = host.App.Services }, "Broken"));
        var good = await GetPage(host, "Good", "?q=chisel");
        Assert.Equal(("Ok", 1), (good.Status, good.TotalHits));
        string message = Assert.Single(logger.Entries).Message;
        Assert.Contains($"Broken on index {index} is not served: problems at {path}", message);
        Assert.DoesNotContain("SECRET", message);
    }

    // Bug: a field removed from the document definition takes the whole search down instead of only its filter.
    [Fact]
    public async Task FilterOnAMissingField_IsLeftOut_AndTheRestOfTheSearchIsServed()
    {
        var logger = new RecordingLogger<SuiteStoredSearches>();
        await using var host = await Start(
            () => [Row(1, Journal, """{"v":1,"filters":[{"key":"price","field":"Price","kind":"range"},{"key":"gone","field":"Gone","kind":"values"}]}""")],
            logger: logger);

        var page = await GetPage(host, Journal, "?price=..50");

        Assert.Equal(("Ok", 1), (page.Status, page.TotalHits));
        Assert.Equal(["price:Price"], page.Filters);
        Assert.Contains("served without the filters or sort options with problems at: filters[1].field", Assert.Single(logger.Entries).Message);
    }

    // Bug: a search saved while a page renders makes its components run and record two different searches.
    [Fact]
    public async Task StoredSearchChangedDuringARequest_ServesEveryComponentTheSameSearch_AndTheNextRequestTheNewOne()
    {
        int reads = 0;
        await using var host = await Start(() => [Row(1, Journal, $$"""{"v":1,"pageSize":{{++reads}}}""")]);

        var first = await GetPage(host, Journal, "?q=chisel");
        var next = await GetPage(host, Journal, "?q=chisel");

        Assert.Equal((true, 1), (first.Shared, first.PageSize));
        Assert.Equal(2, host.Drain().Count);
        Assert.Equal(2, next.PageSize);
    }

    // Bug: a fresh database, a missing table or a bad row stops the site, because startup or a mapped endpoint reads stored searches.
    [Fact]
    public async Task Startup_AndMappedCodeSearches_NeverReadStoredSearches_AndAFailedReadLeavesTheCodeSearches()
    {
        var logger = new RecordingLogger<SuiteStoredSearches>();
        await using var host = await Start(
            () => throw new InvalidOperationException("Invalid object name 'LuceneSuite_SearchDefinition'."),
            services => services.AddLuceneSuiteSearch(Store, CodeDefinition),
            logger: logger,
            map: app => app.MapLuceneSuiteSearch("/api/store", Store));
        var stored = (FixedStoredSearches)host.App.Services.GetRequiredService<SuiteStoredSearches>();

        Assert.Equal(0, stored.Reads);
        Assert.Equal("Ok", (await GetPage(host, Store, "?q=chisel")).Status);
        Assert.Equal([Store], host.App.Services.GetRequiredService<SuiteSearchPages>().Names);
        Assert.Contains("only searches declared in code are served", Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message);
    }

    // Bug: a mapped JSON endpoint captures a stored search once and serves that stale copy forever.
    [Fact]
    public async Task MappingAStoredSearchByName_Throws_SayingPagesAndWidgetsServeIt()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(() => [Row(1, Journal, """{"v":1}""")], map: app => app.MapLuceneSuiteSearch("/api/journal", Journal)));

        Assert.Contains("served by pages and widgets", error.Message);
    }

    // Bug: a developer's access filter on the index's strategy is skipped by searches created in the admin, so visitors see restricted documents.
    [Fact]
    public async Task StoredSearch_OnAStrategyWithItsOwnSearchService_RunsThroughIt_AndIsStillRecorded()
    {
        await using var host = await Start(() => [Row(1, Journal, """{"v":1}""")], strategy: o => o.UseSearch<CrownOnlySearch>());

        var page = await GetPage(host, Journal, "?q=chisel%20mallet%20gouge");

        Assert.Equal(["Carving gouge"], page.Titles);
        Assert.Equal(Journal, Assert.Single(host.Drain()).Endpoint);
    }

    public static TheoryData<Type, string[]> FailingServices => new()
    {
        // Fails on its first creation only, so the next stored search on the index gets a working instance.
        { typeof(FailsOnceSearch), ["Good"] },
        { typeof(MissingDependencySearch), [] },
    };

    // Bug: a strategy search service that cannot be created takes every search down, or the log does not say which service failed.
    [Theory]
    [MemberData(nameof(FailingServices))]
    public async Task StrategySearchServiceThatCannotBeCreated_SkipsOnlyThatSearch_AndIsLoggedWithItsType(Type service, string[] served)
    {
        var logger = new RecordingLogger<SuiteStoredSearches>();
        await using var host = await Start(
            () => [Row(1, "Broken", """{"v":1}"""), Row(2, "Good", """{"v":1}""")],
            services => services.AddSingleton<FailsOnceSearch.Gate>().AddLuceneSuiteSearch(Store, CodeDefinition),
            new KeepingCache(),
            logger,
            strategy: o => _ = service == typeof(FailsOnceSearch) ? o.UseSearch<FailsOnceSearch>() : o.UseSearch<MissingDependencySearch>());
        var pages = host.App.Services.GetRequiredService<SuiteSearchPages>();

        Assert.Equal(served.Append(Store).Order(StringComparer.Ordinal), pages.Names.Order(StringComparer.Ordinal));
        await Assert.ThrowsAsync<InvalidOperationException>(() => pages.GetAsync(new DefaultHttpContext { RequestServices = host.App.Services }, "Broken"));
        var code = await GetPage(host, Store, "?q=chisel");
        Assert.Equal(("Ok", 1), (code.Status, code.TotalHits));
        string message = logger.Entries.First().Message;
        Assert.Contains("Broken on index", message);
        Assert.Contains(service.FullName!, message);
    }

    // Bug: a strategy search service holding resources leaks one instance per stored search on every reload, or is disposed while a request
    // still searches with it, or outlives the application.
    [Fact]
    public async Task Reload_DisposesTheReplacedSearchService_OnceNoRequestUsesIt_AndShutdownTheCurrentOne()
    {
        var cache = new KeepingCache();
        var host = await Start(() => [Row(1, Journal, """{"v":1}""")], services => services.AddSingleton<DisposableSearch.Log>(), cache,
            strategy: o => o.UseSearch<DisposableSearch>());
        var pages = host.App.Services.GetRequiredService<SuiteSearchPages>();
        var created = host.App.Services.GetRequiredService<DisposableSearch.Log>().Created;

        var first = new TestRequest(host.App.Services);
        await pages.GetAsync(first.Context, Journal);
        cache.Touch();
        var second = new TestRequest(host.App.Services);
        await pages.GetAsync(second.Context, Journal);

        Assert.Equal(2, created.Count);
        var (old, current) = (created[0], created[1]);
        Assert.False(old.Disposed);
        await first.CompleteAsync();
        Assert.Equal((true, false), (old.Disposed, current.Disposed));

        await second.CompleteAsync();
        await host.DisposeAsync();
        Assert.True(current.Disposed);
    }

    /// <summary>A strategy search service that holds a resource, recording each instance and whether it was disposed.</summary>
    internal sealed class DisposableSearch : SuiteSearchService, IDisposable
    {
        /// <summary>Creates the service and records it.</summary>
        /// <param name="dependencies">The Suite's services.</param>
        /// <param name="log">Records the instances.</param>
        public DisposableSearch(SuiteSearchServiceDependencies dependencies, Log log)
            : base(dependencies) => log.Created.Add(this);

        /// <summary>Whether <see cref="Dispose"/> ran.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public void Dispose() => Disposed = true;

        /// <summary>The instances one host created, in order.</summary>
        internal sealed class Log
        {
            /// <summary>The instances.</summary>
            public List<DisposableSearch> Created { get; } = [];
        }
    }

    /// <summary>A request outside the server, so the test decides when it completes and its completion callbacks run.</summary>
    private sealed class TestRequest : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> completed = [];

        /// <summary>Creates the request over the host's services.</summary>
        /// <param name="services">The host's root services.</param>
        public TestRequest(IServiceProvider services)
        {
            Context = new DefaultHttpContext { RequestServices = services };
            Context.Features.Set<IHttpResponseFeature>(this);
        }

        /// <summary>The request.</summary>
        public HttpContext Context { get; }

        /// <inheritdoc/>
        public override void OnCompleted(Func<object, Task> callback, object state) => completed.Add((callback, state));

        /// <summary>Completes the request, running its completion callbacks.</summary>
        public async Task CompleteAsync()
        {
            foreach (var (callback, state) in completed)
            {
                await callback(state);
            }
        }
    }

    /// <summary>A strategy search service that shows Crown products only, as an access filter would.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    internal sealed class CrownOnlySearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
            request with { Filters = [.. request.Filters, SuiteFilter.Equal("Brand", "Crown")] };
    }

    /// <summary>A strategy search service whose constructor throws the first time it runs.</summary>
    private sealed class FailsOnceSearch : SuiteSearchService
    {
        /// <summary>Creates the service; throws on the first call of the host.</summary>
        /// <param name="dependencies">The Suite's services.</param>
        /// <param name="gate">Counts the calls.</param>
        public FailsOnceSearch(SuiteSearchServiceDependencies dependencies, Gate gate)
            : base(dependencies)
        {
            if (gate.Calls++ == 0)
            {
                throw new InvalidCastException("member directory offline");
            }
        }

        /// <summary>Counts constructor calls per host.</summary>
        internal sealed class Gate
        {
            /// <summary>Constructor calls so far.</summary>
            public int Calls { get; set; }
        }
    }

    /// <summary>A strategy search service that needs a service the host never registers.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    /// <param name="missing">Never registered.</param>
    private sealed class MissingDependencySearch(SuiteSearchServiceDependencies dependencies, IDisposable missing) : SuiteSearchService(dependencies)
    {
        /// <summary>Never read.</summary>
        public IDisposable Missing => missing;
    }

    // Bug: a stored search on an index with several languages shows a German visitor the English documents too.
    [Fact]
    public async Task StoredSearch_OnAnIndexWithSeveralLanguages_ShowsOnlyThePagesLanguage()
    {
        await using var host = await Start(() => [Row(1, Journal, """{"v":1}""")], searcher: SuiteLanguageScopeTests.Multilingual, services: services => services
            .AddSingleton<ILuceneIndexManager>(new SuiteLanguageScopeTests.LanguageIndexes(Index, "en", "de"))
            .AddSingleton<ISuiteContentLanguages>(new SuiteLanguageScopeTests.FixedLanguages()));
        host.Client.DefaultRequestHeaders.Add(SuiteLanguageScopeTests.FixedLanguages.Header, "de");

        var page = await GetPage(host, Journal, "?q=oak");

        Assert.Equal(["/de/oak"], page.Urls);
    }

    // Bug: an admin's labels stay as stored on a German page while a developer's declared labels are translated.
    [Fact]
    public async Task StoredSearch_Labels_ComeFromTheSiteStringsKeyedByTheirText_LikeDeclaredLabels()
    {
        var site = new LocalizationTests.DictionaryLocalizer(new() { ["de-DE"] = new() { ["Maker"] = "Hersteller", ["Sort by"] = "Sortieren nach" } });
        await using var host = await Start(() => [Row(1, Journal, JournalJson)], services => services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));
        host.Client.DefaultRequestHeaders.Add(SuiteSearchEndpointTests.HeaderCultures.Header, "de-DE");

        var page = await GetPage(host, Journal, string.Empty);

        Assert.Equal(["maker:Hersteller", "price:Price", "sort:Sortieren nach"], page.Filters);
    }

    /// <summary>A stored row on <see cref="Index"/> unless <paramref name="index"/> says otherwise.</summary>
    private static SuiteStoredSearchRow Row(int id, string name, string json, string index = Index) => new(id, name, index, json);

    /// <summary>Starts a host over <see cref="Products"/> whose stored searches are <paramref name="rows"/>, with a page at <c>/page/{name}</c>.</summary>
    /// <param name="rows">The stored rows, read on every load.</param>
    /// <param name="services">Adds the test's services, such as code declarations.</param>
    /// <param name="cache">The stored searches' cache; null caches nothing.</param>
    /// <param name="logger">Receives the stored searches' log entries.</param>
    /// <param name="registered">Whether <see cref="ProductDocument"/> is registered for the index's strategy.</param>
    /// <param name="map">Maps more endpoints.</param>
    /// <param name="strategy">Sets the registration's options, such as its search service.</param>
    /// <param name="searcher">The index's searcher; null for <see cref="Products"/>.</param>
    private static Task<Host> Start(Func<IEnumerable<SuiteStoredSearchRow>> rows, Action<IServiceCollection>? services = null, IProgressiveCache? cache = null,
        RecordingLogger<SuiteStoredSearches>? logger = null, bool registered = true, Action<WebApplication>? map = null, Action<SuiteStrategyDocumentOptions>? strategy = null,
        IndexSearcher? searcher = null) =>
        Host.Start(
            map: app =>
            {
                MapPage(app);
                map?.Invoke(app);
            },
            index: Index,
            searcher: searcher ?? Searcher,
            services: collection =>
            {
                if (registered)
                {
                    collection.AddLuceneSuiteStrategyDocument<DefaultLuceneIndexingStrategy, ProductDocument>(strategy);
                }

                collection.AddSingleton<SuiteStoredSearches>(provider => new FixedStoredSearches(provider, rows, cache, logger));
                services?.Invoke(collection);
            });

    /// <summary>Maps <c>/page/{name}</c>: a page whose two components each ask for the search, the second with the name upper-cased.</summary>
    private static void MapPage(WebApplication app) => app.MapGet("/page/{name}", async (HttpContext context, string name) =>
    {
        var pages = context.RequestServices.GetRequiredService<SuiteSearchPages>();
        var page = await pages.GetAsync(context, name);
        bool shared = ReferenceEquals(page, await pages.GetAsync(context, name.ToUpperInvariant()));
        return Results.Json(new PageView(page.Status.ToString(), page.PageSize, page.TotalHits, shared,
            [.. page.Hits.Select(hit => hit.Title)], [.. page.Hits.Select(hit => hit.Url)], [.. page.Filters.Select(filter => $"{filter.Name}:{filter.Label}")]));
    });

    /// <summary>The page of <paramref name="name"/> with <paramref name="query"/>.</summary>
    private static async Task<PageView> GetPage(Host host, string name, string query) =>
        (await host.Client.GetFromJsonAsync<PageView>($"/page/{name}{query}", JsonSerializerOptions.Web))!;

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(string Status, int PageSize, int TotalHits, bool Shared, List<string?> Titles, List<string?> Urls, List<string> Filters);
}
