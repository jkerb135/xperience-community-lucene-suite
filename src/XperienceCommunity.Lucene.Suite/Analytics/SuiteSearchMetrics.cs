using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Analytics.Reports;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Orders of <see cref="ISuiteSearchMetrics.Queries"/>; ties by query text.</summary>
public enum SuiteMetricsQuerySort
{
    /// <summary>Most searches first.</summary>
    Searches,

    /// <summary>Only queries with searches without results, most such searches first.</summary>
    NoResults,

    /// <summary>Lowest click-through rate first; queries without a rate last.</summary>
    LowestCtr,

    /// <summary>Highest p95 response time first.</summary>
    Slowest,

    /// <summary>Only queries that showed a Did you mean suggestion, most shown first; the only order that fills the suggestion texts.</summary>
    DidYouMean,
}

/// <summary>Orders of <see cref="ISuiteSearchMetrics.TopItems"/>; ties by item GUID.</summary>
public enum SuiteMetricsItemSort
{
    /// <summary>Most clicked searches first.</summary>
    ClickedSearches,

    /// <summary>Most conversions first.</summary>
    Conversions,

    /// <summary>Best (lowest) average click position first; items without clicks last.</summary>
    AvgPosition,
}

/// <summary>Summed counts of a range with their rates; a rate is null when its denominator is zero.</summary>
/// <param name="Searches">Logical searches (a search and its next pages and refinements count once).</param>
/// <param name="ZeroResultSearches">Searches that found nothing.</param>
/// <param name="SubmittedSearches">Searches the visitor submitted, as opposed to search-as-you-type.</param>
/// <param name="ClickedSearches">Searches with at least one result click.</param>
/// <param name="Clicks">Result clicks.</param>
/// <param name="ConvertedSearches">Searches followed by at least one conversion.</param>
/// <param name="Conversions">Conversions attributed to searches.</param>
/// <param name="SessionDays">Search sessions, each counted once per UTC day.</param>
/// <param name="DidYouMeanShownSearches">Searches that showed a Did you mean suggestion.</param>
/// <param name="DidYouMeanAcceptedSearches">Searches whose suggestion the visitor followed.</param>
/// <param name="DidYouMeanHelpedSearches">Searches whose followed suggestion found at least one result.</param>
/// <param name="NoResultRate">Zero-result searches ÷ searches.</param>
/// <param name="Ctr">Clicked searches ÷ searches.</param>
/// <param name="ConversionRate">Converted searches ÷ searches.</param>
/// <param name="AvgClickPosition">Average 1-based position of clicked results.</param>
/// <param name="DidYouMeanHelpedRate">Helped ÷ shown searches.</param>
public sealed record SuiteMetricsTotals(
    long Searches,
    long ZeroResultSearches,
    long SubmittedSearches,
    long ClickedSearches,
    long Clicks,
    long ConvertedSearches,
    long Conversions,
    long SessionDays,
    long DidYouMeanShownSearches,
    long DidYouMeanAcceptedSearches,
    long DidYouMeanHelpedSearches,
    double? NoResultRate,
    double? Ctr,
    double? ConversionRate,
    double? AvgClickPosition,
    double? DidYouMeanHelpedRate);

/// <summary>Relative change (current − previous) ÷ previous per metric; null when the previous value is null or zero, or the previous period is partial.</summary>
/// <param name="Searches">Change in searches.</param>
/// <param name="ZeroResultSearches">Change in zero-result searches.</param>
/// <param name="ClickedSearches">Change in clicked searches.</param>
/// <param name="Clicks">Change in clicks.</param>
/// <param name="Conversions">Change in conversions.</param>
/// <param name="SessionDays">Change in session days.</param>
/// <param name="NoResultRate">Change in the no-result rate.</param>
/// <param name="Ctr">Change in the click-through rate.</param>
/// <param name="ConversionRate">Change in the conversion rate.</param>
/// <param name="AvgClickPosition">Change in the average click position.</param>
public sealed record SuiteMetricsDeltas(
    double? Searches,
    double? ZeroResultSearches,
    double? ClickedSearches,
    double? Clicks,
    double? Conversions,
    double? SessionDays,
    double? NoResultRate,
    double? Ctr,
    double? ConversionRate,
    double? AvgClickPosition);

