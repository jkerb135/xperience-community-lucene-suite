using CMS.DataEngine;

namespace XperienceCommunity.Lucene.Suite.Analytics.Reports;

/// <summary>
/// One index, an inclusive UTC day range, and the source and content language of the searches counted (all sources and every language by
/// default). <see cref="WithoutLanguage"/> counts only the searches recorded without a language instead.
/// </summary>
internal sealed record ReportRange(string IndexName, DateOnly From, DateOnly To, SuiteSearchSource Source = default, string? LanguageName = null, bool WithoutLanguage = false)
{
    /// <summary>The report segment counted: 0 (the default) counts all searches, another ID only the searches of that segment.</summary>
    public int SegmentId { get; init; }

    /// <summary>
    /// Fewest searches a query row, or clicked searches an item row, needs over the range to be shown by its text or GUID; 0 shows every row.
    /// Set for a report segment, whose rows could otherwise show the searches of a single visitor.
    /// </summary>
    public int MinRowSearches { get; init; }

    /// <summary>
    /// The sources whose searches are not counted, and which do not count toward the surfacing threshold: <c>LuceneSuite:Suggestions:ExcludedSources</c>
    /// for <see cref="SuiteSearchSource.Suggestible"/>; null counts every source.
    /// </summary>
    public IReadOnlyCollection<string>? ExcludedSources { get; init; }

    /// <summary>Number of days in the range.</summary>
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>The equal-length range ending the day before <see cref="From"/>.</summary>
    public ReportRange Previous => this with { From = From.AddDays(-Days), To = From.AddDays(-1) };

    /// <summary>Restricts <paramref name="where"/> to the rows of the range's segment, source and language, of a daily table.</summary>
    /// <typeparam name="TWhere">The query or condition type.</typeparam>
    /// <param name="where">The condition to extend.</param>
    /// <returns><paramref name="where"/> limited to the segment, and to the source, excluded sources and language when they are set.</returns>
    /// <remarks>
    /// The segment is always applied: a segment's rows repeat counts already in the rows of all searches, so summing both would double count.
    /// The language is a parameter compared under the column's case-insensitive collation.
    /// </remarks>
    public TWhere Apply<TWhere>(TWhere where)
        where TWhere : WhereConditionBase<TWhere>, new()
    {
        var filtered = Source.Apply(where.WhereEquals(nameof(SearchDailyInfo.SegmentID), SegmentId)).ExceptSources(ExcludedSources);
        return WithoutLanguage ? filtered.WhereNull(nameof(SearchDailyInfo.LanguageName))
            : LanguageName is { } language ? filtered.WhereEquals(nameof(SearchDailyInfo.LanguageName), language)
            : filtered;
    }
}

/// <summary>Summed rollup counts with their rates; a rate is null when its denominator is zero.</summary>
/// <remarks>The Did you mean counts are logical searches that showed a suggestion, followed it, and followed it to at least one result.</remarks>
internal sealed record ReportTotals(
    long Searches,
    long ZeroResultSearches,
    long SubmittedSearches,
    long ClickedSearches,
    long Clicks,
    long ClickPositionSum,
    long ConvertedSearches,
    long Conversions,
    long SessionDays,
    long DidYouMeanShownSearches,
    long DidYouMeanAcceptedSearches,
    long DidYouMeanHelpedSearches,
    IReadOnlyList<long> LatencyBuckets)
{
    public double? NoResultRate => Rate(ZeroResultSearches, Searches);

    public double? Ctr => Rate(ClickedSearches, Searches);

    public double? ConversionRate => Rate(ConvertedSearches, Searches);

    public double? AvgClickPosition => Rate(ClickPositionSum, Clicks);

    /// <summary>Helped ÷ shown searches; null when no suggestion was shown.</summary>
    public double? DidYouMeanHelpedRate => Rate(DidYouMeanHelpedSearches, DidYouMeanShownSearches);

    internal static double? Rate(long numerator, long denominator) => denominator == 0 ? null : (double)numerator / denominator;
}

