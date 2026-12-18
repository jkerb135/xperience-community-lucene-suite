using System.Globalization;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Segments;

namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Loads a day's raw rows per the engine input contract and replaces the day's <see cref="SearchDailyInfo"/> and <see cref="ItemDailyInfo"/> rows together with the watermark.</summary>
internal sealed class DailyRollupStore(
    IInfoProvider<SearchEventInfo> searchEvents,
    IInfoProvider<SearchInteractionInfo> interactions,
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<ItemDailyInfo> itemDaily,
    IInfoProvider<TestDailyInfo> testDaily,
    IInfoProvider<SegmentInfo> segments,
    IInfoProvider<SettingsKeyInfo> settingsKeys)
{
    private const string DayFormat = "yyyy-MM-dd";

    private static readonly string[] SearchColumns =
    [
        nameof(SearchEventInfo.SearchEventID), nameof(SearchEventInfo.SearchId), nameof(SearchEventInfo.Sequence),
        nameof(SearchEventInfo.SessionId), nameof(SearchEventInfo.ReceivedUtc), nameof(SearchEventInfo.IndexName),
        nameof(SearchEventInfo.QueryText), nameof(SearchEventInfo.Page), nameof(SearchEventInfo.PageSize),
        nameof(SearchEventInfo.ResultCount), nameof(SearchEventInfo.LatencyMs), nameof(SearchEventInfo.IsSubmit),
        nameof(SearchEventInfo.DidYouMeanText), nameof(SearchEventInfo.DidYouMeanSource), nameof(SearchEventInfo.DidYouMeanOf),
        nameof(SearchEventInfo.Endpoint), nameof(SearchEventInfo.LanguageName), nameof(SearchEventInfo.TestGuid), nameof(SearchEventInfo.VariantKey),
        nameof(SearchEventInfo.SegmentIds),
    ];

    private static readonly string[] InteractionColumns =
    [
        nameof(SearchInteractionInfo.SearchInteractionID), nameof(SearchInteractionInfo.SearchId), nameof(SearchInteractionInfo.Sequence),
        nameof(SearchInteractionInfo.ItemGuid), nameof(SearchInteractionInfo.Position), nameof(SearchInteractionInfo.Type),
        nameof(SearchInteractionInfo.EventId), nameof(SearchInteractionInfo.ReceivedUtc),
    ];

    /// <summary>Installed schema version read from the database, 0 when absent.</summary>
    public int ReadInstalledVersion() =>
        int.TryParse(ReadKey(AnalyticsModuleInstaller.VersionKeyName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int version) ? version : 0;

    /// <summary>Last fully rolled UTC day read from the database, or null before the first rollup.</summary>
    public DateOnly? ReadWatermark() =>
        DateOnly.TryParseExact(ReadKey(AnalyticsModuleInstaller.WatermarkKeyName), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>UTC day of the oldest raw search row, or null when there is none.</summary>
    public DateOnly? EarliestRawDay()
    {
        // GetScalarResult<DateTime?> returns null even for a value, so MinValue stands for "no rows".
        var earliest = searchEvents.Get()
            .TopN(1)
            .Column(nameof(SearchEventInfo.ReceivedUtc))
            .OrderBy(nameof(SearchEventInfo.ReceivedUtc))
            .GetScalarResult(DateTime.MinValue);
        return earliest == DateTime.MinValue ? null : DateOnly.FromDateTime(earliest);
    }

    /// <summary>Rolls <paramref name="day"/> from the raw rows its input contract needs, with endpoint, language and query spellings that the database collation equates merged.</summary>
    public DailyRollup Compute(DateOnly day, RollupSettings settings)
    {
        var dayStart = RollupScheduler.Midnight(day);
        var window = settings.AttributionWindow;
        var touchingIds = searchEvents.Get()
            .Column(nameof(SearchEventInfo.SearchId))
            .WhereGreaterOrEquals(nameof(SearchEventInfo.ReceivedUtc), dayStart - window)
            .WhereLessOrEquals(nameof(SearchEventInfo.ReceivedUtc), dayStart.AddDays(1) + window);
        // Endpoint and language names that differ only under the collation would collide in the daily unique keys, so each row takes its group's spelling.
        var endpoints = CollationCanonical(touchingIds, nameof(SearchEventInfo.Endpoint));
        var languages = CollationCanonical(touchingIds, nameof(SearchEventInfo.LanguageName));
        // A deleted segment's rows are gone; its IDs on raw rows rolled later must not bring them back.
        var existing = segments.Get().Column(nameof(SegmentInfo.SegmentID)).GetListResult<int>().ToHashSet();
        var searchRows = searchEvents.Get()
            .Columns(SearchColumns)
            .WhereIn(nameof(SearchEventInfo.SearchId), touchingIds)
            .GetEnumerableTypedResult()
            .Select(row => ToRow(row, existing))
            .Select(row => row with
            {
                Endpoint = Canonical(endpoints, row.IndexName, row.Endpoint),
                LanguageName = Canonical(languages, row.IndexName, row.LanguageName),
            })
            .ToList();
        var interactionRows = interactions.Get()
            .Columns(InteractionColumns)
            .WhereGreaterOrEquals(nameof(SearchInteractionInfo.ReceivedUtc), dayStart)
            .WhereLessOrEquals(nameof(SearchInteractionInfo.ReceivedUtc), dayStart.AddDays(1) + (2 * window))
            .GetEnumerableTypedResult()
            .Select(ToRow)
            .ToList();
        var rollup = RollupEngine.Roll(day, searchRows, interactionRows, settings);
        return rollup with { Kpis = MergeCollationDuplicates(rollup.Kpis, CollationCanonical(touchingIds, nameof(SearchEventInfo.QueryText))) };
    }

    /// <summary>
    /// Merges KPIs whose query texts differ ordinally but are equal under the database collation (case, ß/ss, ignorable characters), which the
    /// unique index would reject, within each (index, endpoint, language); <paramref name="canonical"/> maps (index, text) to its group's spelling. The most searched spelling is kept and SessionCount becomes an upper bound.
    /// The Did you mean text kept is the one of the duplicate with the most shown searches, then the ordinal-first text.
    /// </summary>
    internal static IReadOnlyList<DailyKpi> MergeCollationDuplicates(IReadOnlyList<DailyKpi> kpis, IReadOnlyDictionary<(string IndexName, string QueryText), string> canonical)
    {
        if (canonical.Count == 0)
        {
            return kpis;
        }

        return kpis
            .GroupBy(kpi => (kpi.IndexName, kpi.Endpoint, kpi.LanguageName, canonical.GetValueOrDefault((kpi.IndexName, kpi.QueryText), kpi.QueryText), kpi.SegmentId))
            .Select(group => group
                .OrderByDescending(kpi => kpi.Searches)
                .ThenBy(kpi => kpi.QueryText, StringComparer.Ordinal)
                .First() with
            {
                Searches = group.Sum(kpi => kpi.Searches),
                ZeroResultSearches = group.Sum(kpi => kpi.ZeroResultSearches),
                SubmittedSearches = group.Sum(kpi => kpi.SubmittedSearches),
                ClickedSearches = group.Sum(kpi => kpi.ClickedSearches),
                Clicks = group.Sum(kpi => kpi.Clicks),
                ClickPositionSum = group.Sum(kpi => kpi.ClickPositionSum),
                ConvertedSearches = group.Sum(kpi => kpi.ConvertedSearches),
                Conversions = group.Sum(kpi => kpi.Conversions),
                SessionCount = group.Sum(kpi => kpi.SessionCount),
                LatencyBuckets = Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(i => group.Sum(kpi => kpi.LatencyBuckets[i])).ToArray(),
                DidYouMeanShownSearches = group.Sum(kpi => kpi.DidYouMeanShownSearches),
                DidYouMeanAcceptedSearches = group.Sum(kpi => kpi.DidYouMeanAcceptedSearches),
                DidYouMeanHelpedSearches = group.Sum(kpi => kpi.DidYouMeanHelpedSearches),
                DidYouMeanPopularShownSearches = group.Sum(kpi => kpi.DidYouMeanPopularShownSearches),
                DidYouMeanPopularAcceptedSearches = group.Sum(kpi => kpi.DidYouMeanPopularAcceptedSearches),
                DidYouMeanPopularHelpedSearches = group.Sum(kpi => kpi.DidYouMeanPopularHelpedSearches),
                DidYouMeanText = group
                    .Where(kpi => kpi.DidYouMeanText is not null)
                    .OrderByDescending(kpi => kpi.DidYouMeanShownSearches)
                    .ThenBy(kpi => kpi.DidYouMeanText, StringComparer.Ordinal)
                    .Select(kpi => kpi.DidYouMeanText)
                    .FirstOrDefault(),
            })
            .OrderBy(kpi => kpi.IndexName, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.Endpoint, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.LanguageName, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.QueryText, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.SegmentId)
            .ToList();
    }

    /// <summary>
    /// In one transaction: deletes the day's query rows (including "(other)"), item rows and test variant rows, advances the watermark to the day
    /// and inserts <paramref name="rollup"/>.
    /// </summary>
    public void Replace(DateOnly day, DailyRollup rollup)
    {
        using var scope = new CMSTransactionScope();
        daily.BulkDelete(new WhereCondition().WhereEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(day)));
        itemDaily.BulkDelete(new WhereCondition().WhereEquals(nameof(ItemDailyInfo.Day), RollupScheduler.Midnight(day)));
        testDaily.BulkDelete(new WhereCondition().WhereEquals(nameof(TestDailyInfo.Day), RollupScheduler.Midnight(day)));
        WriteWatermark(day);
        if (rollup.Kpis.Count > 0)
        {
            daily.BulkInsert(rollup.Kpis.Select(ToInfo));
        }

        if (rollup.Items.Count > 0)
        {
            itemDaily.BulkInsert(rollup.Items.Select(ToInfo));
        }

        if (rollup.Tests.Count > 0)
        {
            testDaily.BulkInsert(rollup.Tests.Select(ToInfo));
        }

        scope.Commit();
    }

    /// <summary>Sets the watermark; joins the caller's transaction when there is one.</summary>
    public void WriteWatermark(DateOnly day)
    {
        var key = settingsKeys.Get().WhereEquals(nameof(SettingsKeyInfo.KeyName), AnalyticsModuleInstaller.WatermarkKeyName).First();
        key.KeyValue = day.ToString(DayFormat, CultureInfo.InvariantCulture);
        settingsKeys.Set(key);
    }

    /// <summary>
    /// Maps each (index, spelling) of <paramref name="column"/> among the given searches' rows to its group's canonical spelling, the ordinal
    /// minimum of the spellings the database collation equates; spellings that are already canonical are left out.
    /// </summary>
    /// <param name="searchIds">The searches whose raw rows are read.</param>
    /// <param name="column">QueryText, Endpoint or LanguageName; a constant column name, never input.</param>
    /// <returns>The non-canonical spellings with their canonical spelling.</returns>
    /// <remarks>Partitioning by the column groups with its collation, which the daily unique indexes share; BIN2 keeps and picks exact spellings.</remarks>
    private Dictionary<(string IndexName, string Spelling), string> CollationCanonical(ObjectQuery<SearchEventInfo> searchIds, string column) =>
        searchEvents.Get()
            .Columns(
                nameof(SearchEventInfo.IndexName),
                $"{column} COLLATE Latin1_General_BIN2 AS Spelling",
                $"MIN({column} COLLATE Latin1_General_BIN2) OVER (PARTITION BY IndexName, {column}) AS Canonical")
            .Distinct(true)
            .WhereIn(nameof(SearchEventInfo.SearchId), searchIds)
            .WhereNotNull(column)
            .GetEnumerableResult()
            .Select(record => (IndexName: (string)record[0], Spelling: (string)record[1], Canonical: (string)record[2]))
            .Where(row => !string.Equals(row.Spelling, row.Canonical, StringComparison.Ordinal))
            .ToDictionary(row => (row.IndexName, row.Spelling), row => row.Canonical);

    /// <summary>The canonical spelling of a row's value from <see cref="CollationCanonical"/>.</summary>
    /// <param name="canonical">Non-canonical spellings by (index, spelling).</param>
    /// <param name="indexName">The row's index.</param>
    /// <param name="value">The row's value; null stays null.</param>
    /// <returns>The group's spelling, or <paramref name="value"/> when it is already canonical.</returns>
    private static string? Canonical(Dictionary<(string IndexName, string Spelling), string> canonical, string indexName, string? value) =>
        value is not null && canonical.TryGetValue((indexName, value), out var spelling) ? spelling : value;

    // An ObjectQuery reads the table directly; SettingsKeyInfoProvider.GetValue would read Kentico's settings cache, which can be stale on other nodes.
    private string? ReadKey(string keyName) =>
        settingsKeys.Get()
            .Column(nameof(SettingsKeyInfo.KeyValue))
            .WhereEquals(nameof(SettingsKeyInfo.KeyName), keyName)
            .GetScalarResult<string?>(null);

    /// <summary>Maps a raw search row onto the engine's input, keeping only the segment IDs of segments that still exist.</summary>
    /// <param name="e">The raw row.</param>
    /// <param name="existing">The IDs of the existing segments.</param>
    /// <returns>The engine row.</returns>
    private static RawSearchRow ToRow(SearchEventInfo e, HashSet<int> existing) =>
        new(e.SearchEventID, e.SearchId, e.Sequence, e.SessionId, e.ReceivedUtc, e.IndexName, e.QueryText, e.Page, e.PageSize, e.ResultCount, e.LatencyMs, e.IsSubmit,
            e.DidYouMeanText, e.DidYouMeanSource, e.DidYouMeanOf, e.Endpoint, e.LanguageName, e.TestGuid, e.VariantKey,
            e.SegmentIds?.Split(',').Select(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0).Where(existing.Contains).ToList());

    private static RawInteractionRow ToRow(SearchInteractionInfo i) =>
        new(i.SearchInteractionID, i.SearchId, i.Sequence, i.ItemGuid, i.Position, i.Type, i.EventId, i.ReceivedUtc);

    /// <summary>Maps an engine KPI onto a new <see cref="SearchDailyInfo"/>.</summary>
    internal static SearchDailyInfo ToInfo(DailyKpi kpi)
    {
        var info = new SearchDailyInfo
        {
            Day = RollupScheduler.Midnight(kpi.Day),
            IndexName = kpi.IndexName,
            Endpoint = kpi.Endpoint,
            LanguageName = kpi.LanguageName,
            QueryText = kpi.QueryText,
            Searches = kpi.Searches,
            ZeroResultSearches = kpi.ZeroResultSearches,
            SubmittedSearches = kpi.SubmittedSearches,
            ClickedSearches = kpi.ClickedSearches,
            Clicks = kpi.Clicks,
            ClickPositionSum = kpi.ClickPositionSum,
            ConvertedSearches = kpi.ConvertedSearches,
            Conversions = kpi.Conversions,
            SessionCount = kpi.SessionCount,
            DidYouMeanShownSearches = kpi.DidYouMeanShownSearches,
            DidYouMeanAcceptedSearches = kpi.DidYouMeanAcceptedSearches,
            DidYouMeanHelpedSearches = kpi.DidYouMeanHelpedSearches,
            DidYouMeanPopularShownSearches = kpi.DidYouMeanPopularShownSearches,
            DidYouMeanPopularAcceptedSearches = kpi.DidYouMeanPopularAcceptedSearches,
            DidYouMeanPopularHelpedSearches = kpi.DidYouMeanPopularHelpedSearches,
            DidYouMeanText = kpi.DidYouMeanText,
            SegmentID = kpi.SegmentId,
        };
        for (int i = 0; i < SearchDailyInfo.LatencyBucketCount; i++)
        {
            info.SetValue($"LatencyBucket{i}", kpi.LatencyBuckets[i]);
        }

        return info;
    }

    /// <summary>Maps an engine test variant KPI onto a new <see cref="TestDailyInfo"/>.</summary>
    internal static TestDailyInfo ToInfo(TestKpi test) => new()
    {
        Day = RollupScheduler.Midnight(test.Day),
        TestGuid = test.TestGuid,
        VariantKey = test.VariantKey,
        IndexName = test.IndexName,
        Searches = test.Searches,
        ZeroResultSearches = test.ZeroResultSearches,
        ClickedSearches = test.ClickedSearches,
        Clicks = test.Clicks,
        ClickPositionSum = test.ClickPositionSum,
        ConvertedSearches = test.ConvertedSearches,
        Conversions = test.Conversions,
        SessionCount = test.SessionCount,
    };

    /// <summary>Maps an engine item KPI onto a new <see cref="ItemDailyInfo"/>.</summary>
    internal static ItemDailyInfo ToInfo(ItemKpi item) => new()
    {
        Day = RollupScheduler.Midnight(item.Day),
        IndexName = item.IndexName,
        Endpoint = item.Endpoint,
        LanguageName = item.LanguageName,
        SegmentID = item.SegmentId,
        ItemGuid = item.ItemGuid,
        ClickedSearches = item.ClickedSearches,
        ClickPositionSum = item.ClickPositionSum,
        Conversions = item.Conversions,
    };
}