/// <summary>Totals of a range and of the equal-length range before it.</summary>
/// <param name="Current">The requested range.</param>
/// <param name="Previous">The range of the same length ending the day before the requested one.</param>
/// <param name="Deltas">Relative changes from <paramref name="Previous"/> to <paramref name="Current"/>.</param>
/// <param name="FirstDataDay">The index's first rolled-up day, or null before any rollup.</param>
/// <param name="PreviousIsPartial">True when the previous range starts before <paramref name="FirstDataDay"/>; its deltas are then null.</param>
/// <param name="CompleteThrough">The last rolled-up UTC day; later days are not counted yet.</param>
public sealed record SuiteMetricsOverview(
    SuiteMetricsTotals Current,
    SuiteMetricsTotals Previous,
    SuiteMetricsDeltas Deltas,
    DateOnly? FirstDataDay,
    bool PreviousIsPartial,
    DateOnly? CompleteThrough);

/// <summary>One UTC day of the trend.</summary>
/// <param name="Day">The UTC day.</param>
/// <param name="Searches">Logical searches.</param>
/// <param name="ZeroResultSearches">Searches that found nothing.</param>
/// <param name="ClickedSearches">Searches with at least one result click.</param>
/// <param name="ConvertedSearches">Searches followed by a conversion.</param>
/// <param name="Clicks">Result clicks.</param>
/// <param name="SessionDays">Search sessions of the day.</param>
/// <param name="Ctr">Clicked searches ÷ searches; null without searches.</param>
/// <param name="AvgClickPosition">Average 1-based position of clicked results; null without clicks.</param>
/// <param name="IsComplete">False for days after the last rollup; their counts are not final.</param>
/// <param name="DidYouMeanShownSearches">Searches that showed a Did you mean suggestion.</param>
/// <param name="DidYouMeanAcceptedSearches">Searches whose suggestion the visitor followed.</param>
/// <param name="DidYouMeanHelpedSearches">Searches whose followed suggestion found at least one result.</param>
public sealed record SuiteMetricsDay(
    DateOnly Day,
    long Searches,
    long ZeroResultSearches,
    long ClickedSearches,
    long ConvertedSearches,
    long Clicks,
    long SessionDays,
    double? Ctr,
    double? AvgClickPosition,
    bool IsComplete,
    long DidYouMeanShownSearches,
    long DidYouMeanAcceptedSearches,
    long DidYouMeanHelpedSearches);

/// <summary>The daily trend of a range.</summary>
/// <param name="Days">One entry per day of the range, in order.</param>
/// <param name="CompleteThrough">The last rolled-up UTC day.</param>
public sealed record SuiteMetricsTrend(IReadOnlyList<SuiteMetricsDay> Days, DateOnly? CompleteThrough);

/// <summary>A response time percentile, read from a histogram: the upper bound of its bucket in milliseconds, or over the top bucket.</summary>
/// <param name="Milliseconds">The bucket's upper bound; null when <paramref name="IsOverTopBucket"/>.</param>
/// <param name="IsOverTopBucket">True when the percentile is slower than the histogram's highest bound.</param>
public sealed record SuiteMetricsLatencyValue(int? Milliseconds, bool IsOverTopBucket);

