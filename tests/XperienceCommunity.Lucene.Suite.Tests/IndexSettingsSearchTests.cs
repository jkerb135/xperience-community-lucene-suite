using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class IndexSettingsSearchTests
{
    private const string Index = "indexsettings-search";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly Guid Machine = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid Grinder = Guid.Parse("dddddddd-0000-0000-0000-000000000002");
    private static readonly Guid Decaf = Guid.Parse("dddddddd-0000-0000-0000-000000000003");

    [DatabaseFact]
    public void SavedFieldWeights_ReplaceTheAppsettingsFields_AndChangeTheRanking_UntilTheRowIsDeleted()
    {
        var (infos, provider) = Setup(AppsettingsOptions());
        try
        {
            Assert.Equal([Machine], Hits(provider, AppsettingsOptions(), "espresso"));
            Assert.Equal([Decaf], Hits(provider, AppsettingsOptions(), "decaf"));

            var row = new IndexSettingsInfo { IndexName = Index, FieldWeights = """{"Summary":5,"Title":1}""" };
            infos.Set(row);

            // Content is searched only through appsettings, so a saved list without it no longer finds "decaf".
            Assert.Equal([Grinder, Machine], Hits(provider, AppsettingsOptions(), "espresso"));
            Assert.Empty(Hits(provider, AppsettingsOptions(), "decaf"));

            infos.Delete(row);
            Assert.Equal([Machine], Hits(provider, AppsettingsOptions(), "espresso"));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void IndexWithSavedFieldWeights_ButNoAppsettingsEntry_IsSearchable()
    {
        var options = new SuiteSearchOptions();
        var (infos, provider) = Setup(options);
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = Index, FieldWeights = """{"Title":1}""" });

            Assert.Equal([Machine], Hits(provider, options, "espresso"));
        }
        finally
        {
            Cleanup();
        }
    }

    [Fact]
    public void IndexWithoutFieldsInEitherPlace_FailsNamingBoth()
    {
        var options = new SuiteSearchOptions();
        var service = Service(new FixedIndexSettings(options), options);
        var request = Request("espresso");

        var error = Assert.Throws<InvalidOperationException>(() => service.SearchWithRules(request, executor => executor.Search(request, Analyzer, BuildIndex())));

        Assert.Contains("Index settings in the admin", error.Message);
        Assert.Contains($"LuceneSuite:SearchFields[\"{Index}\"]", error.Message);
    }

    [DatabaseFact]
    public void SavedSynonymWeightAndMaxExpansions_WeightAndCapTheVariants()
    {
        var options = AppsettingsOptions();
        var (infos, provider) = Setup(options);
        var synonyms = new FixedSynonyms([new SynonymDefinition(1, Index, SynonymKind.TwoWay, null, ["coffee", "espresso", "grinder"])]);
        try
        {
            var defaults = new RecordingFactory(new DefaultSearchQueryFactory(Options.Create(options), provider));
            Run(Service(provider, options, synonyms, factory: defaults), Request("coffee"));
            Assert.Equal(["coffee", "espresso", "grinder"], defaults.Texts);
            Assert.Equal([1f, 0.8f, 0.8f], defaults.Queries.Select(query => query.Boost));

            infos.Set(new IndexSettingsInfo { IndexName = Index, SynonymWeight = 0.25, SynonymMaxExpansions = 1 });
            var saved = new RecordingFactory(new DefaultSearchQueryFactory(Options.Create(options), provider));
            var response = Run(Service(provider, options, synonyms, factory: saved), Request("coffee"));

            Assert.Equal(["coffee", "espresso"], saved.Texts);
            Assert.Equal([1f, 0.25f], saved.Queries.Select(query => query.Boost));
            Assert.Single(response.AppliedSynonyms);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void SavedMaxBoostFactor_IsTheMultiplierOfAFullStrengthBoost()
    {
        var options = AppsettingsOptions();
        var (infos, provider) = Setup(options);
        RuleDefinition[] rules =
        [
            new(1, Index, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "x", [], null)], new RuleActions([], [], [new RuleBoost("Title", "grinder", 100)], null)),
        ];
        try
        {
            Assert.InRange(BoostRatio(provider, options, rules), 9.9, 10.1);

            infos.Set(new IndexSettingsInfo { IndexName = Index, RuleMaxBoostFactor = 100 });

            Assert.InRange(BoostRatio(provider, options, rules), 99, 101);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void SavedFacetValuesPerDimension_CapsEachDimension()
    {
        var options = AppsettingsOptions();
        var (infos, provider) = Setup(options);
        try
        {
            Assert.Equal(["Coffee", "Tea", "Water"], FacetLabels(provider, options));

            infos.Set(new IndexSettingsInfo { IndexName = Index, FacetValuesPerDimension = 2 });

            Assert.Equal(["Coffee", "Tea"], FacetLabels(provider, options));
        }
        finally
        {
            Cleanup();
        }
    }

    [Fact]
    public void ProviderFailure_SearchesWithTheAppsettingsDefaults_AndLogsOneWarning()
    {
        var options = AppsettingsOptions();
        var logger = new RecordingLogger<IndexSettingsProvider>();
        var failing = new FailingIndexSettings(options, logger);
        var service = Service(failing, options);

        var first = Run(service, Request("espresso"));
        var second = Run(service, Request("decaf"));

        Assert.Equal([Machine], first.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal([Decaf], second.Hits.Select(hit => hit.ItemGuid!.Value));
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("could not read index settings", warning.Message);
        Assert.Contains(Index, warning.Message);
    }

    [Fact]
    public void HostRegisteredQueryFactory_IsKept_OtherwiseTheDefaultReadsIndexSettings()
    {
        var custom = new RecordingFactory(new DefaultSearchQueryFactory(Options.Create(AppsettingsOptions())));
        var withCustom = new ServiceCollection().AddSingleton<ISearchQueryFactory>(custom).AddLuceneSuite().BuildServiceProvider();

        Assert.Same(custom, withCustom.GetRequiredService<ISearchQueryFactory>());

        // The registered default asks the provider, so fields saved for an index without appsettings fields are searched.
        var saved = EffectiveIndexSettings.Defaults(new SuiteSearchOptions(), Index) with { FieldWeights = [new("Title", 2f)] };
        var withDefault = new ServiceCollection()
            .AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(new SuiteSearchOptions(), saved))
            .AddLuceneSuite()
            .BuildServiceProvider();
        var query = withDefault.GetRequiredService<ISearchQueryFactory>().Create(Index, "espresso", Analyzer);

        Assert.IsType<DefaultSearchQueryFactory>(withDefault.GetRequiredService<ISearchQueryFactory>());
        Assert.Equal("Title:espresso^2.0", query.ToString());
    }

    [Fact]
    public void ItemLookupTitleField_IsTheFirstEffectiveField()
    {
        var saved = EffectiveIndexSettings.Defaults(AppsettingsOptions(), Index) with { FieldWeights = [new("Summary", 1f), new("Title", 3f)] };

        Assert.Equal("Summary", new SuiteItemLookup(null!, null!, new FixedIndexSettings(AppsettingsOptions(), saved), null!).TitleField(Index));
        Assert.Equal("Title", new SuiteItemLookup(null!, null!, new FixedIndexSettings(AppsettingsOptions()), null!).TitleField(Index));
        Assert.Null(new SuiteItemLookup(null!, null!, new FixedIndexSettings(AppsettingsOptions()), null!).TitleField("no-fields"));
    }

    [Fact]
    public void DraftFieldWeights_FlipTheRankingForThatIndexOnly_AndDisposingRestoresTheSavedWeights()
    {
        var options = AppsettingsOptions();
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Assert.Equal([Machine], Hits(provider, options, "espresso"));

        using (IndexSettingsProvider.UseDraft(Index.ToUpperInvariant(), [new("Summary", 5f), new("Title", 1f)]))
        {
            Assert.Equal([Grinder, Machine], Hits(provider, options, "espresso"));
            Assert.Equal([new("Summary", 5f), new("Title", 1f)], provider.GetOrDefaults(Index).FieldWeights);

            // Another index in the same flow reads its saved settings; the draft changes nothing but the field weights.
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(options, "other-index"), provider.GetOrDefaults("other-index"));
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(options, Index) with { FieldWeights = [new("Summary", 5f), new("Title", 1f)] }, provider.Get(Index));
        }

        Assert.Equal([Machine], Hits(provider, options, "espresso"));
        Assert.Equal(EffectiveIndexSettings.Defaults(options, Index).FieldWeights, provider.Get(Index).FieldWeights);
    }

    [Fact]
    public async Task DraftFieldWeights_AreNotSeenByAnotherFlow_RunningAtTheSameTime()
    {
        var options = AppsettingsOptions();
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        using var draftActive = new ManualResetEventSlim();

        // Started before the scope, so it is a separate flow, as a concurrent request is.
        var other = Task.Run(() =>
        {
            draftActive.Wait(TimeSpan.FromSeconds(10));
            return provider.GetOrDefaults(Index).FieldWeights;
        });

        using (IndexSettingsProvider.UseDraft(Index, [new("Summary", 5f)]))
        {
            draftActive.Set();
            var seenElsewhere = await other;

            Assert.Equal(EffectiveIndexSettings.Defaults(options, Index).FieldWeights, seenElsewhere);
            Assert.Equal([new("Summary", 5f)], provider.GetOrDefaults(Index).FieldWeights);
        }
    }

    [Fact]
    public void DraftFieldWeights_AreRestoredWhenTheScopeIsLeftByAnException_AndApplyToTheFallbackDefaults()
    {
        var options = AppsettingsOptions();
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        var failing = new FailingIndexSettings(options, NullLogger<IndexSettingsProvider>.Instance);

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (IndexSettingsProvider.UseDraft(Index, [new("Summary", 5f)]))
            {
                Assert.Equal([new("Summary", 5f)], provider.GetOrDefaults(Index).FieldWeights);
                Assert.Equal([new("Summary", 5f)], failing.GetOrDefaults(Index).FieldWeights);
                throw new InvalidOperationException("search failed");
            }
        }));

        Assert.Equal(EffectiveIndexSettings.Defaults(options, Index).FieldWeights, provider.GetOrDefaults(Index).FieldWeights);
        Assert.Equal(EffectiveIndexSettings.Defaults(options, Index).FieldWeights, failing.GetOrDefaults(Index).FieldWeights);
    }

    [DatabaseFact]
    public void ADraftSearch_LeavesTheCachedSettingsAndTheRowUnchanged()
    {
        var (infos, provider) = Setup(AppsettingsOptions());
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = Index, FieldWeights = """{"Title":1}""" });
            var saved = provider.Get(Index);

            // A fresh cache entry is loaded inside the scope, so applying the draft inside the cache would store it.
            CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
            using (IndexSettingsProvider.UseDraft(Index, [new("Summary", 5f), new("Title", 1f)], typoEnabled: true))
            {
                Assert.Equal([Grinder, Machine], Hits(provider, AppsettingsOptions(), "espresso"));
                Assert.True(provider.Get(Index).Typos.Enabled);
            }

            SettingsAssert.Same(saved, provider.Get(Index));
            Assert.Equal([Machine], Hits(provider, AppsettingsOptions(), "espresso"));
            Assert.Equal("""{"Title":1}""", Assert.Single(infos.Get().WhereEquals(nameof(IndexSettingsInfo.IndexName), Index).ToList()).FieldWeights);
        }
        finally
        {
            Cleanup();
        }
    }

    [Fact]
    public async Task QueryTesterDraft_WithAnUnknownField_ReturnsTheMessage_AndRunsNoSearch()
    {
        var search = new RefusingSearch();
        var tester = Tester(search, new DefaultSearchQueryFactory(Options.Create(AppsettingsOptions()), new FixedIndexSettings(AppsettingsOptions())), TestIndexes.Searcher(("Title", "x"), ("Summary", "x")));

        var unknown = (await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = """{"Title":2,"Body":1}""" })).Result;
        var invalid = (await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = """{"Title":0}""" })).Result;
        var tooLong = (await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = new string(' ', QueryTesterPage.MaxDraftLength + 1) })).Result;

        Assert.Equal(("Row 2 (Body): Body is not a field of this index.", 0), (unknown.Error, unknown.Hits.Count));
        Assert.StartsWith("Row 1 (Title): Weight must be", invalid.Error, StringComparison.Ordinal);
        Assert.Equal(QueryTesterPage.DraftTooLongMessage, tooLong.Error);
        Assert.Equal(0, search.Calls);
    }

    [Fact]
    public async Task QueryTesterDraft_OnAnUnreadableIndex_GetsTheRebuildMessage_AndRunsNoSearch()
    {
        var search = new RefusingSearch();
        var tester = Tester(search, new DefaultSearchQueryFactory(Options.Create(AppsettingsOptions()), new FixedIndexSettings(AppsettingsOptions())), searcher: null);

        var result = (await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = """{"Title":2}""" })).Result;

        Assert.Equal(IndexSettingsEditMapping.RebuildMessage, result.Error);
        Assert.Equal(0, search.Calls);
    }

    [Fact]
    public async Task QueryTesterDraft_WithAHostQueryFactory_IsRefused_AndRunsNoSearch()
    {
        var search = new RefusingSearch();
        foreach (var factory in new ISearchQueryFactory[] { new RecordingFactory(new DefaultSearchQueryFactory(Options.Create(AppsettingsOptions()))), new DefaultSearchQueryFactory(Options.Create(AppsettingsOptions())) })
        {
            var tester = Tester(search, factory, TestIndexes.Searcher(("Title", "x")));

            var result = (await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = """{"Title":2}""" })).Result;

            Assert.Equal(QueryTesterPage.DraftFactoryMessage, result.Error);
        }

        Assert.Equal(0, search.Calls);
    }

    [Fact]
    public async Task QueryTesterDraft_SearchesWithTheDraft_OnlyForThatSearch()
    {
        var options = AppsettingsOptions();
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        var search = new ProviderReadingSearch(provider);
        var tester = Tester(search, new DefaultSearchQueryFactory(Options.Create(options), provider), TestIndexes.Searcher(("Title", "x"), ("Summary", "x")));

        await tester.Search(new QueryTesterArguments { Query = "espresso", DraftFieldWeights = """{"Summary":5,"Title":1}""" });
        await tester.Search(new QueryTesterArguments { Query = "espresso" });

        Assert.Equal([[new("Summary", 5f), new("Title", 1f)], EffectiveIndexSettings.Defaults(options, Index).FieldWeights], search.Seen);
    }

    private static QueryTesterPage Tester(ISuiteSearchService search, ISearchQueryFactory factory, IndexSearcher? searcher)
    {
        var services = new ServiceCollection()
            .AddSingleton(factory)
            .AddSingleton(new IndexFieldCatalog(new FakeLuceneSearch(searcher), NullLogger<IndexFieldCatalog>.Instance))
            .BuildServiceProvider();
        return new QueryTesterPage(new SingleIndex(), services, search, null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id };
    }

    private static Guid[] Hits(IndexSettingsProvider provider, SuiteSearchOptions options, string query) =>
        [.. Run(Service(provider, options), Request(query)).Hits.Select(hit => hit.ItemGuid!.Value)];

    private static SuiteSearchResponse Run(SuiteSearchService service, SuiteSearchRequest request) =>
        service.SearchWithRules(request, executor => executor.Search(request, Analyzer, BuildIndex()));

    /// <summary>Score of the boosted grinder document over the unboosted machine document; both match "x" equally.</summary>
    private static double BoostRatio(IndexSettingsProvider provider, SuiteSearchOptions options, RuleDefinition[] rules)
    {
        var hits = Run(Service(provider, options, rules: new FixedRules(rules)), Request("x")).Hits;
        return hits.Single(hit => hit.ItemGuid == Grinder).Score / hits.Single(hit => hit.ItemGuid == Machine).Score;
    }

    private static string[] FacetLabels(IndexSettingsProvider provider, SuiteSearchOptions options)
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            foreach (string category in new[] { "Coffee", "Coffee", "Coffee", "Tea", "Tea", "Water" })
            {
                var document = Document(Guid.NewGuid(), "drink", "drink", "drink");
                document.Add(new FacetField("Category", category));
                writer.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        var drillSideways = new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory));
        var request = Request("drink");
        var response = Service(provider, options).SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher, drillSideways, config));
        return [.. response.Facets.Single(facet => facet.Dimension == "Category").Values.Select(value => value.Label)];
    }

    private static SuiteSearchService Service(IndexSettingsProvider provider, SuiteSearchOptions options, SynonymProvider? synonyms = null, RuleProvider? rules = null, ISearchQueryFactory? factory = null) =>
        new(
            null!,
            null!,
            null!,
            factory ?? new DefaultSearchQueryFactory(Options.Create(options), provider),
            provider,
            rules ?? new FixedRules([]),
            synonyms ?? FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System,
            NullLogger<SuiteSearchService>.Instance);

    private static SuiteSearchRequest Request(string query) => new() { IndexName = Index, Query = query, TrackAnalytics = false };

    private static SuiteSearchOptions AppsettingsOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f, ["Content"] = 1f };
        return options;
    }

    private static (IInfoProvider<IndexSettingsInfo> Infos, IndexSettingsProvider Provider) Setup(SuiteSearchOptions options)
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        Cleanup();
        var infos = services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        return (infos, new IndexSettingsProvider(infos, services.GetRequiredService<IProgressiveCache>(), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance));
    }

    private static void Cleanup()
    {
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}'");
        CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
    }

    private static IndexSearcher BuildIndex()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(Document(Machine, "espresso machine", "grinder", "x"));
            writer.AddDocument(Document(Grinder, "grinder", "espresso", "x"));
            writer.AddDocument(Document(Decaf, "tea", "tea", "decaf x"));
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    private static Document Document(Guid guid, string title, string summary, string content) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
        new TextField("Summary", summary, Field.Store.YES),
        new TextField("Content", content, Field.Store.YES),
    ];

    /// <summary>Delegates to <paramref name="inner"/> and records every text and the query it returned.</summary>
    private sealed class RecordingFactory(ISearchQueryFactory inner) : ISearchQueryFactory
    {
        public List<string> Texts { get; } = [];

        public List<Query> Queries { get; } = [];

        public Query Create(string indexName, string queryText, Analyzer analyzer)
        {
            var query = inner.Create(indexName, queryText, analyzer);
            Texts.Add(queryText);
            Queries.Add(query);
            return query;
        }
    }
}

