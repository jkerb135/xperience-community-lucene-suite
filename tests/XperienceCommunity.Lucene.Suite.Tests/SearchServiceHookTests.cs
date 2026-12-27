using CMS.Websites;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SearchServiceHookTests
{
    private const string Index = "hooks-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // Ten products: i = 0..9, Title "product i", Kind tools for even i and toys for odd i, Stock = i.
    private static readonly Guid[] Items = [.. Enumerable.Range(0, 10).Select(_ => Guid.NewGuid())];
    private static readonly IndexSearcher Searcher = Build();

    [Fact]
    public async Task OnSearching_ChangesWhatRulesThePinsAndTheSearchSee()
    {
        // The rule on the query "product" boosts "product 8" and pins a toy; only the hook sets that query and the tools-only filter.
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "product", [], null)],
            new RuleActions([new RulePin(Items[1], 1)], [], [new RuleBoost("Title", "8", 100)], null, true));
        var service = Service([rule]);
        service.Searching = request => request with { Query = "product", Filters = [SuiteFilter.Equal("Kind", "tools")] };

        var response = await service.SearchAsync(Request(""));

        Assert.Equal(5, response.TotalHits);
        Assert.All(response.Hits, hit => Assert.Equal(0, Array.IndexOf(Items, hit.ItemGuid!.Value) % 2));
        Assert.Equal(Items[8], response.Hits[0].ItemGuid);
        Assert.Equal([1], response.FiredRuleIds);

        // Without the hook the rule's query is missing: nothing fires and every product is found.
        var plain = await Service([rule]).SearchAsync(Request(""));
        Assert.Empty(plain.FiredRuleIds);
        Assert.Equal(10, plain.TotalHits);
    }

    [Fact]
    public async Task OnSearching_ThatBreaksTheRequest_FailsLikeACallerWould()
    {
        var service = Service([]);

        service.Searching = request => request with { PageSize = 0 };
        await Assert.ThrowsAnyAsync<ArgumentException>(() => service.SearchAsync(Request("product")));

        service.Searching = request => request with { IndexName = "other" };
        Assert.Contains("IndexName", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(Request("product")))).Message);

        service.Searching = _ => null!;
        Assert.Contains("OnSearching", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(Request("product")))).Message);
    }

    [Fact]
    public async Task BuildQuery_ChangesScores()
    {
        var service = Service([]);
        service.Build = (ranked, _) => new BoostingQuery(ranked, new TermQuery(new Term("Title", "3")), 100f);

        Assert.Equal(Items[3], (await service.SearchAsync(Request("product"))).Hits[0].ItemGuid);
        Assert.Equal(1, service.BuildCalls);
    }

    [Fact]
    public async Task BuildQuery_CannotWidenPastFiltersAccessOrHides_NorDropPins()
    {
        // tools with Stock <= 7 are 0, 2, 4, 6; the rule hides 2 and pins 4 first, so 0, 4 and 6 remain.
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [],
            new RuleActions([new RulePin(Items[4], 1)], [Items[2]], [], null, true));
        var request = Request("product") with { Filters = [SuiteFilter.IntRange("Stock", null, 7)] };
        Action<IServiceCollection> toolsOnly = services => services.AddSiteAccess(new RegisterAccessFilterAttribute(typeof(ToolsOnly)));
        var expected = await Service([rule], register: toolsOnly).SearchAsync(request);
        var service = Service([rule], register: toolsOnly);

        // The custom query matches everything except the pinned item, so neither filters nor pins come from it.
        service.Build = (_, _) => new BooleanQuery
        {
            { new MatchAllDocsQuery(), Occur.MUST },
            { new TermQuery(new Term(BaseDocumentProperties.ITEM_GUID, Items[4].ToString())), Occur.MUST_NOT },
        };
        var response = await service.SearchAsync(request);

        Assert.Equal(3, expected.TotalHits);
        Assert.Equal(expected.TotalHits, response.TotalHits);
        Assert.Equal(Items[4], response.Hits[0].ItemGuid);
        Assert.Equal(1, response.Hits[0].PinnedByRuleId);
        Assert.Equal(expected.Hits.Select(hit => hit.ItemGuid).Order(), response.Hits.Select(hit => hit.ItemGuid).Order());
    }

    [Fact]
    public async Task FallbackSearch_AlsoUsesBuildQuery()
    {
        // The first query build fails with a rule fired, so the Suite searches again without rules; that search still runs the hook.
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [], new RuleActions([], [], [new RuleBoost("Title", "8", 100)], null, true));
        var service = Service([rule], new FailFirst());
        service.Build = (ranked, _) => new BoostingQuery(ranked, new TermQuery(new Term("Title", "3")), 100f);

        var response = await service.SearchAsync(Request("product"));

        Assert.True(response.RulesFailed);
        Assert.Equal(Items[3], response.Hits[0].ItemGuid);
        Assert.Equal(1, service.BuildCalls);
    }

    [Fact]
    public async Task FailingBuildQuery_ReachesTheCaller_OnceAndWithoutARulesWarning()
    {
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [], new RuleActions([], [], [new RuleBoost("Title", "8", 100)], null, true));
        var logger = new RecordingLogger<SuiteSearchService>();
        var service = Service([rule], logger: logger);

        service.Build = (_, _) => throw new FormatException("custom query failed");
        Assert.Equal("custom query failed", (await Assert.ThrowsAsync<FormatException>(() => service.SearchAsync(Request("product")))).Message);
        Assert.Equal(1, service.BuildCalls);

        service.Build = (_, _) => null!;
        Assert.Contains("BuildQuery", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(Request("product")))).Message);
        Assert.Equal(2, service.BuildCalls);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task OnSearched_MapsTheResponse_AndElapsedStillCoversTheSearch()
    {
        var service = Service([]);
        service.Searched = (_, response) => response with { Hits = [.. response.Hits.Select(hit => hit with { Fields = new Dictionary<string, IReadOnlyList<string>>() })] };

        var response = await service.SearchAsync(Request("product"));

        Assert.All(response.Hits, hit => Assert.Empty(hit.Fields));
        Assert.True(response.Elapsed > TimeSpan.Zero);

        service.Searched = (_, _) => null!;
        Assert.Contains("OnSearched", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(Request("product")))).Message);
    }

    [Fact]
    public async Task OnSearching_CannotRemoveTheShowOnlyRestriction()
    {
        var service = Service([]);
        service.Searching = request => new SuiteSearchRequest { IndexName = request.IndexName, Query = request.Query, TrackAnalytics = false, PageSize = 20 };

        var response = await service.SearchAsync(Request("product") with { ShowOnly = Kind("tools") });

        Assert.Equal(5, response.TotalHits);
        Assert.All(response.Hits, hit => Assert.Equal(0, Array.IndexOf(Items, hit.ItemGuid!.Value) % 2));
    }

    [Fact]
    public async Task ShowOnly_HidesAPinOutsideIt_EvenWhenItsRuleIgnoresFilters()
    {
        // The rule pins a toy and turns "Pins respect filters" off, so a typed filter alone would still show it.
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [], new RuleActions([new RulePin(Items[1], 1)], [], [], null, false));
        var filtered = await Service([rule]).SearchAsync(Request("product") with { Filters = [SuiteFilter.Equal("Kind", "tools")] });

        var scoped = await Service([rule]).SearchAsync(Request("product") with { ShowOnly = Kind("tools") });

        Assert.Equal(Items[1], filtered.Hits[0].ItemGuid);
        Assert.Equal(5, scoped.TotalHits);
        Assert.DoesNotContain(scoped.Hits, hit => hit.ItemGuid == Items[1]);
    }

    [Fact]
    public async Task FailingOnSearching_ReachesTheCaller()
    {
        var service = Service([]);
        service.Searching = _ => throw new FormatException("member lookup failed");

        await Assert.ThrowsAsync<FormatException>(() => service.SearchAsync(Request("product")));
    }

    // Bug: a search on a tested index does not carry the visitor's variant, so it can be neither applied nor recorded, or a search outside a
    // request (a background job) is counted in the test.
    [Fact]
    public async Task SearchOnATestedIndex_CarriesTheVisitorsVariant_AndOutsideARequestTheExcludedControl()
    {
        var test = new TestDefinition(Guid.NewGuid(), Index, [new("control", "Current", 50), new("b", "New", 50)])
        {
            VariantChanges = new Dictionary<string, TestVariantChanges> { ["b"] = TestVariantChanges.Parse("""{"settings":{"synonymWeight":0.2}}""", "changes").Changes! },
        };
        var accessor = new HttpContextAccessor();
        var service = Service([], register: services => services.AddSingleton(
            new SuiteTestAssignment(new FixedTests(test), accessor, Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()), TimeProvider.System)));

        var tracked = Request("product") with { TrackAnalytics = true };
        Assert.Equal(new SuiteTestVariant(test.TestGuid, "control", Included: false), (await service.SearchAsync(tracked)).TestVariant);
        Assert.Null((await Service([]).SearchAsync(tracked)).TestVariant);

        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<CMS.Helpers.ICurrentCookieLevelProvider>(new FixedCookieLevel(CookieLevelConstants.VISITOR)).BuildServiceProvider(),
        };
        try
        {
            accessor.HttpContext.Request.Headers.Cookie = $"{SuiteTestAssignment.CookieName}={test.TestGuid:N}.b";

            Assert.Equal(new SuiteTestVariant(test.TestGuid, "b", Included: true) { Changes = test.ChangesOf("b") }, (await service.SearchAsync(tracked)).TestVariant);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    // Bug: an untracked search (preview, cross-site, the query tester) assigns the visitor, writes or renews the variant cookie, or is counted;
    // or it ignores the visitor's existing variant and shows control results to a visitor in b; or it uses the cookie below the cookie level.
    [Theory]
    [InlineData("b cookie", CookieLevelConstants.VISITOR, "b")]
    [InlineData("no cookie", CookieLevelConstants.VISITOR, "control")]
    [InlineData("b cookie", CookieLevelConstants.ESSENTIAL, "control")]
    public async Task UntrackedSearch_UsesAnExistingVariant_WithoutAssigningOrCounting(string cookie, int cookieLevel, string expected)
    {
        var test = new TestDefinition(Guid.NewGuid(), Index, [new("control", "Current", 50), new("b", "New", 50)])
        {
            VariantChanges = new Dictionary<string, TestVariantChanges> { ["b"] = TestVariantChanges.Parse("""{"settings":{"synonymWeight":0.2}}""", "changes").Changes! },
        };
        var accessor = new HttpContextAccessor();
        int draws = 0;
        var service = Service([], register: services => services.AddSingleton(
            new SuiteTestAssignment(new FixedTests(test), accessor, Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()), TimeProvider.System)
            {
                NextInt = max => ++draws * 0,
            }));
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<CMS.Helpers.ICurrentCookieLevelProvider>(new FixedCookieLevel(cookieLevel)).BuildServiceProvider(),
        };
        try
        {
            if (cookie == "b cookie")
            {
                accessor.HttpContext.Request.Headers.Cookie = $"{SuiteTestAssignment.CookieName}={test.TestGuid:N}.b";
            }

            var variant = (await service.SearchAsync(Request("product") with { TrackAnalytics = false })).TestVariant;

            Assert.Equal(new SuiteTestVariant(test.TestGuid, expected, Included: false) { Changes = test.ChangesOf(expected) }, variant);
            Assert.Equal(0, draws);
            Assert.False(accessor.HttpContext.Response.Headers.ContainsKey("Set-Cookie"));
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    // Bug: the query tester (or another admin search) reads the editor's own variant cookie, so "Test variant: None" searches as variant b
    // instead of the index as it is now, or it writes the cookie on the admin origin.
    [Fact]
    public async Task QueryTesterSearch_WithAVariantCookie_AndNoVariantChosen_SearchesAsTheControl()
    {
        var test = new TestDefinition(Guid.NewGuid(), Index, [new("control", "Current", 50), new("b", "New", 50)])
        {
            VariantChanges = new Dictionary<string, TestVariantChanges> { ["b"] = TestVariantChanges.Parse("""{"settings":{"synonymWeight":0.2}}""", "changes").Changes! },
        };
        var accessor = new HttpContextAccessor();
        var service = Service([], register: services => services.AddSingleton(
            new SuiteTestAssignment(new FixedTests(test), accessor, Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()), TimeProvider.System)));
        SuiteTestVariant? searched = null;
        service.Searched = (_, response) =>
        {
            searched = response.TestVariant;
            return response;
        };
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<CMS.Helpers.ICurrentCookieLevelProvider>(new FixedCookieLevel(CookieLevelConstants.ALL)).BuildServiceProvider(),
        };
        try
        {
            accessor.HttpContext.Request.Headers.Cookie = $"{SuiteTestAssignment.CookieName}={test.TestGuid:N}.b";
            var tester = new QueryTesterPage(new SingleIndex(Index, typeof(DefaultLuceneIndexingStrategy)), new ServiceCollection().AddSingleton(new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly])).BuildServiceProvider(), service, null!, null!, null!, null!, null!, null!, null!, null!)
            {
                IndexIdentifier = SingleIndex.Id,
            };

            Assert.Null((await tester.Search(new QueryTesterArguments { Query = "product" })).Result.Error);

            Assert.Equal(new SuiteTestVariant(test.TestGuid, "control", Included: false), searched);
            Assert.False(accessor.HttpContext.Response.Headers.ContainsKey("Set-Cookie"));
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    // Bug: viewing a Draft's variant from the admin finds nothing because the test is not running, assigns the editor, writes the cookie,
    // counts toward the test, or drops the variant's changes; or a hook that returns a new request loses the viewed variant.
    [Fact]
    public async Task ViewedDraftVariant_AppliesItsChanges_WithoutCookieOrMetrics()
    {
        var test = new TestDefinition(Guid.NewGuid(), Index, [new("control", "Current", 50), new("b", "New", 50)])
        {
            VariantChanges = new Dictionary<string, TestVariantChanges> { ["b"] = TestVariantChanges.Parse("""{"settings":{"synonymWeight":0.2}}""", "changes").Changes! },
        };
        var accessor = new HttpContextAccessor();
        int draws = 0;
        var service = Service([], register: services => services.AddSingleton(
            new SuiteTestAssignment(new FixedTests { NotRunning = [test] }, accessor, Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()), TimeProvider.System)
            {
                NextInt = max => ++draws * 0,
            }));
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<CMS.Helpers.ICurrentCookieLevelProvider>(new FixedCookieLevel(CookieLevelConstants.ALL)).BuildServiceProvider(),
        };
        try
        {
            service.Searching = request => new SuiteSearchRequest { IndexName = request.IndexName, Query = request.Query, TrackAnalytics = true };
            var viewed = Request("product") with { TrackAnalytics = true, ViewAsVariant = (test.TestGuid, "b") };

            Assert.Equal(new SuiteTestVariant(test.TestGuid, "b", Included: false) { Changes = test.ChangesOf("b") }, (await service.SearchAsync(viewed)).TestVariant);
            Assert.Null((await service.SearchAsync(viewed with { ViewAsVariant = (Guid.NewGuid(), "b") })).TestVariant);
            Assert.Equal(0, draws);
            Assert.False(accessor.HttpContext.Response.Headers.ContainsKey("Set-Cookie"));
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Registration_ReplacesTheDefaultService_InEitherOrder(bool subclassFirst)
    {
        var services = new ServiceCollection();
        if (subclassFirst)
        {
            services.AddLuceneSuiteSearchService<HookedSearch>();
        }

        services.AddLuceneSuite();
        if (!subclassFirst)
        {
            services.AddLuceneSuiteSearchService<HookedSearch>();
        }

        var descriptor = Assert.Single(services, service => service.ServiceType == typeof(SuiteSearchService));
        Assert.Equal(typeof(HookedSearch), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);

        // The analytics wrapper is built around whatever SuiteSearchService resolves to.
        Assert.Single(services, service => service.ServiceType == typeof(ISuiteSearchService));
        Assert.Single(services, service => service.ServiceType == typeof(SuiteSearchServiceDependencies));
    }

    private static SuiteSearchRequest Request(string query) => new() { IndexName = Index, Query = query, TrackAnalytics = false, PageSize = 20 };

    /// <summary>A site rule that shows tools only.</summary>
    private sealed class ToolsOnly : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.Field("Kind", "tools");
    }

    private static TermQuery Kind(string kind) => new(new Term("Kind", kind));

    private static HookedSearch Service(RuleDefinition[] rules, ISearchQueryFactory? factory = null, ILogger<SuiteSearchService>? logger = null, Action<IServiceCollection>? register = null)
    {
        var options = Options();
        // No member is signed in unless the test registers its own reader.
        var services = new ServiceCollection().AddSingleton<DefaultLuceneIndexingStrategy>().AddSingleton<MemberRoleReader>(new StubMember([], null)).AddSiteAccess();
        register?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return new HookedSearch(new SuiteSearchServiceDependencies(
            new OneIndex(TestIndexes.Named(Index, typeof(DefaultLuceneIndexingStrategy), Analyzer)),
            new CountingSearch(Searcher),
            provider,
            factory ?? new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
            new FixedIndexSettings(options),
            new FixedRules(rules),
            FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new HttpContextAccessor(),
            TimeProvider.System,
            logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<SuiteSearchService>.Instance));
    }

    private static SuiteSearchOptions Options()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    private static IndexSearcher Build()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            for (int i = 0; i < Items.Length; i++)
            {
                writer.AddDocument(new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, Items[i].ToString(), Field.Store.YES),
                    new TextField("Title", $"product {i}", Field.Store.YES),
                    new StringField("Kind", i % 2 == 0 ? "tools" : "toys", Field.Store.YES),
                    new Int32Field("Stock", i, Field.Store.YES),
                });
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>A subclass whose hooks run the delegates the test sets, counting BuildQuery calls.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class HookedSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        public Func<SuiteSearchRequest, SuiteSearchRequest>? Searching { get; set; }

        public Func<Query, SuiteSearchRequest, Query>? Build { get; set; }

        public Func<SuiteSearchRequest, SuiteSearchResponse, SuiteSearchResponse>? Searched { get; set; }

        public int BuildCalls { get; private set; }

        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
            Searching is null ? base.OnSearching(request) : Searching(request);

        /// <inheritdoc/>
        protected override Query BuildQuery(Query rankedQuery, SuiteSearchRequest request)
        {
            BuildCalls++;
            return Build is null ? base.BuildQuery(rankedQuery, request) : Build(rankedQuery, request);
        }

        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            Searched is null ? base.OnSearched(request, response) : Searched(request, response);
    }

    /// <summary>A query factory whose first query fails, standing in for a rule-dependent failure.</summary>
    private sealed class FailFirst : ISearchQueryFactory
    {
        private readonly DefaultSearchQueryFactory inner = new(Microsoft.Extensions.Options.Options.Create(Options()));
        private bool failed;

        /// <inheritdoc/>
        public Query Create(string indexName, string queryText, Analyzer analyzer)
        {
            if (!failed)
            {
                failed = true;
                throw new InvalidOperationException("first query failed");
            }

            return inner.Create(indexName, queryText, analyzer);
        }
    }

    /// <summary>Resolves one index by name.</summary>
    private sealed class OneIndex(LuceneIndex index) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
