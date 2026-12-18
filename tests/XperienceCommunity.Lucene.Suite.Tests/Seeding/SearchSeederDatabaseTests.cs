using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Seeder;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests.Seeding;

[Collection(DatabaseCollection.Name)]
public sealed class SearchSeederDatabaseTests
{
    private const string Index = "seed-test";
    private static readonly DateOnly Today = new(2030, 3, 1);
    private static readonly SuiteAnalyticsOptions Options = new();

    private static string ConnectionString => Environment.GetEnvironmentVariable(DatabaseFactAttribute.Variable)!;

    [DatabaseFact]
    public void Range_EndsBeforeTheEarliestOfToday_Watermark_RawAndDaily()
    {
        RollupDb.Reset();
        Assert.Equal(new DateOnly(2030, 2, 28), Range().To);

        SetWatermark("2030-02-20");
        Assert.Equal(new DateOnly(2030, 2, 20), Range().To);

        RollupDb.Insert(new SyntheticTraffic([new RawSearchRow(1, Guid.NewGuid(), 1, null, new DateTime(2030, 2, 15, 8, 0, 0, DateTimeKind.Utc), Index, "tea", 1, 10, 3, 20, true)], []));
        Assert.Equal(new DateOnly(2030, 2, 14), Range().To);

        InsertDaily(Kpi(new DateOnly(2030, 2, 1), "other-index"));
        Assert.Equal(new DateOnly(2030, 2, 14), Range().To);
        InsertDaily(Kpi(new DateOnly(2030, 2, 10), Index));
        Assert.Equal((new DateOnly(2030, 1, 31), new DateOnly(2030, 2, 9)), Range(days: 10));
    }

    [DatabaseFact]
    public void Seed_WritesOnlyTheRange_LeavesRawAndOtherIndexes_MakesTheRangeFinal_AndReportsWork()
    {
        RollupDb.Reset();
        InsertDaily(Kpi(new DateOnly(2030, 1, 15), "other-index"));
        var rawBefore = Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent");

        var (from, to, rows, itemRows) = Seed(days: 60);

        Assert.Equal((new DateOnly(2029, 12, 31), new DateOnly(2030, 2, 28)), (from, to));
        Assert.Equal(itemRows, Scalar($"SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE IndexName = '{Index}' AND Day BETWEEN '20291231' AND '20300228'"));
        Assert.Equal(itemRows, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily"));
        // Consistency invariant on every seeded day: item clicks and conversions sum to the query KPIs'.
        Assert.Equal(
            0,
            Scalar(
                $"""
                SELECT COUNT(*) FROM (SELECT Day, SUM(Clicks) AS Clicks, SUM(ClickPositionSum) AS Positions, SUM(Conversions) AS Conversions FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}' GROUP BY Day) q
                FULL JOIN (SELECT Day, SUM(ClickedSearches) AS Clicks, SUM(ClickPositionSum) AS Positions, SUM(Conversions) AS Conversions FROM LuceneSuite_ItemDaily WHERE IndexName = '{Index}' GROUP BY Day) i ON i.Day = q.Day
                WHERE ISNULL(q.Clicks, 0) <> ISNULL(i.Clicks, 0) OR ISNULL(q.Positions, 0) <> ISNULL(i.Positions, 0) OR ISNULL(q.Conversions, 0) <> ISNULL(i.Conversions, 0)
                """));
        Assert.True(itemRows > 60 && Scalar($"SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE Conversions > 0") > 0, "seeded items are non-trivial");
        // Clicked and converted items are the vocabulary's documents (BuiltIn ItemGuids are n-0-0-0…0).
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE CONVERT(char(36), ItemGuid) NOT LIKE '%-0000-0000-0000-000000000000'"));
        Assert.Equal(rows, Scalar($"SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}' AND Day BETWEEN '20291231' AND '20300228'"));
        Assert.Equal(rows, Scalar($"SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE QueryText IS NULL"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'other-index'"));
        Assert.Equal(rawBefore, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.WatermarkKeyName}' AND KeyValue = '2030-02-28'"));

        var reports = new SearchReportService(
            KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
            KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>(),
            RollupDb.Store(),
            Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()),
            new ManualClock(new DateTimeOffset(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)));
        var overview = reports.Overview(Index, from, to);
        Assert.True(overview.Current.Searches > 0 && overview.Current.Ctr > 0 && overview.Current.NoResultRate > 0);
        var trend = reports.Trend(Index, from, to);
        Assert.Equal(60, trend.Days.Count);
        Assert.All(trend.Days, day => Assert.True(day.IsComplete));
        var queries = reports.Queries(Index, from, to, QuerySort.Searches, 0, 50);
        Assert.NotEmpty(queries.Rows);
        Assert.NotNull(queries.Other);
        var latency = reports.Latency(Index, from, to);
        Assert.True(latency.P95!.IsOverflow || latency.P50!.Ms < latency.P95.Ms);

        // The next seed goes before the seeded history, never into it, and leaves the watermark it found.
        Assert.Equal(from.AddDays(-1), Seed(days: 5).To);
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.WatermarkKeyName}' AND KeyValue = '2030-02-28'"));
    }

    // History seeded before the seeder set a watermark must turn final too, not only the newest range.
    [DatabaseFact]
    public void Seed_WithNoWatermark_MakesEveryDayBeforeTheEarliestRawSearchFinal()
    {
        RollupDb.Reset();
        RollupDb.Insert(new SyntheticTraffic([new RawSearchRow(1, Guid.NewGuid(), 1, null, new DateTime(2030, 2, 15, 8, 0, 0, DateTimeKind.Utc), Index, "tea", 1, 10, 3, 20, true)], []));
        var first = Seed(days: 5);
        SetWatermark("");

        var second = Seed(days: 5);

        Assert.Equal(new DateOnly(2030, 2, 14), first.To);
        Assert.Equal(first.From.AddDays(-1), second.To);
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.WatermarkKeyName}' AND KeyValue = '2030-02-14'"));
    }