/// <summary>Index settings provider returning fixed settings, or the appsettings defaults when none are given; reads no database.</summary>
internal sealed class FixedIndexSettings(SuiteSearchOptions options, EffectiveIndexSettings? settings = null)
    : IndexSettingsProvider(null!, null!, Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance)
{
    public override EffectiveIndexSettings Get(string indexName) => settings ?? EffectiveIndexSettings.Defaults(options, indexName);
}

/// <summary>Compares effective settings by value: the record compares its field weights list by reference.</summary>
internal static class SettingsAssert
{
    public static void Same(EffectiveIndexSettings expected, EffectiveIndexSettings actual)
    {
        Assert.Equal(expected.FieldWeights, actual.FieldWeights);
        Assert.Equal(expected with { FieldWeights = [] }, actual with { FieldWeights = [] });
    }
}

/// <summary>A progressive cache already holding the appsettings-only settings of every index, so the provider reads no database.</summary>
internal sealed class SavedSettingsCache(SuiteSearchOptions options, IndexSettingsValues? saved = null) : IProgressiveCache
{
    public T Load<T>(Func<CacheSettings, T> loadDataFunc, CacheSettings settings) =>
        (T)(object)IndexSettingsProvider.Merge(saved, EffectiveIndexSettings.Defaults(options, (string)settings.CacheItemNameParts.Cast<object>().Last())).Settings;

