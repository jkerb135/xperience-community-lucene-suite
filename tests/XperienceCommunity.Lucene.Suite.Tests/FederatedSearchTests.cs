using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Facet;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

using static XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>One request that runs several declared searches over different indexes.</summary>
public sealed class FederatedSearchTests
{
    private const string StoreIndex = "federated-store";
    private const string JournalIndex = "federated-journal";
    private const string Api = "/api/everything";
    private const string Everything = "Everything";

    // Every title matches "chisel"; the secured ones are for the HR role.
    private static readonly ProductDocument[] StoreDocuments =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Url = "~/shop/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Ash chisel", Url = "~/shop/ash-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Staff chisel price list", Url = "~/shop/staff-prices", Access = SuiteAccess.Roles(["HR"]) },
    ];

    private static readonly ProductDocument[] JournalDocuments =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Sharpening a chisel", Url = "~/journal/sharpening" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Chisel safety memo", Url = "~/journal/memo", Access = SuiteAccess.Roles(["HR"]) },
    ];

    private static readonly Dictionary<string, IndexSearcher> Searchers = new(StringComparer.OrdinalIgnoreCase)
    {
        [StoreIndex] = SuiteSearchEndpointTests.Build(StoreDocuments.Select(document => (document, ProductType))),
        [JournalIndex] = SuiteSearchEndpointTests.Build(JournalDocuments.Select(document => (document, ProductType))),
    };

    // Bug: a group answers another index's hits, the groups come back out of declaration order, or one group's total is the other's or their sum.
    [Fact]
    public async Task Groups_AnswerInDeclarationOrder_EachWithItsOwnIndexHitsAndTotal()
    {
        await using var host = await Start(Everything, "Journal", "Store");

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Api}?q=chisel"));

        Assert.Equal(
            [("Journal", 1, new[] { "Sharpening a chisel" }), ("Store", 2, ["Ash chisel", "Oak chisel"])],
            Groups(json).Select(group => (group.Name, group.Total, group.Titles)));
    }

    // Bug: a federated request reads documents a visitor may not see in either index, or drops a member's own documents.
    [Theory]
    [InlineData(false, new[] { "Sharpening a chisel" }, new[] { "Ash chisel", "Oak chisel" })]
    [InlineData(true, new[] { "Chisel safety memo", "Sharpening a chisel" }, new[] { "Ash chisel", "Oak chisel", "Staff chisel price list" })]
    public async Task SecuredDocuments_InEitherIndex_AreInTheirGroupOnlyForAMemberWithTheRole(bool member, string[] journal, string[] store)
    {
        await using var host = await Start(Everything, "Journal", "Store", member: member);

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Api}?q=chisel"));

        Assert.Equal([journal, store], Groups(json).Select(group => group.Titles));
    }

    // Bug: one search that fails takes the whole response down, or hides the other group's hits.
    [Fact]
    public async Task AFailingSearch_AnswersUnavailableInItsGroupOnly()
    {
        await using var host = await Start(Everything, "Store", "Broken");

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Api}?q=chisel"));

        var groups = json.RootElement.GetProperty("groups").EnumerateArray().Select(group => group.GetProperty("result").GetProperty("status").GetString());
        Assert.Equal(["ok", "unavailable"], groups);
    }

    // Bug: the groups share one recorded search (a click then counts for the first group's index), a group's search is recorded under its own
    // name instead of the federated one, or a search is recorded twice.
    [Fact]
    public async Task EachGroupsSearch_IsRecordedOnceInItsOwnIndex_UnderTheFederatedName_AndItsHitsReferenceThatSearch()
    {
        await using var host = await Start(Everything, "Store", "Journal");

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Api}?q=chisel"));

        var recorded = host.Drain();
        Assert.Equal([(StoreIndex, Everything, 2), (JournalIndex, Everything, 1)], recorded.Select(e => (e.IndexName, e.Endpoint!, e.ResultCount ?? -1)));
        foreach (var (group, search) in json.RootElement.GetProperty("groups").EnumerateArray().Zip(recorded))
        {
            var result = group.GetProperty("result");
            Assert.Equal(search.SearchId, result.GetProperty("searchId").GetGuid());
            Assert.All(result.GetProperty("hits").EnumerateArray(), hit => Assert.StartsWith($"{search.SearchId:N}.", hit.GetProperty("sr").GetString()));
        }

        Assert.NotEqual(recorded[0].SearchId, recorded[1].SearchId);
    }

    // Bug: a filter, page or search id meant for one search is applied to every group, or silently ignored.
    [Theory]
    [InlineData("?q=chisel&page=2")]
    [InlineData("?q=chisel&maker=Hart")]
    public async Task AnyKeyButTheTextAndLanguage_IsRejected(string query)
    {
        await using var host = await Start(Everything, "Store", "Journal");

        using var response = await host.Client.GetAsync(Api + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Bug: a federated request runs several searches for the price of one, so a client gets past the per-IP search limit.
    [Fact]
    public async Task ARequest_TakesOneRateLimitPermitPerSearch()
    {
        await using var host = await Start(Everything, "Store", "Journal", searchesPerMinute: 3);

        using var first = await host.Client.GetAsync($"{Api}?q=chisel");
        using var second = await host.Client.GetAsync($"{Api}?q=chisel");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.TooManyRequests), (first.StatusCode, second.StatusCode));
    }

    // Bug: a federated search over a misspelled or stored-only search starts, and fails or answers nothing on the first request.
    [Fact]
    public async Task NamingASearchNotDeclaredInCode_StopsStartup_NamingIt()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Start(Everything, "Store", "Jornal", map: false));

        Assert.Contains($"federated search '{Everything}' runs 'Jornal'", error.Message);
    }

    // Bug: a federated search takes a declared search's name, so mapping that name serves one of them silently and analytics mix their sources.
    [Fact]
    public async Task AFederatedName_ThatADeclaredSearchHas_FailsNamingIt()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => Start("store", "Store", "Journal"));

        Assert.Contains("'store' is already declared", error.Message);
    }

    /// <summary>Each group's name, total and hit titles (sorted), in response order.</summary>
    private static IEnumerable<(string Name, int Total, string[] Titles)> Groups(JsonDocument json) =>
        json.RootElement.GetProperty("groups").EnumerateArray().Select(group =>
        {
            var result = group.GetProperty("result");
            return (group.GetProperty("name").GetString()!, result.GetProperty("totalHits").GetInt32(),
                result.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data").GetProperty("title").GetString()!).Order(StringComparer.Ordinal).ToArray());
        });

    /// <summary>
    /// Starts a host with the searches Store and Journal over their own indexes, Broken over the journal failing every search, and the federated
    /// search <paramref name="name"/> over <paramref name="first"/> and <paramref name="second"/>, mapped at <see cref="Api"/> unless
    /// <paramref name="map"/> is false; secured items are indexed, and the visitor is an HR member when <paramref name="member"/> is true;
    /// <paramref name="searchesPerMinute"/> replaces the default per-IP limit when given.
    /// </summary>
    private static Task<SuiteSearchEndpointTests.Host> Start(string name, string first, string second, bool member = false, bool map = true, int? searchesPerMinute = null) =>
        SuiteSearchEndpointTests.Host.Start(
            configure: searchesPerMinute is { } limit ? o => o.SearchesPerMinute = limit : null,
            index: StoreIndex,
            services: services =>
            {
                var options = new SuiteSearchOptions();
                options.SearchFields[StoreIndex] = new() { ["Title"] = 1f };
                options.SearchFields[JournalIndex] = new() { ["Title"] = 1f };
                services.AddSingleton<ILuceneIndexManager>(new TwoIndexes());
                services.AddSingleton<ILuceneSearchService>(new PerIndexSearch());
                services.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(options));
                services.AddSingleton<ISearchQueryFactory>(new DefaultSearchQueryFactory(Options.Create(options)));
                services.AddSingleton(Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }));
                if (member)
                {
                    var context = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "jane")], "Identity.Application")),
                        RequestServices = new ServiceCollection().BuildServiceProvider(),
                    };
                    services.AddSingleton<MemberRoleReader>(new StubMember(["HR"], context));
                }

                services.AddLuceneSuiteSearch("Store", SuiteSearchDefinition<ProductDocument>.Create(StoreIndex, _ => { }));
                services.AddLuceneSuiteSearch("Journal", SuiteSearchDefinition<ProductDocument>.Create(JournalIndex, _ => { }));
                services.AddLuceneSuiteSearch("Broken", SuiteSearchDefinition<ProductDocument>.Create(JournalIndex, _ => { }), o => o.UseSearch<ThrowingSearch>());
                services.AddLuceneSuiteFederatedSearch(name, first, second);
            },
            map: app =>
            {
                if (map)
                {
                    app.MapLuceneSuiteSearch(Api, name);
                }
            });

    /// <summary>Resolves the store and journal indexes only.</summary>
    private sealed class TwoIndexes : ILuceneIndexManager
    {
        private readonly Dictionary<string, LuceneIndex> indexes = new[] { StoreIndex, JournalIndex }
            .ToDictionary(name => name, name => TestIndexes.Named(name, typeof(DefaultLuceneIndexingStrategy), Analyzer), StringComparer.OrdinalIgnoreCase);

        public LuceneIndex? GetIndex(string indexName) => indexes.GetValueOrDefault(indexName);

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => indexes.Values;

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>Lends each index its own in-memory searcher.</summary>
    private sealed class PerIndexSearch : ILuceneSearchService
    {
        public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher) => useIndexSearcher(Searchers[index.IndexName]);

        public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
            throw new NotSupportedException();

        public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
            throw new NotSupportedException();
    }

    /// <summary>A search service whose every search fails, as a host hook that throws would.</summary>
    private sealed class ThrowingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => throw new InvalidOperationException("member lookup failed");
    }
}
