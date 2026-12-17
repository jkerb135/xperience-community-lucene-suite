using System.Globalization;
using System.Runtime.CompilerServices;

using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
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

    [DatabaseFact]
    public async Task EverySuggestion_IsANamedQueryOfTheReports_ForTheSameDays()
    {
        await LeaveTestContext();
        Seed(Index);
        var source = Source(cacheMinutes: 0);
        var (from, to) = source.Window(new SuiteSuggestionOptions());
        var reports = new SearchReportService(
            KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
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

    private static SuggestionSource Source(int cacheMinutes, int maxCandidates = 2_000, IndexSettingsProvider? indexSettings = null)
    {
        var services = KenticoServices.Value;
        var options = new SuiteSearchOptions();
        options.Suggestions.CacheMinutes = cacheMinutes;
        options.Suggestions.MaxCandidates = maxCandidates;
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new SuggestionSource(
            services.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
            services.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>(),
            new SuggestIndexes(),
            new CountingSearch(new IndexSearcher(TestIndexes.Titles("coffee", "acme", "mostly"))),
            new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
            services.GetRequiredService<IProgressiveCache>(),
            Microsoft.Extensions.Options.Options.Create(options),
            indexSettings ?? new FixedIndexSettings(options),
            FixedStopwords.None,
            new ManualClock(Now));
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

    private static SearchDailyInfo Row(string day, string? queryText, int searches, int zero = 0, string index = Index, string? language = null)
    {
        var buckets = new int[SearchDailyInfo.LatencyBucketCount];
        buckets[0] = searches;
        var info = DailyRollupStore.ToInfo(new DailyKpi(
            DateOnly.Parse(day, CultureInfo.InvariantCulture), index, queryText ?? string.Empty, searches, zero, searches, 0, 0, 0, 0, 0, 1, buckets, LanguageName: language));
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