    public Task<T> LoadAsync<T>(Func<CacheSettings, Task<T>> loadDataFuncAsync, CacheSettings settings) => throw new NotSupportedException();

    public Task<T> LoadAsync<T>(Func<CacheSettings, CancellationToken, Task<T>> loadDataFuncAsync, CacheSettings settings, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Counts searches and fails each one: the code under test must not search.</summary>
internal sealed class RefusingSearch : ISuiteSearchService
{
    public int Calls { get; private set; }

    public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
    {
        Calls++;
        throw new NotSupportedException("no search expected");
    }
}

/// <summary>Records the field weights each search would use, read as the built-in query factory reads them.</summary>
internal sealed class ProviderReadingSearch(IndexSettingsProvider provider) : ISuiteSearchService
{
    public List<IReadOnlyList<KeyValuePair<string, float>>> Seen { get; } = [];

    public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
    {
        Seen.Add(provider.GetOrDefaults(request.IndexName).FieldWeights);
        return Task.FromResult(new SuiteSearchResponse([], 0, [], TimeSpan.Zero));
    }
}

/// <summary>Resolves only <see cref="Id"/>, as an index named like the search tests' index.</summary>
internal sealed class SingleIndex(string name = "indexsettings-search", Type? strategy = null, IEnumerable<string>? languages = null) : ILuceneIndexManager
{
    public const int Id = 44;

    public LuceneIndex? GetIndex(int identifier) => identifier == Id ? TestIndexes.Named(name, strategy, languages: languages) : null;

    public LuceneIndex? GetIndex(string indexName) => throw new NotSupportedException();

    public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

    public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

    public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
}

/// <summary>Index settings provider whose every read fails, as when the database is down.</summary>
internal sealed class FailingIndexSettings(SuiteSearchOptions options, ILogger<IndexSettingsProvider> logger)
    : IndexSettingsProvider(null!, null!, Options.Create(options), TimeProvider.System, logger)
{
    public override EffectiveIndexSettings Get(string indexName) => throw new InvalidOperationException("database down");
}