    // Suggestions on an index with several languages offer only searches recorded in a language, so seeded rows without one would feed none.
    [DatabaseFact]
    public void Seed_OnAnIndexListingSeveralLanguages_WritesEachRowWithOneOfThem()
    {
        RollupDb.Reset();
        Execute(
            $"""
            DELETE l FROM KenticoLucene_LuceneIndexLanguageItem l JOIN KenticoLucene_LuceneIndexItem i ON i.LuceneIndexItemId = l.LuceneIndexLanguageItemIndexItemId WHERE i.LuceneIndexItemIndexName = '{Index}';
            DELETE FROM KenticoLucene_LuceneIndexItem WHERE LuceneIndexItemIndexName = '{Index}';
            INSERT INTO KenticoLucene_LuceneIndexItem (LuceneIndexItemGuid, LuceneIndexItemIndexName, LuceneIndexItemStrategyName, LuceneIndexItemAnalyzerName) VALUES (NEWID(), '{Index}', 'Default', 'Standard');
            INSERT INTO KenticoLucene_LuceneIndexLanguageItem (LuceneIndexLanguageItemName, LuceneIndexLanguageItemGuid, LuceneIndexLanguageItemIndexItemId) VALUES ('en', NEWID(), SCOPE_IDENTITY()), ('de', NEWID(), SCOPE_IDENTITY());
            """);
        var vocabulary = new SeedVocabulary([(Guid.NewGuid(), "Oak chisel", "en"), (Guid.NewGuid(), "Eichenmeissel", "de")]);
        try
        {
            var (_, _, rows, itemRows) = SearchSeeder.Seed(ConnectionString, Index, 10, Today,
                (from, to, languages) => SearchSeeder.Roll(SearchSeeder.Generate(vocabulary, from, to, 60, 7, Options, languages), Index, Options));

            Assert.Equal(rows, Scalar($"SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}' AND LanguageName IN ('en', 'de')"));
            Assert.True(Scalar($"SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}' AND LanguageName = 'de'") > 0);
            Assert.True(itemRows > 0);
            Assert.Equal(itemRows, Scalar($"SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE IndexName = '{Index}' AND LanguageName IN ('en', 'de')"));
        }
        finally
        {
            Execute(
                $"""
                DELETE l FROM KenticoLucene_LuceneIndexLanguageItem l JOIN KenticoLucene_LuceneIndexItem i ON i.LuceneIndexItemId = l.LuceneIndexLanguageItemIndexItemId WHERE i.LuceneIndexItemIndexName = '{Index}';
                DELETE FROM KenticoLucene_LuceneIndexItem WHERE LuceneIndexItemIndexName = '{Index}';
                """);
        }
    }

