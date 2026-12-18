using System.Globalization;

using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class RetentionDatabaseTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2030-01-10T12:00:00Z", CultureInfo.InvariantCulture);

    [DatabaseFact]
    public void RawRowsInsideTheNextDaysInputWindow_SurviveAlthoughOlderThanRawRetention()
    {
        RollupDb.Reset();
        // Watermark 01-07: day 01-08 still needs searches from 01-07 23:00 and interactions from 01-07 22:00, although now − 48 h = 01-08 12:00.
        InsertRaw(searchesAt: ["2030-01-07T22:59:59", "2030-01-07T23:00:00", "2030-01-08T13:00:00"], interactionsAt: ["2030-01-07T21:59:59", "2030-01-07T22:00:00"]);

        RollupDb.Retention().Run(Now, new DateOnly(2030, 1, 7), Options(batchSize: 1));

        Assert.Equal(["2030-01-07T23:00:00", "2030-01-08T13:00:00"], Times("LuceneSuite_SearchEvent"));
        Assert.Equal(["2030-01-07T22:00:00"], Times("LuceneSuite_SearchInteraction"));
    }

    [DatabaseFact]
    public void UpToDateWatermark_PurgesRawRowsOlderThanRawRetention_InBatches()
    {
        RollupDb.Reset();
        InsertRaw(searchesAt: ["2030-01-08T11:00:00", "2030-01-08T11:30:00", "2030-01-08T11:59:59", "2030-01-08T12:00:00"], interactionsAt: ["2030-01-08T11:00:00", "2030-01-08T12:00:00"]);

        RollupDb.Retention().Run(Now, new DateOnly(2030, 1, 9), Options(batchSize: 2));

        Assert.Equal(["2030-01-08T12:00:00"], Times("LuceneSuite_SearchEvent"));
        Assert.Equal(["2030-01-08T12:00:00"], Times("LuceneSuite_SearchInteraction"));
    }

    [DatabaseFact]
    public void StuckWatermark_RawHardLimitStillPurges_AndLogsTheStuckDay()
    {
        RollupDb.Reset();
        // Watermark 10 days back: the normal cut-off would keep everything after 2029-12-31 23:00; the 7-day ceiling is 01-03 12:00.
        InsertRaw(searchesAt: ["2030-01-02T00:00:00", "2030-01-03T11:59:59", "2030-01-03T12:00:00", "2030-01-09T00:00:00"], interactionsAt: ["2030-01-03T11:00:00", "2030-01-04T00:00:00"]);
        var logger = new RecordingLogger<AnalyticsRetention>();

        RollupDb.Retention(logger).Run(Now, new DateOnly(2029, 12, 31), Options());

        Assert.Equal(["2030-01-03T12:00:00", "2030-01-09T00:00:00"], Times("LuceneSuite_SearchEvent"));
        Assert.Equal(["2030-01-04T00:00:00"], Times("LuceneSuite_SearchInteraction"));
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("2030-01-01", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public void DailyAndItemRowsOlderThanDailyRetention_ArePurged_InBatches()
    {
        RollupDb.Reset();
        var options = Options(batchSize: 2);
        options.Retention.DailyRetention = TimeSpan.FromDays(100);
        // today 2030-01-10 − 100 days = 2029-10-02.
        InsertDaily(Row("2029-10-01", "popular", 50), Row("2029-10-02", "popular", 50));
        KenticoServices.Value.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkInsert(
            new[] { "2029-09-30", "2029-10-01", "2029-10-01", "2029-10-02", "2029-10-03" }
                .Select((day, i) => DailyRollupStore.ToInfo(new ItemKpi(DateOnly.Parse(day, CultureInfo.InvariantCulture), RollupDb.Index, new Guid(i + 1, 0, 0, new byte[8]), 1, 1, 0))));

        KenticoServices.Value.GetRequiredService<IInfoProvider<TestDailyInfo>>().BulkInsert(
            new[] { "2029-10-01", "2029-10-02" }
                .Select(day => DailyRollupStore.ToInfo(new TestKpi(DateOnly.Parse(day, CultureInfo.InvariantCulture), Guid.NewGuid(), "b", RollupDb.Index, 1, 0, 0, 0, 0, 0, 0, 1))));

        RollupDb.Retention().Run(Now, null, options);

        Assert.Equal(["2029-10-02"], RollupDb.Daily().Select(row => row.Split('|')[0]));
        Assert.Equal(["2029-10-02", "2029-10-03"], RollupDb.Items().Select(row => row.Split('|')[0]));
        Assert.Equal(["2029-10-02"], RollupDb.Tests().Select(row => row.Split('|')[0]));
    }

    [DatabaseFact]
    public void SubThresholdQueries_FoldIntoOther_PreservingEveryDayTotal_AndASecondRunIsANoOp()
    {
        RollupDb.Reset();
        var options = Options(batchSize: 2);
        // Prune after 30 days: groups last seen before 2029-12-11 are candidates.
        InsertDaily(
            Row("2029-11-01", "rare", 2),
            Row("2029-11-01", "few", 1),
            Row("2029-11-02", "few", 2),
            Row("2029-11-01", "one day only", 9),
            Row("2029-11-01", "popular", 4),
            Row("2029-11-02", "popular", 4),
            Row("2029-11-01", "", 1),
            Row("2029-11-02", null, 3),
            Row("2029-11-01", "recent rare", 1),
            Row("2030-01-05", "recent rare", 1),
            Row("2029-11-01", "rare", 1, index: "other-index"));
        var before = RollupDb.Daily();

        RollupDb.Retention().Run(Now, null, options);
        var after = RollupDb.Daily();

        Assert.Equal(RollupDb.DayTotals(before), RollupDb.DayTotals(after));
        Assert.Equal(
            [
                "2029-11-01|other-index|<other>",
                "2029-11-01|rollup-test|<other>",
                "2029-11-01|rollup-test|popular",
                "2029-11-01|rollup-test|recent rare",
                "2029-11-01|rollup-test|",
                "2029-11-02|rollup-test|<other>",
                "2029-11-02|rollup-test|popular",
                "2030-01-05|rollup-test|recent rare",
            ],
            after.Select(row => string.Join('|', row.Split('|')[..3])));
        // The existing (other) row of 11-02 (3 searches) absorbed "few" (2).
        Assert.Contains(after, row => row.StartsWith("2029-11-02|rollup-test|<other>|5,", StringComparison.Ordinal));

        RollupDb.Retention().Run(Now, null, options);
        Assert.Equal(after, RollupDb.Daily());
    }

    // Bug: the fold sums segment rows into the all-searches decision (folding or keeping the wrong queries), or merges a segment's rows into
    // another segment's "(other)" row (a duplicate key, or counts moved between segments).
    [DatabaseFact]
    public void Fold_DecidesOnAllSearches_AndFoldsEachSegmentIntoItsOwnOther()
    {
        RollupDb.Reset();
        var options = Options(batchSize: 2);
        InsertDaily(
            Row("2029-11-01", "few", 1),
            Row("2029-11-02", "few", 2),
            Row("2029-11-01", "popular", 4),
            Row("2029-11-02", "popular", 4),
            Row("2029-11-02", null, 3));
        RollupDb.Retention().Run(Now, null, options);
        var expected = RollupDb.Daily();
        RollupDb.Reset();
        InsertDaily(
            Row("2029-11-01", "few", 1),
            Row("2029-11-02", "few", 2),
            Row("2029-11-01", "popular", 4),
            Row("2029-11-02", "popular", 4),
            Row("2029-11-02", null, 3));
        RollupDb.CopyAsSegment(5);
        RollupDb.CopyAsSegment(6);

        RollupDb.Retention().Run(Now, null, options);

        Assert.Contains(expected, row => row.StartsWith("2029-11-02|rollup-test|<other>|5,", StringComparison.Ordinal));
        Assert.Equal(expected, RollupDb.Daily());
        Assert.Equal(expected, RollupDb.Daily(5));
        Assert.Equal(expected, RollupDb.Daily(6));
    }

    [DatabaseFact]
    public void Fold_SumsDidYouMeanCounters_IntoOtherWithoutAText_CountingRowsFromBeforeVersion13AsZero()
    {
        RollupDb.Reset();
        static SearchDailyInfo Suggested(string queryText, int shown, string text) =>
            DailyRollupStore.ToInfo(new DailyKpi(
                new DateOnly(2029, 11, 1), RollupDb.Index, queryText, 1, 1, 0, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount], shown, 2, 1, shown - 1, 1, 0, text));
        InsertDaily(Suggested("colombia", 4, "columbia"), Suggested("kolumbia", 3, "columbia"), Row("2029-11-01", "popular", 4), Row("2029-11-02", "popular", 4));
        // A row rolled up before version 13: its Did you mean columns are NULL.
        Execute(
            $"""
            INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9)
            VALUES ('2029-11-01', '{RollupDb.Index}', 'old', 1, 1, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            """);
        var before = RollupDb.Daily();

        RollupDb.Retention().Run(Now, null, Options());
        var after = RollupDb.Daily();

        Assert.Equal(RollupDb.DayTotals(before), RollupDb.DayTotals(after));
        var other = Assert.Single(after, row => row.StartsWith("2029-11-01|rollup-test|<other>|", StringComparison.Ordinal));
        // Shown 4 + 3 + 0, accepted 2 + 2 + 0, helped 1 + 1 + 0, popular shown 3 + 2 + 0, popular accepted 1 + 1 + 0, popular helped 0; no text.
        Assert.EndsWith(",7,4,2,5,2,0", other, StringComparison.Ordinal);
        Assert.Equal(4, other.Split('|').Length);
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE QueryText IS NULL AND DidYouMeanText IS NULL AND DidYouMeanShownSearches = 7 AND IndexName = '{RollupDb.Index}'"));
    }

    [DatabaseFact]
    public void QueryOnTheSameDaysFromTwoSources_CountsDistinctDays_ForSurfacingAndFold_AndFoldsIntoEachSourcesOther()
    {
        RollupDb.Reset();
        var options = Options();
        options.Surfacing.MinSearches = 1;
        options.Surfacing.MinDistinctDays = 3;
        // "kettle": two days, each from pages and from an endpoint (four rows); "popular": three days.
        InsertDaily(
            Row("2029-11-01", "kettle", 1),
            Row("2029-11-02", "kettle", 1),
            Endpoint(Row("2029-11-01", "kettle", 2), "/api/store"),
            Endpoint(Row("2029-11-02", "kettle", 2), "/api/store"),
            Row("2029-11-01", "popular", 1),
            Row("2029-11-02", "popular", 1),
            Row("2029-11-03", "popular", 1));
        var daily = KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>();

        Assert.Equal(["popular"], Surfacing.Query(daily, RollupDb.Index, options.Surfacing).GetListResult<string>());

        RollupDb.Retention().Run(Now, null, options);

        Assert.Equal(
            ["2029-11-01|/api/store|<other>|2", "2029-11-01|<pages>|<other>|1", "2029-11-01|<pages>|popular|1", "2029-11-02|/api/store|<other>|2",
                "2029-11-02|<pages>|<other>|1", "2029-11-02|<pages>|popular|1", "2029-11-03|<pages>|popular|1"],
            daily.Get().WhereEquals(nameof(SearchDailyInfo.IndexName), RollupDb.Index).GetEnumerableTypedResult()
                .Select(row => $"{row.Day:yyyy-MM-dd}|{row.Endpoint ?? "<pages>"}|{(row.GetValue(nameof(SearchDailyInfo.QueryText)) is string text ? text : "<other>")}|{row.Searches}")
                .Order(StringComparer.Ordinal));
    }

    [DatabaseFact]
    public void Fold_KeepsOneOtherRowPerLanguage_LosingNoCount_WhileSurfacingCountsEveryLanguage()
    {
        RollupDb.Reset();
        // "popular" meets the threshold only over both languages (5 searches on 2 days); the rest fold. German already has an "(other)" row.
        InsertDaily(
            Language(Row("2029-11-01", "popular", 3), "en"),
            Language(Row("2029-11-02", "popular", 2), "de"),
            Language(Row("2029-11-01", "rare", 2), "en"),
            Language(Row("2029-11-01", "rare", 1), "de"),
            Language(Row("2029-11-01", "few", 1), "de"),
            Language(Row("2029-11-01", null, 3), "de"),
            Row("2029-11-01", "rare", 1));
        var before = RollupDb.Daily();
        var daily = KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>();

        RollupDb.Retention().Run(Now, null, Options());

        Assert.Equal(RollupDb.DayTotals(before), RollupDb.DayTotals(RollupDb.Daily()));
        Assert.Equal(
            ["2029-11-01|<none>|<other>|1", "2029-11-01|de|<other>|5", "2029-11-01|en|<other>|2", "2029-11-01|en|popular|3", "2029-11-02|de|popular|2"],
            daily.Get().WhereEquals(nameof(SearchDailyInfo.IndexName), RollupDb.Index).GetEnumerableTypedResult()
                .Select(row => $"{row.Day:yyyy-MM-dd}|{row.LanguageName ?? "<none>"}|{(row.GetValue(nameof(SearchDailyInfo.QueryText)) is string text ? text : "<other>")}|{row.Searches}")
                .Order(StringComparer.Ordinal));
    }

    /// <summary>Sets the row's language.</summary>
    private static SearchDailyInfo Language(SearchDailyInfo row, string languageName)
    {
        row.LanguageName = languageName;
        return row;
    }

    /// <summary>Sets the row's endpoint.</summary>
    private static SearchDailyInfo Endpoint(SearchDailyInfo row, string endpoint)
    {
        row.Endpoint = endpoint;
        return row;
    }

    private static SuiteAnalyticsOptions Options(int batchSize = 500)
    {
        var options = new SuiteAnalyticsOptions { BatchSize = batchSize };
        return options;
    }

    private static void InsertRaw(string[] searchesAt, string[] interactionsAt)
    {
        RollupDb.Insert(new SyntheticTraffic(
            searchesAt.Select((at, i) => new RawSearchRow(i + 1, Guid.NewGuid(), 1, null, Utc(at), RollupDb.Index, "coffee", 1, 10, 1, 5, true)).ToList(),
            interactionsAt.Select((at, i) => new RawInteractionRow(i + 1, Guid.NewGuid(), 1, Guid.NewGuid(), 1, SearchInteractionType.Click, Guid.NewGuid(), Utc(at))).ToList()));
    }

    private static List<string> Times(string table)
    {
        using var connection = Open();
        using var command = new Microsoft.Data.SqlClient.SqlCommand($"SELECT ReceivedUtc FROM {table} ORDER BY ReceivedUtc", connection);
        using var reader = command.ExecuteReader();
        var times = new List<string>();
        while (reader.Read())
        {
            times.Add(reader.GetDateTime(0).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        }

        return times;
    }

    private static SearchDailyInfo Row(string day, string? queryText, int searches, string index = RollupDb.Index)
    {
        // Distinct values per column so a wrong column mapping in the fold changes a total.
        var kpi = new DailyKpi(DateOnly.Parse(day, CultureInfo.InvariantCulture), index, queryText ?? string.Empty, searches, 1, 2, 3, 4, 5, 6, 7, 8, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        var info = DailyRollupStore.ToInfo(kpi);
        if (queryText is null)
        {
            info.SetValue(nameof(SearchDailyInfo.QueryText), null);
        }

        return info;
    }

    private static void InsertDaily(params SearchDailyInfo[] rows) =>
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(rows);

    private static DateTime Utc(string at) => DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}
