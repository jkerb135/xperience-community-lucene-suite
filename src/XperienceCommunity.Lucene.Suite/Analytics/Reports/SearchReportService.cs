using System.Data;
using System.Globalization;

using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;

namespace XperienceCommunity.Lucene.Suite.Analytics.Reports;

/// <summary>Report numbers from <see cref="SearchDailyInfo"/> rollups. Performs no authorization: callers gate on Site search View and validate the index.</summary>
internal sealed class SearchReportService(
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<SegmentInfo> segments,
    DailyRollupStore store,
    IOptions<SuiteSearchOptions> options,
    TimeProvider clock)
{
    public const int MaxTake = 200;

    // Read by position in ToTotals: the latency buckets stay last.
    private static readonly string[] SummedColumns =
    [
        nameof(SearchDailyInfo.Searches), nameof(SearchDailyInfo.ZeroResultSearches), nameof(SearchDailyInfo.SubmittedSearches),
        nameof(SearchDailyInfo.ClickedSearches), nameof(SearchDailyInfo.Clicks), nameof(SearchDailyInfo.ClickPositionSum),
        nameof(SearchDailyInfo.ConvertedSearches), nameof(SearchDailyInfo.Conversions), nameof(SearchDailyInfo.SessionCount),
        nameof(SearchDailyInfo.DidYouMeanShownSearches), nameof(SearchDailyInfo.DidYouMeanAcceptedSearches), nameof(SearchDailyInfo.DidYouMeanHelpedSearches),
        .. Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(i => $"LatencyBucket{i}"),
    ];

    /// <summary>Totals of the range and of the equal-length range before it, counting the searches of <paramref name="source"/> and <paramref name="languageName"/>.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="source">The searches counted.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The overview; the first data day is the index's, whatever the source and language.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    public ReportOverview Overview(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        var previous = range.Previous;
        var days = Summed(range with { From = previous.From }, nameof(SearchDailyInfo.Day)).GetEnumerableTypedResult().ToList();
        var current = ToTotals(days.Where(row => DateOnly.FromDateTime(row.Day) >= range.From));
        var before = ToTotals(days.Where(row => DateOnly.FromDateTime(row.Day) < range.From));
        var (firstDataDay, partial) = PreviousPeriod(range);

        return new ReportOverview(current, before, Deltas(current, before, partial), firstDataDay, partial, store.ReadWatermark());
    }

    /// <summary>The first day with data for the index, and whether <see cref="ReportRange.Previous"/> starts before it (or there is no data).</summary>
    internal (DateOnly? FirstDataDay, bool PreviousIsPartial) PreviousPeriod(ReportRange range)
    {
        var first = daily.Get()
            .TopN(1)
            .Column(nameof(SearchDailyInfo.Day))
            .WhereEquals(nameof(SearchDailyInfo.IndexName), range.IndexName)
            .OrderBy(nameof(SearchDailyInfo.Day))
            .GetScalarResult(DateTime.MinValue);
        DateOnly? firstDataDay = first == DateTime.MinValue ? null : DateOnly.FromDateTime(first);
        return (firstDataDay, firstDataDay is not DateOnly firstDay || range.Previous.From < firstDay);
    }

    /// <summary>One entry per day of the range, counting the searches of <paramref name="source"/> and <paramref name="languageName"/>.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="source">The searches counted.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The trend, days without searches included.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    public ReportTrend Trend(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        var byDay = Summed(range, nameof(SearchDailyInfo.Day)).GetEnumerableTypedResult()
            .ToDictionary(row => DateOnly.FromDateTime(row.Day), row => ToTotals([row]));
        var watermark = store.ReadWatermark();
        var days = Enumerable.Range(0, range.Days).Select(offset =>
        {
            var day = range.From.AddDays(offset);
            var totals = byDay.GetValueOrDefault(day);
            return new ReportDay(
                day,
                totals?.Searches ?? 0,
                totals?.ZeroResultSearches ?? 0,
                totals?.ClickedSearches ?? 0,
                totals?.ConvertedSearches ?? 0,
                totals?.Clicks ?? 0,
                totals?.ClickPositionSum ?? 0,
                totals?.SessionDays ?? 0,
                totals?.Ctr,
                day <= watermark,
                totals?.DidYouMeanShownSearches ?? 0,
                totals?.DidYouMeanAcceptedSearches ?? 0,
                totals?.DidYouMeanHelpedSearches ?? 0);
        }).ToList();
        return new ReportTrend(days, watermark);
    }

    /// <summary>
    /// A page of surfaced queries and the "(other)" sum, counting the searches of <paramref name="source"/> and <paramref name="languageName"/>.
    /// Surfacing is decided over every source and language, so a source or language view names the same queries as the view of all searches,
    /// with their counts within the source and language.
    /// </summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="sort">The order, and the rows kept.</param>
    /// <param name="skip">Rows to skip.</param>
    /// <param name="take">Rows to return; 1 to <see cref="MaxTake"/>.</param>
    /// <param name="source">The searches counted.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="skip"/> or <paramref name="take"/> is out of range.</exception>
    public ReportQueryPage Queries(string indexName, DateOnly from, DateOnly to, QuerySort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(take, MaxTake);

        // Surfaced membership is decided by SQL on both sides, so the database collation alone defines text equality.
        var namedQuery = Summed(range, nameof(SearchDailyInfo.QueryText))
            .WhereIn(nameof(SearchDailyInfo.QueryText), Surfacing.Query(daily, range.IndexName, options.Value.Analytics.Surfacing, range.ExcludedSources));
        // A segment's query with fewer searches than the minimum is not named, so it counts in "(other)" below.
        var namedRows = (range.MinRowSearches > 0
                ? namedQuery.Having(string.Create(CultureInfo.InvariantCulture, $"SUM([{nameof(SearchDailyInfo.Searches)}]) >= {range.MinRowSearches}"))
                : namedQuery)
            .GetEnumerableTypedResult()
            .ToList();
        var named = namedRows.Select(row => ToRow(row.QueryText, ToTotals([row])));
        // Named rows and "(other)" partition the range, so Other = all − named (a NOT IN over the nullable column scans per row).
        var all = Sums(Summed(range, null).GetEnumerableTypedResult());
        var namedSums = Sums(namedRows);
        var otherTotals = ToTotals(all.Select((sum, i) => sum - namedSums[i]).ToArray());

        var rows = (sort switch
        {
            QuerySort.NoResults => named.Where(row => row.ZeroResultSearches > 0).OrderByDescending(row => row.ZeroResultSearches),
            QuerySort.LowestCtr => named.OrderBy(row => row.Ctr ?? double.MaxValue),
            QuerySort.Slowest => named.OrderByDescending(row => row.LatencyP95 is null ? -1 : row.LatencyP95.Ms ?? int.MaxValue),
            QuerySort.DidYouMean => named.Where(row => row.DidYouMeanShownSearches > 0).OrderByDescending(row => row.DidYouMeanShownSearches),
            _ => named.OrderByDescending(row => row.Searches),
        }).ThenBy(row => row.QueryText, StringComparer.Ordinal).ToList();
        var page = rows.Skip(skip).Take(take).ToList();
        if (sort == QuerySort.DidYouMean && page.Count > 0)
        {
            page = WithDidYouMeanTexts(range, page);
        }

        return new ReportQueryPage(
            page,
            otherTotals.Searches == 0 ? null : ToRow(null, otherTotals),
            rows.Count,
            store.ReadWatermark());
    }

    /// <summary>The first day the index's rollups recorded a shown "Did you mean" suggestion, or null when none did.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <returns>The earliest UTC day with shown searches; days rolled up before suggestions were measured never qualify.</returns>
    public DateOnly? DidYouMeanSince(string indexName)
    {
        var first = daily.Get()
            .TopN(1)
            .Column(nameof(SearchDailyInfo.Day))
            .WhereEquals(nameof(SearchDailyInfo.IndexName), indexName)
            .WhereGreaterThan(nameof(SearchDailyInfo.DidYouMeanShownSearches), 0)
            .OrderBy(nameof(SearchDailyInfo.Day))
            .GetScalarResult(DateTime.MinValue);
        return first == DateTime.MinValue ? null : DateOnly.FromDateTime(first);
    }

    /// <summary>Fills the Did you mean texts of one page of the Did you mean view, in one statement over the page's queries.</summary>
    /// <param name="range">The reported index and days.</param>
    /// <param name="page">The page's rows, all named queries.</param>
    /// <returns>The rows with the text shown in the most searches over the range (ties: ordinal-first) and the other texts the days recorded, in the same order.</returns>
    private static List<ReportQueryRow> WithDidYouMeanTexts(ReportRange range, List<ReportQueryRow> page)
    {
        // The page's texts are joined in SQL, so they match the daily rows under the column's collation, as the named rows were grouped.
        var parameters = new QueryDataParameters
        {
            { "@IndexName", range.IndexName },
            { "@From", RollupScheduler.Midnight(range.From) },
            { "@To", RollupScheduler.Midnight(range.To) },
        };
        string filter = FilterSql(range, "Daily.", parameters);
        for (int i = 0; i < page.Count; i++)
        {
            parameters.Add($"@Query{i}", page[i].QueryText);
        }

        string values = string.Join(", ", Enumerable.Range(0, page.Count).Select(i => string.Create(CultureInfo.InvariantCulture, $"({i}, @Query{i})")));
        string sql = $"""
            SELECT Page.Position, Daily.DidYouMeanText, SUM(CAST(Daily.DidYouMeanShownSearches AS bigint)) AS Shown
            FROM (VALUES {values}) AS Page (Position, QueryText)
            JOIN LuceneSuite_SearchDaily AS Daily ON Daily.QueryText = Page.QueryText
            WHERE Daily.IndexName = @IndexName AND Daily.Day >= @From AND Daily.Day <= @To AND Daily.DidYouMeanText IS NOT NULL{filter}
            GROUP BY Page.Position, Daily.DidYouMeanText
            """;
        var texts = ConnectionHelper.ExecuteQuery(sql, parameters, QueryTypeEnum.SQLQuery).Tables[0].Rows.Cast<DataRow>()
            .Select(row => (Position: (int)row["Position"], Text: (string)row["DidYouMeanText"], Shown: row["Shown"] is long sum ? sum : 0))
            .ToLookup(row => row.Position);
        return page
            .Select((row, i) => texts[i]
                .OrderByDescending(text => text.Shown)
                .ThenBy(text => text.Text, StringComparer.Ordinal)
                .Select(text => text.Text)
                .ToList() is { Count: > 0 } found
                    ? row with { DidYouMeanText = found[0], DidYouMeanOtherTexts = found[1..] }
                    : row)
            .ToList();
    }

    /// <summary>
    /// One page of the items clicked or converted on in the range from searches of <paramref name="source"/> and <paramref name="languageName"/>
    /// (null: every language; with <c>withoutLanguage</c>, only searches recorded without one) and of the report segment <c>segmentId</c> (0: all
    /// searches), with the item count and range sums; one statement over <see cref="ItemDailyInfo"/>.
    /// </summary>
    public ReportItemPage TopItems(string indexName, DateOnly from, DateOnly to, ItemSort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(take, MaxTake);

        // Constant expressions only: the client's sort never reaches the SQL text.
        string orderBy = sort switch
        {
            ItemSort.ClickedSearches => "ClickedSearches DESC, ItemGuid",
            ItemSort.Conversions => "Conversions DESC, ItemGuid",
            ItemSort.AvgPosition => "CASE WHEN AvgPosition IS NULL THEN 1 ELSE 0 END, AvgPosition, ItemGuid",
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort."),
        };

        var parameters = new QueryDataParameters
        {
            { "@IndexName", range.IndexName },
            { "@From", RollupScheduler.Midnight(range.From) },
            { "@To", RollupScheduler.Midnight(range.To) },
            { "@Skip", skip },
            { "@Take", take },
            { "@MinRow", range.MinRowSearches },
        };
        string sourceFilter = FilterSql(range, string.Empty, parameters);

        // The totals row always comes back, so the count and sums are known even for a page past the end. A segment's item with fewer clicked
        // searches than the minimum is left out of the list and its count, but its clicks and conversions stay in the sums.
        string sql = $"""
            WITH Items AS (
                SELECT ItemGuid,
                    SUM(CAST(ClickedSearches AS bigint)) AS ClickedSearches,
                    SUM(CAST(Conversions AS bigint)) AS Conversions,
                    CAST(SUM(ClickPositionSum) AS decimal(19, 0)) / NULLIF(SUM(CAST(ClickedSearches AS bigint)), 0) AS AvgPosition
                FROM LuceneSuite_ItemDaily
                WHERE IndexName = @IndexName AND Day >= @From AND Day <= @To{sourceFilter}
                GROUP BY ItemGuid
                HAVING SUM(CAST(ClickedSearches AS bigint)) + SUM(CAST(Conversions AS bigint)) > 0)
            SELECT Totals.TotalCount, Totals.TotalClickedSearches, Totals.TotalConversions, Page.ItemGuid, Page.ClickedSearches, Page.Conversions, Page.AvgPosition
            FROM (SELECT COUNT(CASE WHEN ClickedSearches >= @MinRow THEN 1 END) AS TotalCount, ISNULL(SUM(ClickedSearches), 0) AS TotalClickedSearches, ISNULL(SUM(Conversions), 0) AS TotalConversions FROM Items) AS Totals
            OUTER APPLY (SELECT ItemGuid, ClickedSearches, Conversions, AvgPosition FROM Items WHERE ClickedSearches >= @MinRow ORDER BY {orderBy} OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY) AS Page
            ORDER BY {orderBy}
            """;

        var rows = ConnectionHelper.ExecuteQuery(sql, parameters, QueryTypeEnum.SQLQuery).Tables[0].Rows.Cast<DataRow>().ToList();
        var first = rows[0];
        return new ReportItemPage(
            rows.Where(row => row["ItemGuid"] is Guid).Select(row => new ReportItemRow(
                (Guid)row["ItemGuid"],
                (long)row["ClickedSearches"],
                (long)row["Conversions"],
                row["AvgPosition"] is decimal average ? (double)average : null)).ToList(),
            (int)first["TotalCount"],
            (long)first["TotalClickedSearches"],
            (long)first["TotalConversions"]);
    }

    /// <summary>Response time percentiles and histogram of the range, over the searches of <paramref name="source"/> and <paramref name="languageName"/>.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="source">The searches counted.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The latency.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    public ReportLatency Latency(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        var range = Validate(indexName, from, to, source, languageName, withoutLanguage, segmentId);
        var buckets = ToTotals(Summed(range, null).GetEnumerableTypedResult()).LatencyBuckets;
        return new ReportLatency(
            LatencyPercentiles.Of(buckets, 0.50m),
            LatencyPercentiles.Of(buckets, 0.95m),
            LatencyPercentiles.Of(buckets, 0.99m),
            buckets,
            store.ReadWatermark());
    }

    /// <summary>The sources with rolled-up searches of the index in the range.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <returns>The endpoint names and whether page searches exist.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    public ReportSources Sources(string indexName, DateOnly from, DateOnly to)
    {
        var (endpoints, hasNull) = Distinct(Validate(indexName, from, to), nameof(SearchDailyInfo.Endpoint));
        return new ReportSources(endpoints, hasNull);
    }

    /// <summary>The content languages with rolled-up searches of the index in the range.</summary>
    /// <param name="indexName">The reported index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <returns>The language code names and whether searches not limited to a language exist.</returns>
    /// <exception cref="ArgumentException">When the range is invalid (see <see cref="Validate"/>).</exception>
    public ReportLanguages Languages(string indexName, DateOnly from, DateOnly to)
    {
        var (languages, hasNull) = Distinct(Validate(indexName, from, to), nameof(SearchDailyInfo.LanguageName));
        return new ReportLanguages(languages, hasNull);
    }

    /// <summary>The content languages with rolled-up searches of the index over the whole daily retention window, ending today (UTC).</summary>
    /// <param name="indexName">The reported index.</param>
    /// <returns>The language code names and whether searches recorded without a language exist.</returns>
    /// <exception cref="ArgumentException">When the index is blank.</exception>
    internal ReportLanguages RetainedLanguages(string indexName)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return Languages(indexName, today.AddDays(1 - (int)options.Value.Analytics.Retention.DailyRetention.TotalDays), today);
    }

    /// <summary>The distinct values of one nullable column over the daily rows of the range's index and days.</summary>
    /// <param name="range">The index and days.</param>
    /// <param name="column">Endpoint or LanguageName; a constant column name, never input.</param>
    /// <returns>The values ordered ignoring case, and whether a NULL was among them.</returns>
    private (IReadOnlyList<string> Values, bool HasNull) Distinct(ReportRange range, string column)
    {
        // DISTINCT merges spellings the column's collation equates (days roll up apart, so they can differ) and keeps one of them.
        var values = daily.Get()
            .Column(column)
            .Distinct()
            .WhereEquals(nameof(SearchDailyInfo.IndexName), range.IndexName)
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.From))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.To))
            .GetEnumerableTypedResult()
            .Select(row => row.GetValue(column) as string)
            .ToList();
        return ([.. values.OfType<string>().Order(StringComparer.OrdinalIgnoreCase)], values.Contains(null));
    }

    /// <summary>Checks the request and builds its range.</summary>
    /// <param name="indexName">The reported index; not checked against the registered indexes.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="source">The searches counted.</param>
    /// <param name="languageName">The content language counted; null counts every language.</param>
    /// <param name="withoutLanguage">True counts only the searches recorded without a language; <paramref name="languageName"/> must then be null.</param>
    /// <param name="segmentId">The report segment counted; 0 counts all searches.</param>
    /// <returns>The range.</returns>
    /// <exception cref="ArgumentException">
    /// When the index is blank, the language is blank or longer than <see cref="SearchEventInfo.LanguageNameMaxLength"/>, <paramref name="from"/> is
    /// after <paramref name="to"/>, <paramref name="to"/> is after today (UTC), the range is longer than the daily retention, or the segment is negative or does not exist. Reads the segments when one is chosen.
    /// </exception>
    internal ReportRange Validate(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null, bool withoutLanguage = false, int segmentId = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        if (languageName is not null && (string.IsNullOrWhiteSpace(languageName) || languageName.Length > SearchEventInfo.LanguageNameMaxLength))
        {
            throw new ArgumentException($"A language name is not blank and has at most {SearchEventInfo.LanguageNameMaxLength} characters; use null for every language.", nameof(languageName));
        }

        if (withoutLanguage && languageName is not null)
        {
            throw new ArgumentException("Searches without a language have no language name; pass null with them.", nameof(withoutLanguage));
        }

        if (from > to)
        {
            throw new ArgumentException($"From ({from:yyyy-MM-dd}) must not be after To ({to:yyyy-MM-dd}).", nameof(from));
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (to > today)
        {
            throw new ArgumentException($"To ({to:yyyy-MM-dd}) must not be after today ({today:yyyy-MM-dd}, UTC).", nameof(to));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(segmentId);
        // A disabled segment is still valid: its rows keep the history from while it was enabled.
        if (segmentId > 0 && !segments.Get().WhereEquals(nameof(SegmentInfo.SegmentID), segmentId).Column(nameof(SegmentInfo.SegmentID)).TopN(1).Any())
        {
            throw new ArgumentException($"Segment {segmentId} does not exist.", nameof(segmentId));
        }

        var range = new ReportRange(indexName, from, to, source, languageName, withoutLanguage)
        {
            SegmentId = segmentId,
            MinRowSearches = segmentId > 0 ? options.Value.Analytics.MinSegmentRowSearches : 0,
            ExcludedSources = source.IsSuggestible ? options.Value.Suggestions.ExcludedSources : null,
        };
        int maxDays = (int)options.Value.Analytics.Retention.DailyRetention.TotalDays;
        if (range.Days > maxDays)
        {
            throw new ArgumentException($"The range has {range.Days} days; at most {maxDays} (Retention:DailyRetention) are allowed.", nameof(from));
        }

        return range;
    }

    /// <summary>The SQL condition (with a leading AND) that keeps the rows of the range's segment, source and language, adding their parameters.</summary>
    /// <param name="range">The segment, source and language counted.</param>
    /// <param name="prefix">The table alias with its dot, or empty; a constant, never input.</param>
    /// <param name="parameters">
    /// The statement's parameters; receives <c>@SegmentID</c>, <c>@Endpoint</c> for an endpoint source, <c>@Excluded0</c> onward for the excluded
    /// sources and <c>@LanguageName</c> for a named language.
    /// </param>
    /// <returns>The segment condition, then the source and language conditions when they are set.</returns>
    private static string FilterSql(ReportRange range, string prefix, QueryDataParameters parameters)
    {
        // Always: a segment's rows repeat counts already in the rows of all searches.
        parameters.Add("@SegmentID", range.SegmentId);
        string filter = $" AND {prefix}SegmentID = @SegmentID";

        // Parameters, compared under the columns' case-insensitive collation like WhereEquals.
        if (range.Source.IsPages)
        {
            filter += $" AND {prefix}Endpoint IS NULL";
        }
        else if (range.Source.EndpointName is { } endpoint)
        {
            parameters.Add("@Endpoint", endpoint);
            filter += $" AND {prefix}Endpoint = @Endpoint";
        }

        if (range.ExcludedSources is { Count: > 0 } excluded)
        {
            // NOT IN alone would also drop the page searches, whose source is NULL.
            var names = excluded.Select((name, i) =>
            {
                string parameter = string.Create(CultureInfo.InvariantCulture, $"@Excluded{i}");
                parameters.Add(parameter, name.Trim());
                return parameter;
            }).ToList();
            filter += $" AND ({prefix}Endpoint IS NULL OR {prefix}Endpoint NOT IN ({string.Join(", ", names)}))";
        }

        if (range.WithoutLanguage)
        {
            filter += $" AND {prefix}LanguageName IS NULL";
        }
        else if (range.LanguageName is { } language)
        {
            parameters.Add("@LanguageName", language);
            filter += $" AND {prefix}LanguageName = @LanguageName";
        }

        return filter;
    }

    internal static ReportDeltas Deltas(ReportTotals current, ReportTotals previous, bool previousIsPartial)
    {
        double? D(double? now, double? before) => previousIsPartial || now is null || before is null or 0 ? null : (now - before) / before;

        return new ReportDeltas(
            D(current.Searches, previous.Searches),
            D(current.ZeroResultSearches, previous.ZeroResultSearches),
            D(current.ClickedSearches, previous.ClickedSearches),
            D(current.Clicks, previous.Clicks),
            D(current.Conversions, previous.Conversions),
            D(current.SessionDays, previous.SessionDays),
            D(current.NoResultRate, previous.NoResultRate),
            D(current.Ctr, previous.Ctr),
            D(current.ConversionRate, previous.ConversionRate),
            D(current.AvgClickPosition, previous.AvgClickPosition));
    }

    internal static ReportTotals ToTotals(IEnumerable<SearchDailyInfo> rows) => ToTotals(Sums(rows));

    // Positions follow SummedColumns.
    private static ReportTotals ToTotals(long[] sums) =>
        new(sums[0], sums[1], sums[2], sums[3], sums[4], sums[5], sums[6], sums[7], sums[8], sums[9], sums[10], sums[11], sums[12..]);

    private static long[] Sums(IEnumerable<SearchDailyInfo> rows)
    {
        var sums = new long[SummedColumns.Length];
        foreach (var row in rows)
        {
            for (int i = 0; i < sums.Length; i++)
            {
                // SUM over no rows is NULL, read as 0.
                sums[i] += ValidationHelper.GetLong(row.GetValue(SummedColumns[i]), 0, CultureInfo.InvariantCulture);
            }
        }

        return sums;
    }

    private static ReportQueryRow ToRow(string? queryText, ReportTotals totals) => new(
        queryText,
        queryText is { Length: 0 },
        totals.Searches,
        totals.ZeroResultSearches,
        totals.ClickedSearches,
        totals.Clicks,
        totals.Ctr,
        totals.NoResultRate,
        totals.AvgClickPosition,
        LatencyPercentiles.Of(totals.LatencyBuckets, 0.50m),
        LatencyPercentiles.Of(totals.LatencyBuckets, 0.95m),
        totals.DidYouMeanShownSearches,
        totals.DidYouMeanAcceptedSearches,
        totals.DidYouMeanHelpedSearches);

    /// <summary>The summed daily rows of the range's index, days and source, optionally grouped by one column.</summary>
    /// <param name="range">The index, days and source.</param>
    /// <param name="groupBy">The column to group by, or null for one row of sums.</param>
    /// <returns>The query, not yet run.</returns>
    private ObjectQuery<SearchDailyInfo> Summed(ReportRange range, string? groupBy)
    {
        var sums = SummedColumns.Select(column => (IQueryColumn)new AggregatedColumn(AggregationType.Sum, column).As(column));
        var query = range.Apply(daily.Get()
            .WhereEquals(nameof(SearchDailyInfo.IndexName), range.IndexName)
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.From))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(range.To)));
        return groupBy is null
            ? query.Columns(sums.ToArray())
            : query.Columns([new QueryColumn(groupBy), .. sums]).GroupBy(groupBy);
    }
}