/// <summary>Relative change (current − previous) / previous per metric; null when the previous value is null or zero, or the previous period is partial.</summary>
internal sealed record ReportDeltas(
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

internal sealed record ReportOverview(
    ReportTotals Current,
    ReportTotals Previous,
    ReportDeltas Deltas,
    DateOnly? FirstDataDay,
    bool PreviousIsPartial,
    DateOnly? CompleteThrough);

/// <summary>One trend day; <see cref="IsComplete"/> is false for days after the rollup watermark.</summary>
internal sealed record ReportDay(
    DateOnly Day,
    long Searches,
    long ZeroResultSearches,
    long ClickedSearches,
    long ConvertedSearches,
    long Clicks,
    long ClickPositionSum,
    long SessionDays,
    double? Ctr,
    bool IsComplete,
    long DidYouMeanShownSearches = 0,
    long DidYouMeanAcceptedSearches = 0,
    long DidYouMeanHelpedSearches = 0);

internal sealed record ReportTrend(IReadOnlyList<ReportDay> Days, DateOnly? CompleteThrough);

/// <summary>A histogram percentile: the upper bound of its bucket, or <see cref="IsOverflow"/> (over the last bound) with a null value.</summary>
internal sealed record LatencyPercentile(int? Ms, bool IsOverflow);

/// <summary>A query table row; <see cref="QueryText"/> is null for the "(other)" row.</summary>
/// <remarks>
/// <see cref="DidYouMeanText"/> and <see cref="DidYouMeanOtherTexts"/> are filled in the <see cref="QuerySort.DidYouMean"/> view only: the suggestion shown
/// in the most searches over the range, and the other suggestion texts the range's days recorded for the query (null when none).
/// </remarks>
internal sealed record ReportQueryRow(
    string? QueryText,
    bool IsBrowse,
    long Searches,
    long ZeroResultSearches,
    long ClickedSearches,
    long Clicks,
    double? Ctr,
    double? NoResultRate,
    double? AvgClickPosition,
    LatencyPercentile? LatencyP50,
    LatencyPercentile? LatencyP95,
    long DidYouMeanShownSearches = 0,
    long DidYouMeanAcceptedSearches = 0,
    long DidYouMeanHelpedSearches = 0,
    string? DidYouMeanText = null,
    IReadOnlyList<string>? DidYouMeanOtherTexts = null);

/// <summary>A page of surfaced queries; <see cref="Other"/> sums everything else in range and is never paged.</summary>
internal sealed record ReportQueryPage(IReadOnlyList<ReportQueryRow> Rows, ReportQueryRow? Other, int TotalCount, DateOnly? CompleteThrough);

internal sealed record ReportLatency(LatencyPercentile? P50, LatencyPercentile? P95, LatencyPercentile? P99, IReadOnlyList<long> Buckets, DateOnly? CompleteThrough);

/// <summary>An item's sums over a range; <see cref="AvgClickPosition"/> is null without clicked searches.</summary>
internal sealed record ReportItemRow(Guid ItemGuid, long ClickedSearches, long Conversions, double? AvgClickPosition);

/// <summary>A page of items; <see cref="TotalCount"/> and the sums cover every item in range.</summary>
internal sealed record ReportItemPage(IReadOnlyList<ReportItemRow> Rows, int TotalCount, long ClickedSearches, long Conversions);

/// <summary>The sources with searches in a range.</summary>
/// <param name="Endpoints">Endpoint names, one spelling per name ignoring case, ordered ignoring case.</param>
/// <param name="HasPageSearches">Whether any page search was rolled up in the range.</param>
internal sealed record ReportSources(IReadOnlyList<string> Endpoints, bool HasPageSearches);

/// <summary>The content languages with searches in a range.</summary>
/// <param name="LanguageNames">Language code names, one spelling per name ignoring case, ordered ignoring case.</param>
/// <param name="HasUnlimitedSearches">Whether any search not limited to a language was rolled up in the range.</param>
internal sealed record ReportLanguages(IReadOnlyList<string> LanguageNames, bool HasUnlimitedSearches);

/// <summary>Item orders: the counts descending, the average position ascending with items without clicks last; ties by ItemGuid.</summary>
internal enum ItemSort
{
    ClickedSearches,
    Conversions,
    AvgPosition,
}

/// <summary>Query table views; <see cref="DidYouMean"/> lists only queries that showed a suggestion, most shown first.</summary>
internal enum QuerySort
{
    Searches,
    NoResults,
    LowestCtr,
    Slowest,
    DidYouMean,
}