/// <summary>One query's sums over a range.</summary>
/// <param name="QueryText">The query as recorded (lowercased, whitespace collapsed, emails and long numbers replaced); null for the Other row, empty for searches without text.</param>
/// <param name="IsBrowse">True for searches without text (browsing).</param>
/// <param name="HasPlaceholder">True when the text contains an {email} or {number} placeholder, so a rule or synonym made from it would never match.</param>
/// <param name="Searches">Logical searches.</param>
/// <param name="ZeroResultSearches">Searches that found nothing.</param>
/// <param name="ClickedSearches">Searches with at least one result click.</param>
/// <param name="Clicks">Result clicks.</param>
/// <param name="Ctr">Clicked searches ÷ searches.</param>
/// <param name="NoResultRate">Zero-result searches ÷ searches.</param>
/// <param name="AvgClickPosition">Average 1-based position of clicked results; null without clicks.</param>
/// <param name="LatencyP50">Median response time; null without measured searches.</param>
/// <param name="LatencyP95">95th percentile response time; null without measured searches.</param>
/// <param name="DidYouMeanShownSearches">Searches that showed a Did you mean suggestion.</param>
/// <param name="DidYouMeanAcceptedSearches">Searches whose suggestion the visitor followed.</param>
/// <param name="DidYouMeanHelpedSearches">Searches whose followed suggestion found at least one result.</param>
/// <param name="DidYouMeanText">The suggestion shown in the most searches; set in the <see cref="SuiteMetricsQuerySort.DidYouMean"/> order only, null in the others.</param>
/// <param name="DidYouMeanOtherTexts">The other suggestions shown for the query; set in the <see cref="SuiteMetricsQuerySort.DidYouMean"/> order only, empty in the others.</param>
public sealed record SuiteMetricsQuery(
    string? QueryText,
    bool IsBrowse,
    bool HasPlaceholder,
    long Searches,
    long ZeroResultSearches,
    long ClickedSearches,
    long Clicks,
    double? Ctr,
    double? NoResultRate,
    double? AvgClickPosition,
    SuiteMetricsLatencyValue? LatencyP50,
    SuiteMetricsLatencyValue? LatencyP95,
    long DidYouMeanShownSearches,
    long DidYouMeanAcceptedSearches,
    long DidYouMeanHelpedSearches,
    string? DidYouMeanText,
    IReadOnlyList<string> DidYouMeanOtherTexts);

/// <summary>A page of named queries.</summary>
/// <param name="Rows">The page's rows.</param>
/// <param name="Other">The sum of every query below the surfacing threshold, or null when there is none; never paged.</param>
/// <param name="TotalCount">Named queries in the order's full list.</param>
/// <param name="CompleteThrough">The last rolled-up UTC day.</param>
public sealed record SuiteMetricsQueryPage(IReadOnlyList<SuiteMetricsQuery> Rows, SuiteMetricsQuery? Other, int TotalCount, DateOnly? CompleteThrough);

/// <summary>One item's sums over a range.</summary>
/// <param name="ItemGuid">The content item.</param>
/// <param name="ClickedSearches">Searches in which the item was clicked.</param>
/// <param name="Conversions">Conversions attributed to the item's clicks.</param>
/// <param name="AvgClickPosition">Average 1-based position at which it was clicked; null without clicks.</param>
public sealed record SuiteMetricsItem(Guid ItemGuid, long ClickedSearches, long Conversions, double? AvgClickPosition);

/// <summary>A page of items; the count and sums cover every item in range.</summary>
/// <param name="Rows">The page's rows.</param>
/// <param name="TotalCount">Items clicked or converted in range.</param>
/// <param name="ClickedSearches">Clicked searches over all items.</param>
/// <param name="Conversions">Conversions over all items.</param>
public sealed record SuiteMetricsItemPage(IReadOnlyList<SuiteMetricsItem> Rows, int TotalCount, long ClickedSearches, long Conversions);

/// <summary>Response time percentiles of a range; each is null without measured searches.</summary>
/// <param name="P50">Median.</param>
/// <param name="P95">95th percentile.</param>
/// <param name="P99">99th percentile.</param>
/// <param name="CompleteThrough">The last rolled-up UTC day.</param>
public sealed record SuiteMetricsLatency(SuiteMetricsLatencyValue? P50, SuiteMetricsLatencyValue? P95, SuiteMetricsLatencyValue? P99, DateOnly? CompleteThrough);