    [DatabaseFact]
    public void Seed_RefusesRowsOutsideTheRange_AndWritesNothing()
    {
        RollupDb.Reset();

        Assert.Throws<InvalidOperationException>(() => SearchSeeder.Seed(ConnectionString, Index, 5, Today, (_, to, _) => new DailyRollup([Kpi(to.AddDays(1), Index)], [])));
        Assert.Throws<InvalidOperationException>(() => SearchSeeder.Seed(ConnectionString, Index, 5, Today, (from, _, _) => new DailyRollup([Kpi(from, Index)], [new ItemKpi(from, "other-index", Guid.NewGuid(), 1, 1, 0)])));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily"));
    }

    [DatabaseFact]
    public void Seed_WhileTheRollupLockIsHeld_IsRefused()
    {
        RollupDb.Reset();
        using (RollupLock.TryAcquire(ConnectionString))
        {
            Assert.Throws<InvalidOperationException>(() => Seed(days: 5));
        }

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily"));
    }

    [DatabaseFact]
    public void Clear_RemovesExactlyTheRange_IncludingFoldedOtherRows_AndItemRows()
    {
        RollupDb.Reset();
        var (from, to, rows, itemRows) = Seed(days: 10);
        var other = DailyRollupStore.ToInfo(Kpi(from.AddDays(2), Index));
        other.SetValue(nameof(SearchDailyInfo.QueryText), null);
        InsertDaily(other);
        InsertDaily(Kpi(to.AddDays(1), Index), Kpi(from, "other-index"));
        KenticoServices.Value.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkInsert(
            [DailyRollupStore.ToInfo(new ItemKpi(to.AddDays(1), Index, Guid.NewGuid(), 1, 1, 0)), DailyRollupStore.ToInfo(new ItemKpi(from, "other-index", Guid.NewGuid(), 1, 1, 0))]);

        var (deleted, items) = SearchSeeder.Clear(ConnectionString, Index, from, to);

        Assert.Equal(rows + 1, deleted.Values.Sum());
        Assert.Equal(10, deleted.Count);
        Assert.True(itemRows > 0);
        Assert.Equal(itemRows, items);
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily"));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily"));
    }

    private static (DateOnly From, DateOnly To) Range(int days = 60)
    {
        using var connection = Open();
        return SearchSeeder.Range(connection, null, Index, days, Today);
    }

    private static (DateOnly From, DateOnly To, int Rows, int ItemRows) Seed(int days) =>
        SearchSeeder.Seed(ConnectionString, Index, days, Today, (from, to, languages) => SearchSeeder.Roll(SearchSeeder.Generate(SeedVocabulary.BuiltIn(), from, to, 60, 7, Options, languages), Index, Options));

    private static void SetWatermark(string day) =>
        Execute($"UPDATE CMS_SettingsKey SET KeyValue = '{day}' WHERE KeyName = '{AnalyticsModuleInstaller.WatermarkKeyName}'");

    private static DailyKpi Kpi(DateOnly day, string index) => new(day, index, "fixture", 5, 0, 0, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount]);

    private static void InsertDaily(params DailyKpi[] kpis) => InsertDaily(kpis.Select(DailyRollupStore.ToInfo).ToArray());

    private static void InsertDaily(params SearchDailyInfo[] rows) =>
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(rows);
}
