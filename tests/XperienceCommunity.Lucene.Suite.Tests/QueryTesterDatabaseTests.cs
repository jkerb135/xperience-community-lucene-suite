using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class QueryTesterDatabaseTests
{
    // The rule types the query tester names fired rules' actions with; the site's DI registers them.
    private static readonly RuleTypeRegistry BuiltInRuleTypes = new([typeof(RuleTypeRegistry).Assembly]);

    private const string Prefix = "LuceneSuiteQt";

    [DatabaseFact]
    public void ContactGroups_ExcludeRecipientLists_AndAreOrderedByDisplayName()
    {
        var groups = KenticoServices.Value.GetRequiredService<IInfoProvider<ContactGroupInfo>>();
        Cleanup();
        try
        {
            groups.Set(Group("Zeta", "Zeta buyers", recipientList: false));
            groups.Set(Group("Alpha", "Alpha buyers", recipientList: false));
            groups.Set(Group("News", "Alpha newsletter", recipientList: true));

            var ours = ContactGroupAccess.Load(groups).Where(group => group.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToList();

            Assert.Equal(
                [new QueryTesterContactGroup($"{Prefix}Alpha", "Alpha buyers"), new QueryTesterContactGroup($"{Prefix}Zeta", "Zeta buyers")],
                ours);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void ApplyStopwords_RemovesTheIndexsStoredStopwords_AndOffSearchesTheFullText()
    {
        const string index = "querytester-stopwords";
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var sets = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        var options = new SuiteSearchOptions();
        options.SearchFields[index] = new() { ["Title"] = 1f };
        var stopwords = new StopwordProvider(sets, services.GetRequiredService<IProgressiveCache>(), Options.Create(options), TimeProvider.System, NullLogger<StopwordProvider>.Instance);
        var service = new SuiteSearchService(
            null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options), new FixedRules([]), FixedSynonyms.None, stopwords, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(), TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
        var analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
        var searcher = Searcher(analyzer, "matrix film", "buy tickets");
        void StopwordCleanup()
        {
            Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName = '{index}'");
            CacheHelper.TouchKey($"{StopwordSetInfo.OBJECT_TYPE}|all");
        }

        StopwordCleanup();
        try
        {
            var shopping = new StopwordSetInfo { IndexName = index, Name = "Shopping", Words = """["buy","cheap"]""", PublishedFromUtc = DateTime.UnixEpoch };
            sets.Set(shopping);
            SuiteSearchResponse Run(bool applyStopwords)
            {
                var request = QueryTesterPage.Request(new QueryTesterArguments { Query = "Buy cheap matrix", ApplyStopwords = applyStopwords }, index);
                return service.SearchWithRules(request, executor => executor.Search(request, analyzer, searcher));
            }

            var on = Run(applyStopwords: true);
            var off = Run(applyStopwords: false);

            Assert.True(QueryTesterPage.Request(new QueryTesterArguments(), index).ApplyStopwords);
            Assert.Equal(["Buy", "cheap"], on.RemovedStopwords);
            Assert.Equal(1, on.TotalHits);
            Assert.False(on.StopwordsFailed);
            Assert.Empty(off.RemovedStopwords);
            Assert.Equal(2, off.TotalHits);

            // The tester's result shape: each removed word with the set that removed it.
            Assert.Equal(
                [new QueryTesterRemovedStopword("Buy", "Shopping", $"/set/{shopping.StopwordSetID}"), new QueryTesterRemovedStopword("cheap", "Shopping", $"/set/{shopping.StopwordSetID}")],
                QueryTesterPage.RemovedStopwords(on.RemovedStopwords, QueryTesterPage.EnabledStopwordSets(sets, index), id => $"/set/{id}"));
        }
        finally
        {
            StopwordCleanup();
        }
    }

    [DatabaseFact]
    public void RemovedStopwords_LinkTheFirstEnabledSetByName_AndADeletedSetGivesAPlainWord()
    {
        const string index = "querytester-stopword-links";
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var sets = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        void Cleanup() => Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName IN ('{index}', '{index}-other')");

        Cleanup();
        try
        {
            // "A disabled" sorts first but is disabled; "Shop words" and "Zebra" both hold "buy" and are enabled.
            sets.Set(new StopwordSetInfo { IndexName = index, Name = "A disabled", Words = """["buy","shoes"]""", PublishedFromUtc = null });
            var zebra = new StopwordSetInfo { IndexName = index, Name = "Zebra", Words = """["buy","online"]""", PublishedFromUtc = DateTime.UnixEpoch };
            sets.Set(zebra);
            var shop = new StopwordSetInfo { IndexName = index, Name = "Shop words", Words = """["BUY","cheap"]""", PublishedFromUtc = DateTime.UnixEpoch };
            sets.Set(shop);
            sets.Set(new StopwordSetInfo { IndexName = index, Name = "Broken", Words = """["sale","sale"]""", PublishedFromUtc = DateTime.UnixEpoch });
            sets.Set(new StopwordSetInfo { IndexName = index + "-other", Name = "Another index", Words = """["shoes"]""", PublishedFromUtc = DateTime.UnixEpoch });

            var rows = QueryTesterPage.EnabledStopwordSets(sets, index);
            Assert.Equal(["Broken", "Shop words", "Zebra"], rows.Select(row => row.Name).Order(StringComparer.Ordinal));

            var resolved = QueryTesterPage.RemovedStopwords(["Buy!", "online", "sale", "shoes"], rows, id => $"/set/{id}");
            Assert.Equal(
                [
                    new QueryTesterRemovedStopword("Buy!", "Shop words", $"/set/{shop.StopwordSetID}"),
                    new QueryTesterRemovedStopword("online", "Zebra", $"/set/{zebra.StopwordSetID}"),
                    // Invalid and disabled sets never removed a word, and another index's sets are not read.
                    new QueryTesterRemovedStopword("sale", null, null),
                    new QueryTesterRemovedStopword("shoes", null, null),
                ],
                resolved);

            // Same name: the lower ID wins.
            var twin = new StopwordSetInfo { IndexName = index, Name = "Shop words", Words = """["buy"]""", PublishedFromUtc = DateTime.UnixEpoch };
            sets.Set(twin);
            Assert.Equal($"/set/{shop.StopwordSetID}", QueryTesterPage.RemovedStopwords(["buy"], QueryTesterPage.EnabledStopwordSets(sets, index), id => $"/set/{id}")[0].EditUrl);

            // The sets are deleted between the search and the lookup: the word stays, without a link.
            sets.Delete(shop);
            sets.Delete(twin);
            sets.Delete(zebra);
            Assert.Equal([new QueryTesterRemovedStopword("buy", null, null)], QueryTesterPage.RemovedStopwords(["buy"], QueryTesterPage.EnabledStopwordSets(sets, index), id => $"/set/{id}"));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task ApplyTypoTolerance_ForcesOnOrOff_NullFollowsTheSavedState_AndThePreviewIsDecidedPerSearch()
    {
        const string index = "querytester-typos";
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var rows = services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        var options = new SuiteSearchOptions();
        options.SearchFields[index] = new() { ["Title"] = 1f };
        var provider = new IndexSettingsProvider(rows, services.GetRequiredService<IProgressiveCache>(), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        var analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
        var service = new SuiteSearchService(
            null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options), provider), provider, new FixedRules([]), FixedSynonyms.None, FixedStopwords.None, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(), TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
        var searcher = Searcher(analyzer, "running shoes", "trail socks");
        var pageServices = new ServiceCollection()
            .AddSingleton(provider)
            .AddSingleton<DefaultLuceneIndexingStrategy>()
            .AddSingleton(new IndexFieldCatalog(new FakeLuceneSearch(searcher), NullLogger<IndexFieldCatalog>.Instance))
            .AddSingleton(BuiltInRuleTypes)
            .AddSiteAccess()
            .BuildServiceProvider();
        var tester = new QueryTesterPage(
            new SingleIndex(index, typeof(DefaultLuceneIndexingStrategy)),
            pageServices,
            new InMemorySearch(service, searcher, analyzer),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new RulesOnly(),
            services.GetRequiredService<IPageLinkGenerator>())
        { IndexIdentifier = SingleIndex.Id };
        void SettingsCleanup()
        {
            Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{index}'");
            CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
        }

        async Task<QueryTesterResult> Run(bool? apply) => (await tester.Search(new QueryTesterArguments { Query = "runnig", ApplyTypoTolerance = apply })).Result;

        SettingsCleanup();
        try
        {
            var row = new IndexSettingsInfo { IndexName = index, IndexSettingsGuid = Guid.NewGuid(), TypoEnabled = false };
            rows.Set(row);
            var properties = await tester.ConfigureTemplateProperties(new QueryTesterClientProperties());
            Assert.False(properties.TypoToleranceEnabled);

            // The developer filters panel offers the index's indexed fields and the server's row limit.
            Assert.Contains("Title", properties.IndexFields);
            Assert.True(properties.FieldsReadable);
            Assert.Equal(20, properties.MaxFilters);

            // Each button follows its own permission.
            Assert.Equal((true, false), (properties.CanManageRules, properties.CanManageSynonyms));

            // Saved off: forcing on is a preview that finds the misspelled document; off and absent search without corrections.
            var forced = await Run(true);
            Assert.Equal((1, true, false), (forced.TotalHits, forced.TypoTolerancePreview, forced.TypoToleranceFailed));
            Assert.Equal([new QueryTesterCorrection("runnig", "running")], forced.AppliedCorrections);
            foreach (var plain in new[] { await Run(false), await Run(null) })
            {
                Assert.Equal((0, false), (plain.TotalHits, plain.TypoTolerancePreview));
                Assert.Empty(plain.AppliedCorrections);
            }

            // Saved on (another editor's save after the page loaded): forcing on is no longer a preview, and absent follows the saved state.
            row.TypoEnabled = true;
            rows.Set(row);
            var version = Assert.Single(rows.Get().WhereEquals(nameof(IndexSettingsInfo.IndexName), index).ToList()).LastModified;
            Assert.True((await tester.ConfigureTemplateProperties(new QueryTesterClientProperties())).TypoToleranceEnabled);
            foreach (var on in new[] { await Run(true), await Run(null) })
            {
                Assert.Equal((1, false), (on.TotalHits, on.TypoTolerancePreview));
                Assert.Equal([new QueryTesterCorrection("runnig", "running")], on.AppliedCorrections);
            }

            var off = await Run(false);
            Assert.Equal((0, false), (off.TotalHits, off.TypoTolerancePreview));
            Assert.Empty(off.AppliedCorrections);

            // The tester wrote nothing.
            var after = Assert.Single(rows.Get().WhereEquals(nameof(IndexSettingsInfo.IndexName), index).ToList());
            Assert.Equal(((bool?)true, version), (after.TypoEnabled, after.LastModified));
        }
        finally
        {
            SettingsCleanup();
        }
    }

    [Fact]
    public async Task TypoFailureAndCorrections_AreCopiedFromTheResponse_AndAnOldClientKeepsTheSavedState()
    {
        var response = new SuiteSearchResponse([], 0, [], TimeSpan.Zero) with
        {
            TypoToleranceFailed = true,
            AppliedCorrections = [new SuiteAppliedCorrection("shoees", "shoes"), new SuiteAppliedCorrection("runnig", "running")],
        };
        var tester = new QueryTesterPage(new SingleIndex(), new ServiceCollection().AddSingleton(BuiltInRuleTypes).BuildServiceProvider(), new FixedResponse(response), null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id };

        var result = (await tester.Search(new QueryTesterArguments { Query = "shoees runnig" })).Result;

        Assert.True(result.TypoToleranceFailed);
        Assert.False(result.TypoTolerancePreview);
        Assert.Equal([new QueryTesterCorrection("shoees", "shoes"), new QueryTesterCorrection("runnig", "running")], result.AppliedCorrections);

        // An old client sends no ApplyTypoTolerance: the request keeps the index's saved state, and no override is set.
        Assert.Null(new QueryTesterArguments().ApplyTypoTolerance);
        Assert.True(QueryTesterPage.Request(new QueryTesterArguments(), "shop").ApplyTypoTolerance);
        Assert.True(QueryTesterPage.Request(new QueryTesterArguments { ApplyTypoTolerance = true }, "shop").ApplyTypoTolerance);
        Assert.False(QueryTesterPage.Request(new QueryTesterArguments { ApplyTypoTolerance = false }, "shop").ApplyTypoTolerance);
    }

    [Fact]
    public async Task DidYouMeanAndItsFailure_AreCopiedFromTheResponse_WithTheSourceNamedForTheClient()
    {
        var found = await Run(new SuiteSearchResponse([], 0, [], TimeSpan.Zero) with { DidYouMean = new SuiteDidYouMean("coffee mug", SuiteDidYouMeanSource.PopularSearch) });
        var fromIndex = await Run(new SuiteSearchResponse([], 0, [], TimeSpan.Zero) with { DidYouMean = new SuiteDidYouMean("coffee mug", SuiteDidYouMeanSource.IndexTerms) });
        var failed = await Run(new SuiteSearchResponse([], 0, [], TimeSpan.Zero) with { DidYouMeanFailed = true });
        var none = await Run(new SuiteSearchResponse([], 0, [], TimeSpan.Zero));

        Assert.Equal((new QueryTesterDidYouMean("coffee mug", "popularSearch"), false), (found.DidYouMean, found.DidYouMeanFailed));
        Assert.Equal(new QueryTesterDidYouMean("coffee mug", "indexTerms"), fromIndex.DidYouMean);
        Assert.Equal(((QueryTesterDidYouMean?)null, true), (failed.DidYouMean, failed.DidYouMeanFailed));
        Assert.Equal(((QueryTesterDidYouMean?)null, false), (none.DidYouMean, none.DidYouMeanFailed));

        static async Task<QueryTesterResult> Run(SuiteSearchResponse response) =>
            (await new QueryTesterPage(new SingleIndex(), new ServiceCollection().AddSingleton(BuiltInRuleTypes).BuildServiceProvider(), new FixedResponse(response), null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id }
                .Search(new QueryTesterArguments { Query = "cofee mug" })).Result;
    }

    // Bug: assumed access values are dropped on the way to the search, or ones it cannot take end in a server error instead of a message.
    [Fact]
    public async Task AssumedAccess_ReachesTheSearch_AndAnInvalidDateIsRefusedWithAMessage()
    {
        var search = new RecordingSearch();
        var tester = new QueryTesterPage(new SingleIndex(), new ServiceCollection().AddSingleton(BuiltInRuleTypes).BuildServiceProvider(), search, null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id };

        Assert.Null((await tester.Search(new QueryTesterArguments { Query = "winter", AssumedAccess = [new() { Field = "Audience", Values = ["trade", " "] }] })).Result.Error);
        var assumed = Assert.Single(search.Last!.AssumedAccess!);
        Assert.Equal(("Audience", "trade"), (assumed.Field, Assert.Single(assumed.Values)));

        Assert.Contains("Published", (await tester.Search(new QueryTesterArguments { Query = "winter", AssumedAccess = [new() { Field = "Published", To = "soon" }] })).Result.Error);
    }

    // Bug: a language the index does not list is searched as every language, so other languages' hits show as if limited to it.
    [Fact]
    public async Task Language_LimitsTheSearchToTheIndexsSpellingOfIt_AndALanguageTheIndexDoesNotListIsRefused()
    {
        var search = new RecordingSearch();
        var tester = new QueryTesterPage(new SingleIndex(languages: ["en", "de-DE"]), new ServiceCollection().AddSingleton(BuiltInRuleTypes).BuildServiceProvider(), search, null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id };

        Assert.Null((await tester.Search(new QueryTesterArguments { Query = "kaffee", LanguageName = "DE-de" })).Result.Error);
        Assert.Equal("de-DE", search.Last?.LanguageName);
        Assert.Null((await tester.Search(new QueryTesterArguments { Query = "kaffee" })).Result.Error);
        Assert.Null(search.Last?.LanguageName);

        search.Last = null;
        Assert.Equal("This index does not hold the language \"fr\".", (await tester.Search(new QueryTesterArguments { Query = "kaffee", LanguageName = "fr" })).Result.Error);
        Assert.Null(search.Last);
    }

    /// <summary>Keeps the last request and answers every search with no hits.</summary>
    private sealed class RecordingSearch : ISuiteSearchService
    {
        public SuiteSearchRequest? Last { get; set; }

        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
        {
            Last = request;
            return Task.FromResult(new SuiteSearchResponse([], 0, [], TimeSpan.Zero));
        }
    }

    /// <summary>Runs every search against one in-memory index through a real search service.</summary>
    private sealed class InMemorySearch(SuiteSearchService service, IndexSearcher searcher, Analyzer analyzer) : ISuiteSearchService
    {
        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(service.SearchWithRules(request, executor => executor.Search(request, analyzer, searcher)));
    }

    /// <summary>Returns the same response to every search.</summary>
    private sealed class FixedResponse(SuiteSearchResponse response) : ISuiteSearchService
    {
        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default) => Task.FromResult(response);
    }

    private static IndexSearcher Searcher(Analyzer analyzer, params string[] titles)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)))
        {
            foreach (string title in titles)
            {
                writer.AddDocument(
                [
                    new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                    new TextField("Title", title, Field.Store.YES),
                ]);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    private static ContactGroupInfo Group(string name, string displayName, bool recipientList) => new()
    {
        ContactGroupName = Prefix + name,
        ContactGroupDisplayName = displayName,
        ContactGroupIsRecipientList = recipientList,
        ContactGroupEnabled = true,
    };

    /// <summary>Grants Manage rules and denies every other permission.</summary>
    private sealed class RulesOnly : IUIPermissionEvaluator
    {
        public Task<UIPermissionEvaluationResult> Evaluate(string permission) =>
            Task.FromResult(new UIPermissionEvaluationResult(permission == SiteSearchPermissions.MANAGE_RULES));
    }

    private static void Cleanup() => Execute($"DELETE FROM OM_ContactGroup WHERE ContactGroupName LIKE '{Prefix}%'");
}