/// <summary>The sources with searches in a range.</summary>
/// <param name="Endpoints">Endpoint names, ordered ignoring case; names that differ only by case are listed once.</param>
/// <param name="HasPageSearches">Whether the range has page searches (searches recorded without an endpoint).</param>
public sealed record SuiteMetricsSources(IReadOnlyList<string> Endpoints, bool HasPageSearches);

/// <summary>The content languages with searches in a range.</summary>
/// <param name="LanguageNames">Language code names, ordered ignoring case; names that differ only by case are listed once.</param>
/// <param name="HasUnlimitedSearches">Whether the range has searches not limited to a language, including searches recorded before languages were.</param>
public sealed record SuiteMetricsLanguages(IReadOnlyList<string> LanguageNames, bool HasUnlimitedSearches);

/// <summary>Reads the Search reports numbers through <see cref="SearchReportService"/> and maps them to the public records.</summary>
/// <param name="reports">The reports page's own queries.</param>
/// <param name="indexes">Kentico's registered Lucene indexes.</param>
internal sealed class SuiteSearchMetrics(SearchReportService reports, ILuceneIndexManager indexes) : ISuiteSearchMetrics
{
    /// <inheritdoc/>
    public SuiteMetricsOverview Overview(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null)
    {
        var overview = reports.Overview(Registered(indexName), from, to, source, languageName);
        var d = overview.Deltas;
        return new(
            Totals(overview.Current),
            Totals(overview.Previous),
            new(d.Searches, d.ZeroResultSearches, d.ClickedSearches, d.Clicks, d.Conversions, d.SessionDays, d.NoResultRate, d.Ctr, d.ConversionRate, d.AvgClickPosition),
            overview.FirstDataDay,
            overview.PreviousIsPartial,
            overview.CompleteThrough);
    }

    /// <inheritdoc/>
    public SuiteMetricsTrend Trend(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null)
    {
        var trend = reports.Trend(Registered(indexName), from, to, source, languageName);
        return new(
            [.. trend.Days.Select(day => new SuiteMetricsDay(
                day.Day,
                day.Searches,
                day.ZeroResultSearches,
                day.ClickedSearches,
                day.ConvertedSearches,
                day.Clicks,
                day.SessionDays,
                day.Ctr,
                day.Clicks == 0 ? null : (double)day.ClickPositionSum / day.Clicks,
                day.IsComplete,
                day.DidYouMeanShownSearches,
                day.DidYouMeanAcceptedSearches,
                day.DidYouMeanHelpedSearches))],
            trend.CompleteThrough);
    }

    /// <inheritdoc/>
    public SuiteMetricsQueryPage Queries(string indexName, DateOnly from, DateOnly to, SuiteMetricsQuerySort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null)
    {
        var internalSort = sort switch
        {
            SuiteMetricsQuerySort.Searches => QuerySort.Searches,
            SuiteMetricsQuerySort.NoResults => QuerySort.NoResults,
            SuiteMetricsQuerySort.LowestCtr => QuerySort.LowestCtr,
            SuiteMetricsQuerySort.Slowest => QuerySort.Slowest,
            SuiteMetricsQuerySort.DidYouMean => QuerySort.DidYouMean,
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort."),
        };
        var page = reports.Queries(Registered(indexName), from, to, internalSort, skip, take, source, languageName);
        return new([.. page.Rows.Select(Query)], page.Other is null ? null : Query(page.Other), page.TotalCount, page.CompleteThrough);
    }

