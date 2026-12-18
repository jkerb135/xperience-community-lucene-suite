namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Rollup output for one (UTC day, index, endpoint, language, counted query text); maps onto <see cref="SearchDailyInfo"/>.</summary>
/// <remarks>
/// The Did you mean counters and text default to "nothing shown", as for rows rolled up before suggestions were measured.
/// A null <see cref="Endpoint"/> is the page searches; a null <see cref="LanguageName"/> the searches not limited to a language.
/// <see cref="SegmentId"/> 0 counts all searches; another value only the searches of that report segment.
/// </remarks>
internal sealed record DailyKpi(
    DateOnly Day,
    string IndexName,
    string QueryText,
    int Searches,
    int ZeroResultSearches,
    int SubmittedSearches,
    int ClickedSearches,
    int Clicks,
    long ClickPositionSum,
    int ConvertedSearches,
    int Conversions,
    int SessionCount,
    IReadOnlyList<int> LatencyBuckets,
    int DidYouMeanShownSearches = 0,
    int DidYouMeanAcceptedSearches = 0,
    int DidYouMeanHelpedSearches = 0,
    int DidYouMeanPopularShownSearches = 0,
    int DidYouMeanPopularAcceptedSearches = 0,
    int DidYouMeanPopularHelpedSearches = 0,
    string? DidYouMeanText = null,
    string? Endpoint = null,
    string? LanguageName = null,
    int SegmentId = 0)
{
    /// <summary>Inclusive upper bounds (ms) of latency buckets 0–8; bucket 9 is the overflow. Fixed, because changing them would make stored days incomparable.</summary>
    internal static readonly int[] LatencyBucketUpperBoundsMs = [10, 25, 50, 100, 250, 500, 1000, 2500, 5000];

    /// <summary>Histogram bucket (0–9) for a latency.</summary>
    internal static int LatencyBucket(int latencyMs)
    {
        int index = Array.FindIndex(LatencyBucketUpperBoundsMs, bound => latencyMs <= bound);
        return index < 0 ? LatencyBucketUpperBoundsMs.Length : index;
    }
}
