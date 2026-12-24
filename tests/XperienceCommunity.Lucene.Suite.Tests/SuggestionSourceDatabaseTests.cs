using System.Globalization;
using System.Runtime.CompilerServices;

using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SuggestionSourceDatabaseTests
{
    private const string Index = "suggest-test";
    private const string OtherIndex = "suggest-other";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2030-04-01T12:00:00Z", CultureInfo.InvariantCulture);

    [DatabaseFact]
    public async Task Candidates_AreSurfacedTextsOfTheWindow_WithoutDeadEndsPlaceholdersBrowseOrOther()
    {
        await LeaveTestContext();
        Seed(Index);
        var source = Source(cacheMinutes: 0);

        Assert.Equal((new DateOnly(2030, 1, 1), new DateOnly(2030, 3, 31)), source.Window(new SuiteSuggestionOptions()));
        Assert.Equal(["coffee mostly", "coffee acme", "coffee inside", "best coffee"], await source.SuggestAsync(Index, "Coffee"));
        Assert.Equal(["coffee mostly", "coffee acme"], await source.SuggestAsync(Index.ToUpperInvariant(), "coffee", 2));
        Assert.Empty(await source.SuggestAsync(Index, "email"));
        Assert.Empty(await source.SuggestAsync(Index, "number"));

        // The cap is applied in SQL to the most searched eligible texts.
        Assert.Equal(["coffee mostly", "coffee acme"], await Source(cacheMinutes: 0, maxCandidates: 2).SuggestAsync(Index, "coffee"));
    }

    // Bug: suggestions sum the segment rows stored beside the all-searches rows, so texts below the search threshold are suggested.
    [DatabaseFact]
    public async Task Candidates_CountAllSearchesOnce_WhenSegmentRowsAreStoredToo()
    {
        await LeaveTestContext();
        Seed(Index);
        var before = await Source(cacheMinutes: 0).SuggestAsync(Index, "coffee", 20);

        RollupDb.CopyAsSegment(5);
        RollupDb.CopyAsSegment(6);
        RollupDb.CopyAsSegment(7);

        Assert.Equal(before, await Source(cacheMinutes: 0).SuggestAsync(Index, "coffee", 20));
    }

    [DatabaseFact]
    public async Task EverySuggestion_IsANamedQueryOfTheReports_ForTheSameDays()
    {
        await LeaveTestContext();
        Seed(Index);
        var source = Source(cacheMinutes: 0);
        var (from, to) = source.Window(new SuiteSuggestionOptions());
        var reports = new SearchReportService(
            KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
            KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>(),
            RollupDb.Store(),
            Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()),
            new ManualClock(Now));

        var named = reports.Queries(Index, from, to, QuerySort.Searches, 0, 200).Rows.Select(row => row.QueryText).ToList();
        var suggested = await source.SuggestAsync(Index, "coffee", 20);

        Assert.NotEmpty(suggested);
        Assert.All(suggested, text => Assert.Contains(text, named));
        // Surfaced over all kept days, so the report names it, but too few searches inside the window for public suggestions.
        Assert.Contains("coffee edge", named);
        Assert.DoesNotContain("coffee edge", suggested);
    }

    [DatabaseFact]
    public async Task ExactAndWordBlocks_RemoveTheirCandidates()
    {
        await LeaveTestContext();
        Seed(Index);
        var blocks = KenticoServices.Value.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>();
        blocks.Set(Block(Index, "Coffee  Mostly!", BlockedSuggestionInfo.MatchModeExact));
        blocks.Set(Block(Index, "ACME", BlockedSuggestionInfo.MatchModeWord));
        blocks.Set(Block(OtherIndex, "inside", BlockedSuggestionInfo.MatchModeWord));
        try
        {
            Assert.Equal(["coffee inside", "best coffee"], await Source(cacheMinutes: 0).SuggestAsync(Index, "coffee"));
        }
        finally
        {
            CleanupBlocks(Index, OtherIndex);
        }
    }

    [DatabaseFact]
    public async Task DidYouMean_ProposesFromTheSameDatabaseCandidates_AsSuggestions()
    {
        await LeaveTestContext();
        Seed(Index);
        var source = Source(cacheMinutes: 0);

        // Candidates come from the database through the same cached load as SuggestAsync; the index only counts that each finds more than the typed text.
        Assert.Equal(new SuiteDidYouMean("coffee acme", SuiteDidYouMeanSource.PopularSearch), await source.DidYouMeanAsync(Index, "Cofee acme"));
        Assert.Equal(new SuiteDidYouMean("coffee mostly", SuiteDidYouMeanSource.PopularSearch), await source.DidYouMeanAsync(Index.ToUpperInvariant(), "coffee mostli"));
    }

    // Bug: searches recorded under an excluded source (a chat assistant's whole questions) become suggestions or Did-you-mean corrections shown
    // to every visitor, or their days push another source's searches over the surfacing threshold.
    [DatabaseFact]
    public async Task AnExcludedSource_NeverFeedsSuggestionsOrDidYouMean_NorCountsTowardTheThresholds()
    {
        await LeaveTestContext();
        Seed(Index);
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            Row("2030-02-01", "coffee chat", 10, index: Index, source: "Burl"),
            Row("2030-02-02", "coffee chat", 10, index: Index, source: "Burl"),
            Row("2030-02-01", "coffee api", 10, index: Index, source: "/api/search"),
            Row("2030-02-02", "coffee api", 10, index: Index, source: "/api/search"),
            // Enough page searches, but on one day: only the excluded source's day would surface it.
            Row("2030-02-01", "coffee mixed", 6, index: Index),
            Row("2030-02-02", "coffee mixed", 5, index: Index, source: "Burl"),
        ]);

        var excluding = Source(cacheMinutes: 0, excludedSources: [" burl "]);
        var suggested = await excluding.SuggestAsync(Index, "coffee", 20);

        Assert.Contains("coffee api", suggested);
        Assert.Contains("coffee acme", suggested);
        Assert.DoesNotContain("coffee chat", suggested);
        Assert.DoesNotContain("coffee mixed", suggested);
        var popular = new SuiteDidYouMean("coffee chat", SuiteDidYouMeanSource.PopularSearch);
        Assert.NotEqual(popular, await excluding.DidYouMeanAsync(Index, "cofee chat"));

        var everySource = Source(cacheMinutes: 0);
        Assert.Contains("coffee chat", await everySource.SuggestAsync(Index, "coffee", 20));
        Assert.Contains("coffee mixed", await everySource.SuggestAsync(Index, "coffee", 20));
        Assert.Equal(popular, await everySource.DidYouMeanAsync(Index, "cofee chat"));
    }

    [DatabaseFact]
    public async Task Candidates_AreCachedPerIndex_ButABlocklistChangeAppliesAtOnce()
    {
        await LeaveTestContext();
        // A fresh index name, so no earlier test's cache entry is reused.
        string index = "suggest-cache-" + Guid.NewGuid().ToString("N");
        Seed(index);
        var source = Source(cacheMinutes: 60);
        var blocks = KenticoServices.Value.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>();
        try
        {
            Assert.Contains("coffee acme", await source.SuggestAsync(index, "coffee"));

            // SearchDaily is written in bulk without touching any dependency: the cached candidates stay until they expire.
            KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
                [Row("2030-03-01", "coffee late", 50, index: index), Row("2030-03-02", "coffee late", 50, index: index)]);
            Assert.DoesNotContain("coffee late", await source.SuggestAsync(index, "coffee"));

            var block = Block(index, "acme", BlockedSuggestionInfo.MatchModeWord);
            blocks.Set(block);
            Assert.DoesNotContain("coffee acme", await source.SuggestAsync(index, "coffee"));

            blocks.Delete(block);
            Assert.Contains("coffee acme", await source.SuggestAsync(index, "coffee"));
        }
        finally
        {
            CleanupBlocks(index);
        }
    }

    [DatabaseFact]
    public async Task ALanguage_SuggestsItsOwnSearches_RankedAndFilteredByItsOwnCounts_AndNoLanguageSuggestsEverySearch()
    {
        await LeaveTestContext();
        SeedLanguages(Index);
        var source = Source(cacheMinutes: 0);

        Assert.Equal(["tea green", "tea dust", "tea black"], await source.SuggestAsync(Index, "tea", languageName: "en"));
        Assert.Equal(["tea black", "tea chai", "tea green"], await source.SuggestAsync(Index, "tea", languageName: "DE"));
        // Every language's counts together, and searches recorded without a language, which no language is offered.
        Assert.Equal(["tea black", "tea green", "tea dust", "tea nolang", "tea chai", "tea mint"], await source.SuggestAsync(Index, "tea"));
    }

    [DatabaseFact]
    public async Task ALanguageTheIndexDoesNotList_SuggestsNothing_AndCreatesNoCacheEntry()
    {
        await LeaveTestContext();
        // A fresh index name, so no earlier test's cache entry is found.
        string index = "suggest-lang-" + Guid.NewGuid().ToString("N");
        SeedLanguages(index);
        var source = Source(cacheMinutes: 60);

        Assert.Empty(await source.SuggestAsync(index, "tea", languageName: "fr"));
        Assert.Empty(await source.SuggestAsync(index, "tea", languageName: " "));
        Assert.Null(await source.DidYouMeanAsync(index, "tea gren", languageName: "fr"));
        Assert.False(Cached(index, "fr"));

        Assert.NotEmpty(await source.SuggestAsync(index, "tea", languageName: "de"));
        Assert.True(Cached(index, "de"));
    }

    [DatabaseFact]
    public async Task UnknownIndex_NullOrLongInput_AreEmpty_AndNothingIsRecorded()
    {
        await LeaveTestContext();
        Seed(Index);
        var source = Source(cacheMinutes: 0);

        Assert.Empty(await source.SuggestAsync("unknown-index", "coffee"));
        Assert.Empty(await source.SuggestAsync(string.Empty, "coffee"));
        Assert.Empty(await source.SuggestAsync(Index, null));
        Assert.Empty(await source.SuggestAsync(Index, "c"));
        Assert.Empty(await source.SuggestAsync(Index, "coffee" + new string(' ', ISuiteSuggestions.MaxInputLength)));
        Assert.NotEmpty(await source.SuggestAsync(Index, "coffee" + new string(' ', ISuiteSuggestions.MaxInputLength - 6)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => source.SuggestAsync(Index, "coffee", 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => source.SuggestAsync(Index, "coffee", 21));

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchInteraction"));
    }

    [DatabaseFact]
    public async Task IndexSettings_SetTheDefaultMaxResultsAndTheMinInputLength_ButAnExplicitMaxResultsWins()
    {
        await LeaveTestContext();
        Seed(Index);
        var services = KenticoServices.Value;
        var infos = services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        var provider = new IndexSettingsProvider(
            infos,
            services.GetRequiredService<IProgressiveCache>(),
            Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()),
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<IndexSettingsProvider>.Instance);
        var source = Source(cacheMinutes: 0, indexSettings: provider);
        CleanupIndexSettings();
        try
        {
            Assert.Equal(4, (await source.SuggestAsync(Index, "coffee")).Count);
            Assert.NotEmpty(await source.SuggestAsync(Index, "cof"));

            infos.Set(new IndexSettingsInfo { IndexName = Index, SuggestionMaxResults = 3, SuggestionMinInputLength = 4 });

            Assert.Equal(["coffee mostly", "coffee acme", "coffee inside"], await source.SuggestAsync(Index, "coffee"));
            Assert.Empty(await source.SuggestAsync(Index, "cof"));
            Assert.Equal(3, (await source.SuggestAsync(Index, "coff")).Count);
            Assert.Equal(4, (await source.SuggestAsync(Index, "coffee", 4)).Count);
            Assert.Single(await source.SuggestAsync(Index, "coffee", 1));
        }
        finally
        {
            CleanupIndexSettings();
        }
    }

    [DatabaseFact]
    public async Task IndexSettingsFailure_SuggestsWithTheAppsettingsDefaults()
    {
        await LeaveTestContext();
        Seed(Index);
        var logger = new RecordingLogger<IndexSettingsProvider>();
        var source = Source(cacheMinutes: 0, indexSettings: new FailingIndexSettings(new SuiteSearchOptions(), logger));

        Assert.Equal(["coffee mostly", "coffee acme", "coffee inside", "best coffee"], await source.SuggestAsync(Index, "coffee"));
        Assert.Empty(await source.SuggestAsync(Index, "c"));
        Assert.Single(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    // Bug: curated texts do not come first in their order, their popular copy shows twice, the blocklist loses, a disabled one is offered, or
    // maximum results counts the popular part only.
    [DatabaseFact]
    public async Task Curated_ComeFirstInTheirOrder_WithoutTheirPopularCopy_AndTheBlocklistWins()
    {
        await LeaveTestContext();
        Seed(Index);
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        CleanupCurated(Index);
        curated.Set(Curated(Index, "coffee zeta", 1));
        curated.Set(Curated(Index, "COFFEE ACME!", 2));
        curated.Set(Curated(Index, "coffee blocked", 0));
        curated.Set(Curated(Index, "coffee off", 0, enabled: false));
        KenticoServices.Value.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>().Set(Block(Index, "Coffee blocked", BlockedSuggestionInfo.MatchModeExact));
        try
        {
            var source = Source(cacheMinutes: 0);

            Assert.Equal(["coffee zeta", "COFFEE ACME!", "coffee mostly", "coffee inside", "best coffee"], await source.SuggestAsync(Index, "coffee"));
            Assert.Equal(["coffee zeta", "COFFEE ACME!"], await source.SuggestAsync(Index, "coffee", 2));
            Assert.Empty(await source.SuggestAsync(Index, "c"));
            // Did you mean needs search counts, so it never proposes a curated text.
            Assert.Null(await source.DidYouMeanAsync(Index, "coffee zetta"));
        }
        finally
        {
            CleanupCurated(Index);
            CleanupBlocks(Index);
        }
    }

    // Bug: a language gets another language's texts, misses those for every language, or shows a text stored for both twice.
    [DatabaseFact]
    public async Task ALanguage_GetsItsOwnAndEveryLanguagesCurated_EachTextOnce_AndNoLanguageGetsThemAll()
    {
        await LeaveTestContext();
        Seed(Index);
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        CleanupCurated(Index);
        curated.Set(Curated(Index, "tea all", 1));
        curated.Set(Curated(Index, "tea english", 2, "en"));
        curated.Set(Curated(Index, "tea german", 3, "de"));
        curated.Set(Curated(Index, "Tea All!", 4, "en"));
        try
        {
            var source = Source(cacheMinutes: 0);

            Assert.Equal(["tea all", "tea english"], await source.SuggestAsync(Index, "tea", languageName: "EN"));
            Assert.Equal(["tea all", "tea german"], await source.SuggestAsync(Index, "tea", languageName: "de"));
            Assert.Equal(["tea all", "tea english", "tea german"], await source.SuggestAsync(Index, "tea"));
            Assert.Empty(await source.SuggestAsync(Index, "tea", languageName: "fr"));
        }
        finally
        {
            CleanupCurated(Index);
        }
    }

    // Bug: an early return when the index has no searches hides the curated list.
    [DatabaseFact]
    public async Task AnIndexWithoutSearches_StillSuggestsItsCurated()
    {
        await LeaveTestContext();
        string index = "suggest-empty-" + Guid.NewGuid().ToString("N");
        KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>().Set(Curated(index, "gift cards", 1));
        try
        {
            Assert.Equal(["gift cards"], await Source(cacheMinutes: 60).SuggestAsync(index, "gift"));
        }
        finally
        {
            CleanupCurated(index);
        }
    }

    // Bug: a saved change waits for the cache to expire on some instance.
    [DatabaseFact]
    public async Task CachedCurated_AreClearedByAnAdd_AnEdit_AReorder_AndADelete()
    {
        await LeaveTestContext();
        string index = "suggest-curated-" + Guid.NewGuid().ToString("N");
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        var source = Source(cacheMinutes: 60);
        var first = Curated(index, "gift cards", 1);
        curated.Set(first);
        try
        {
            Assert.Equal(["gift cards"], await source.SuggestAsync(index, "gift"));

            var second = Curated(index, "gift boxes", 2);
            curated.Set(second);
            Assert.Equal(["gift cards", "gift boxes"], await source.SuggestAsync(index, "gift"));

            first.Text = "gift wrap";
            first.MatchKey = "gift wrap";
            curated.Set(first);
            Assert.Equal(["gift wrap", "gift boxes"], await source.SuggestAsync(index, "gift"));

            first.SortOrder = 2;
            second.SortOrder = 1;
            curated.Set(first);
            curated.Set(second);
            Assert.Equal(["gift boxes", "gift wrap"], await source.SuggestAsync(index, "gift"));

            curated.Delete(second);
            Assert.Equal(["gift wrap"], await source.SuggestAsync(index, "gift"));
        }
        finally
        {
            CleanupCurated(index);
        }
    }

    // Bug: the endpoint drops or reorders curated texts, or answers in another language.
    [DatabaseFact]
    public async Task TheEndpoint_ReturnsCuratedFirst_AsAStringArray_InThePagesLanguage()
    {
        await LeaveTestContext();
        string index = "suggest-endpoint-" + Guid.NewGuid().ToString("N");
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        curated.Set(Curated(index, "gift cards", 2));
        curated.Set(Curated(index, "Geschenkgutschein gift", 1, "de"));
        curated.Set(Curated(index, "gift english", 0, "en"));
        try
        {
            await using var host = await SuiteSuggestEndpointTests.Host.Start(languages: ["en", "de"], source: Source(cacheMinutes: 0), index: index);

            var response = await SuiteSuggestEndpointTests.Get(host, $"/lucenesuite/suggest?index={index}&q=gift", "de");

            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(["Geschenkgutschein gift", "gift cards"], System.Text.Json.JsonSerializer.Deserialize<string[]>(await response.Content.ReadAsStringAsync())!);
        }
        finally
        {
            CleanupCurated(index);
        }
    }

    // Bug: a CI/CD store and restore loses the order, or two rows with one order value come back in another order.
    [DatabaseFact]
    public async Task CuratedOrder_SurvivesACiStoreAndRestore_TiesByText()
    {
        await LeaveTestContext();
        string index = "suggest-ci-" + Guid.NewGuid().ToString("N");
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        curated.Set(Curated(index, "gift wrap", 1));
        curated.Set(Curated(index, "gift cards", 3));
        curated.Set(Curated(index, "gift boxes", 3, "de"));
        try
        {
            var stored = curated.Get().WhereEquals(nameof(CuratedSuggestionInfo.IndexName), index).ToList()
                .Select(info => CiSerialize(info).OuterXml).ToList();
            CleanupCurated(index);

            // Saved as a CI/CD restore saves: system fields off, so LastModified comes from the provider.
            using (new CMS.Base.CMSActionContext { UpdateSystemFields = false })
            {
                foreach (string xml in stored)
                {
                    var document = new System.Xml.XmlDocument();
                    document.LoadXml(xml);
                    CiDeserialize(document.DocumentElement!).Generalized.SetObject();
                }
            }

            Assert.Equal(["gift wrap", "gift boxes", "gift cards"], await Source(cacheMinutes: 0).SuggestAsync(index, "gift"));
        }
        finally
        {
            CleanupCurated(index);
        }
    }

    /// <summary>Writes an object as CI/CD does, with Kentico's own serializer, which is internal.</summary>
    /// <param name="info">The object to write.</param>
    /// <returns>The object's repository XML.</returns>
    private static System.Xml.XmlElement CiSerialize(BaseInfo info) =>
        (System.Xml.XmlElement)typeof(CMS.DataEngine.Serialization.SerializationExtensions)
            .GetMethod("Serialize", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [info, null, null])!;

    /// <summary>Reads an object back as CI/CD does, with Kentico's own deserializer, which is internal.</summary>
    /// <param name="element">The object's repository XML.</param>
    /// <returns>The object, not saved.</returns>
    private static BaseInfo CiDeserialize(System.Xml.XmlElement element)
    {
        var assembly = typeof(BaseInfo).Assembly;
        object factory = Activator.CreateInstance(assembly.GetType("CMS.DataEngine.Serialization.InfoDeserializerFactory", throwOnError: true)!, nonPublic: true)!;
        object deserializer = factory.GetType().GetMethod("Get")!.Invoke(factory, null)!;
        return (CMS.DataEngine.Serialization.DeserializationResult)assembly.GetType("CMS.DataEngine.Serialization.IInfoDeserializer", throwOnError: true)!
            .GetMethod("Deserialize")!.Invoke(deserializer, [element])!;
    }

    // Bug: a full index refuses a restored or code-written row, so a CI/CD restore loses suggestions; or more rows than the limit are suggested,
    // or another language reads past the index's first rows.
    [DatabaseFact]
    public async Task AFullIndex_StillSavesRestoredAndWrittenRows_AndReadsTakeItsFirstHundredInOrder()
    {
        await LeaveTestContext();
        string index = "suggest-full-" + Guid.NewGuid().ToString("N");
        var curated = KenticoServices.Value.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        try
        {
            // Places 2..101; texts run the other way, so an order by text alone would read other rows. The last place is German.
            curated.BulkInsert(Enumerable.Range(1, CuratedSuggestionInfo.MaxPerIndex)
                .Select(i => Curated(index, $"text {200 - i:000}", i + 1, i == CuratedSuggestionInfo.MaxPerIndex ? "de" : null)));

            using (new CMS.Base.CMSActionContext { UpdateSystemFields = false })
            {
                Curated(index, "text restored", 0).Generalized.SetObject();
            }

            curated.Set(Curated(index, "text written", 1000));
            Assert.Equal(CuratedSuggestionInfo.MaxPerIndex + 2, Scalar($"SELECT COUNT(*) FROM LuceneSuite_CuratedSuggestion WHERE IndexName = '{index}'"));

            var source = Source(cacheMinutes: 0);
            var expected = new[] { "text restored" }.Concat(Enumerable.Range(1, CuratedSuggestionInfo.MaxPerIndex - 1).Select(i => $"text {200 - i:000}")).ToList();
            Assert.Equal(expected, (await source.LoadCuratedAsync(index, null, CancellationToken.None)).Select(c => c.Text));
            Assert.Equal(expected, (await source.LoadCuratedAsync(index, "de", CancellationToken.None)).Select(c => c.Text));
        }
        finally
        {
            CleanupCurated(index);
        }
    }

    /// <summary>An enabled curated suggestion of <paramref name="index"/>; <paramref name="language"/> null means every language.</summary>
    private static CuratedSuggestionInfo Curated(string index, string text, int sortOrder, string? language = null, bool enabled = true) => new()
    {
        IndexName = index,
        LanguageName = language,
        Text = text,
        MatchKey = SynonymEngine.MatchKey(text),
        PublishedFromUtc = enabled ? DateTime.UnixEpoch : null,
        SortOrder = sortOrder,
    };

    /// <summary>Deletes the curated suggestions of the given indexes and clears their cache.</summary>
    private static void CleanupCurated(params string[] indexes)
    {
        Execute($"DELETE FROM LuceneSuite_CuratedSuggestion WHERE IndexName IN ({string.Join(", ", indexes.Select(index => $"'{index}'"))})");
        CacheHelper.TouchKey($"{CuratedSuggestionInfo.OBJECT_TYPE}|all");
    }

    /// <summary>Whether the suggestion candidates of an index in a language are in Kentico's cache.</summary>
    private static bool Cached(string index, string language) =>
        CacheHelper.TryGetItem<object>(new CacheSettings(1, "lucenesuite", "suggestions", index.ToLowerInvariant(), language).CacheItemName, out _);

    /// <summary>
    /// <see cref="Seed"/>, then "tea" searches in the window: in English green 20, dust 10 and black 6; in German black 20, chai 8 and
    /// green 6; mint has 4 in each language (below the minimum in either), dust finds nothing in 6 of 10 German searches, and nolang
    /// has 10 searches recorded without a language.
    /// </summary>
    private static void SeedLanguages(string index)
    {
        Seed(index);
        var rows = new List<SearchDailyInfo>();
        foreach (string day in new[] { "2030-02-01", "2030-02-02" })
        {
            rows.AddRange(
            [
                Row(day, "tea green", 10, index: index, language: "en"),
                Row(day, "tea green", 3, index: index, language: "de"),
                Row(day, "tea black", 3, index: index, language: "en"),
                Row(day, "tea black", 10, index: index, language: "de"),
                Row(day, "tea chai", 4, index: index, language: "de"),
                Row(day, "tea mint", 2, index: index, language: "en"),
                Row(day, "tea mint", 2, index: index, language: "de"),
                Row(day, "tea dust", 5, index: index, language: "en"),
                Row(day, "tea dust", 5, zero: 3, index: index, language: "de"),
                Row(day, "tea nolang", 5, index: index),
            ]);
        }

        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(rows);
    }

    private static void CleanupIndexSettings()
    {
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}'");
        CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
    }

    private static SuggestionSource Source(int cacheMinutes, int maxCandidates = 2_000, IndexSettingsProvider? indexSettings = null, string[]? excludedSources = null)
    {
        var services = KenticoServices.Value;
        var options = new SuiteSearchOptions();
        options.Suggestions.CacheMinutes = cacheMinutes;
        options.Suggestions.MaxCandidates = maxCandidates;
        options.Suggestions.ExcludedSources = excludedSources ?? [];
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new SuggestionSource(
            services.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
            services.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>(),
            services.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>(),
            new SuggestIndexes(),
            new CountingSearch(new IndexSearcher(TestIndexes.Titles("coffee", "acme", "mostly"))),
            new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
            services.GetRequiredService<IProgressiveCache>(),
            Microsoft.Extensions.Options.Options.Create(options),
            indexSettings ?? new FixedIndexSettings(options),
            FixedStopwords.None,
            new ManualClock(Now),
            services);
    }

    /// <summary>Window 2030-01-01..2030-03-31 (today 2030-04-01); the surfacing threshold is 5 searches on 2 days over all rows.</summary>
    private static void Seed(string index)
    {
        RollupDb.Reset();
        CleanupBlocks(index);
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            // Exactly 5 searches, on the first and last window day.
            Row("2030-01-01", "coffee inside", 3, index: index),
            Row("2030-03-31", "coffee inside", 2, index: index),
            // 15 searches, but only 4 inside the window: the days just outside it would push it over MinSearches.
            Row("2029-12-31", "coffee edge", 6, index: index),
            Row("2030-01-01", "coffee edge", 4, index: index),
            Row("2030-04-01", "coffee edge", 5, index: index),
            // No-result rate 0.4 is kept, 0.5 is dropped.
            Row("2030-02-01", "coffee mostly", 5, zero: 2, index: index),
            Row("2030-02-02", "coffee mostly", 5, zero: 2, index: index),
            Row("2030-02-01", "coffee empty", 5, zero: 3, index: index),
            Row("2030-02-02", "coffee empty", 5, zero: 2, index: index),
            Row("2030-02-01", "coffee acme", 4, index: index),
            Row("2030-02-02", "coffee acme", 4, index: index),
            Row("2030-02-01", "best coffee", 4, index: index),
            Row("2030-02-02", "best coffee", 3, index: index),
            Row("2030-02-01", "coffee {number}", 10, index: index),
            Row("2030-02-02", "coffee {number}", 10, index: index),
            Row("2030-02-01", "{email} coffee", 10, index: index),
            Row("2030-02-02", "{email} coffee", 10, index: index),
            // Not surfaced: one day only.
            Row("2030-02-03", "coffee oneday", 9, index: index),
            Row("2030-02-01", "", 10, index: index),
            Row("2030-02-02", "", 10, index: index),
            Row("2030-02-03", null, 30, index: index),
            Row("2030-02-01", "coffee other", 50, index: OtherIndex),
            Row("2030-02-02", "coffee other", 50, index: OtherIndex),
        ]);
    }

    private static BlockedSuggestionInfo Block(string index, string text, string mode) => new()
    {
        IndexName = index,
        Text = text,
        MatchKey = SynonymEngine.MatchKey(text),
        MatchMode = mode,
    };

    private static void CleanupBlocks(params string[] indexes)
    {
        Execute($"DELETE FROM LuceneSuite_BlockedSuggestion WHERE IndexName IN ({string.Join(", ", indexes.Select(index => $"'{index}'"))})");
        CacheHelper.TouchKey($"{BlockedSuggestionInfo.OBJECT_TYPE}|all");
    }

    private static SearchDailyInfo Row(string day, string? queryText, int searches, int zero = 0, string index = Index, string? language = null, string? source = null)
    {
        var buckets = new int[SearchDailyInfo.LatencyBucketCount];
        buckets[0] = searches;
        var info = DailyRollupStore.ToInfo(new DailyKpi(
            DateOnly.Parse(day, CultureInfo.InvariantCulture), index, queryText ?? string.Empty, searches, zero, searches, 0, 0, 0, 0, 0, 1, buckets, Endpoint: source, LanguageName: language));
        if (queryText is null)
        {
            info.SetValue(nameof(SearchDailyInfo.QueryText), null);
        }

        return info;
    }

    /// <summary>Every index whose name starts with "suggest-" exists and lists the languages "en" and "de".</summary>
    private sealed class SuggestIndexes : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) =>
            // Did you mean reads the analyzer to count results; suggestions read nothing else of the index.
            indexName.StartsWith("suggest-", StringComparison.OrdinalIgnoreCase) ? TestIndexes.Named(indexName, analyzer: new StandardAnalyzer(LuceneVersion.LUCENE_48), languages: ["en", "de"]) : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