    /// <inheritdoc/>
    public SuiteMetricsItemPage TopItems(string indexName, DateOnly from, DateOnly to, SuiteMetricsItemSort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null)
    {
        var internalSort = sort switch
        {
            SuiteMetricsItemSort.ClickedSearches => ItemSort.ClickedSearches,
            SuiteMetricsItemSort.Conversions => ItemSort.Conversions,
            SuiteMetricsItemSort.AvgPosition => ItemSort.AvgPosition,
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown sort."),
        };
        var page = reports.TopItems(Registered(indexName), from, to, internalSort, skip, take, source, languageName);
        return new(
            [.. page.Rows.Select(row => new SuiteMetricsItem(row.ItemGuid, row.ClickedSearches, row.Conversions, row.AvgClickPosition))],
            page.TotalCount,
            page.ClickedSearches,
            page.Conversions);
    }

    /// <inheritdoc/>
    public SuiteMetricsLatency Latency(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null)
    {
        var latency = reports.Latency(Registered(indexName), from, to, source, languageName);
        return new(Latency(latency.P50), Latency(latency.P95), Latency(latency.P99), latency.CompleteThrough);
    }

    /// <inheritdoc/>
    public SuiteMetricsSources Sources(string indexName, DateOnly from, DateOnly to)
    {
        var sources = reports.Sources(Registered(indexName), from, to);
        return new(sources.Endpoints, sources.HasPageSearches);
    }

    /// <inheritdoc/>
    public SuiteMetricsLanguages Languages(string indexName, DateOnly from, DateOnly to)
    {
        var languages = reports.Languages(Registered(indexName), from, to);
        return new(languages.LanguageNames, languages.HasUnlimitedSearches);
    }

    /// <summary>Returns <paramref name="indexName"/> when Kentico has a Lucene index of that name.</summary>
    /// <param name="indexName">The requested index.</param>
    /// <exception cref="ArgumentException">When the name is blank or no such index is registered, so a typo is not read as "no searches".</exception>
    private string Registered(string indexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        return indexes.GetIndex(indexName) is null
            ? throw new ArgumentException($"Lucene index '{indexName}' is not registered.", nameof(indexName))
            : indexName;
    }

    /// <summary>Maps summed totals, leaving out the histogram and the position sum.</summary>
    /// <param name="totals">The report totals.</param>
    private static SuiteMetricsTotals Totals(ReportTotals totals) => new(
        totals.Searches,
        totals.ZeroResultSearches,
        totals.SubmittedSearches,
        totals.ClickedSearches,
        totals.Clicks,
        totals.ConvertedSearches,
        totals.Conversions,
        totals.SessionDays,
        totals.DidYouMeanShownSearches,
        totals.DidYouMeanAcceptedSearches,
        totals.DidYouMeanHelpedSearches,
        totals.NoResultRate,
        totals.Ctr,
        totals.ConversionRate,
        totals.AvgClickPosition,
        totals.DidYouMeanHelpedRate);

    /// <summary>Maps a query row, flagging placeholder texts as the reports page does.</summary>
    /// <param name="row">The report row.</param>
    internal static SuiteMetricsQuery Query(ReportQueryRow row) => new(
        row.QueryText,
        row.IsBrowse,
        row.QueryText is { } text
            && (text.Contains(QueryScrubber.EmailPlaceholder, StringComparison.Ordinal) || text.Contains(QueryScrubber.NumberPlaceholder, StringComparison.Ordinal)),
        row.Searches,
        row.ZeroResultSearches,
        row.ClickedSearches,
        row.Clicks,
        row.Ctr,
        row.NoResultRate,
        row.AvgClickPosition,
        Latency(row.LatencyP50),
        Latency(row.LatencyP95),
        row.DidYouMeanShownSearches,
        row.DidYouMeanAcceptedSearches,
        row.DidYouMeanHelpedSearches,
        row.DidYouMeanText,
        row.DidYouMeanOtherTexts ?? []);

    /// <summary>Maps a histogram percentile; null stays null.</summary>
    /// <param name="value">The report percentile.</param>
    private static SuiteMetricsLatencyValue? Latency(LatencyPercentile? value) =>
        value is null ? null : new(value.Ms, value.IsOverflow);
}
