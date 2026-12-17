namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// Reads the search metrics shown in Search reports, for one index and an inclusive range of UTC days. Read-only; every call queries the
/// database and caches nothing.
/// </summary>
/// <remarks>
/// Only rolled-up days are counted (see the <c>CompleteThrough</c> values). Query texts are visitor input with emails and long numbers
/// replaced by placeholders; other personal data can remain, so do not expose the results publicly.
/// Every method counts the searches of a <see cref="SuiteSearchSource"/>; "All" sums every source.
/// </remarks>
public interface ISuiteSearchMetrics
{
    /// <summary>Totals and rates for the range and the equal-length range before it, with their relative changes.</summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <param name="source">The searches counted: <see cref="SuiteSearchSource.All"/> (the default), the page searches, or one endpoint's.</param>
    /// <returns>The overview, as the Search reports tiles show it.</returns>
    /// <exception cref="ArgumentException">When the index is blank or not registered, <paramref name="from"/> is after <paramref name="to"/>, <paramref name="to"/> is after today, or the range is longer than <c>Retention:DailyRetention</c>.</exception>
    SuiteMetricsOverview Overview(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default);

    /// <summary>One row per day of the range, days without searches included.</summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <param name="source">The searches counted: <see cref="SuiteSearchSource.All"/> (the default), the page searches, or one endpoint's.</param>
    /// <returns>The daily trend.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Overview"/>.</exception>
    SuiteMetricsTrend Trend(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default);

    /// <summary>
    /// A page of named queries in the given order, and the <see cref="SuiteMetricsQueryPage.Other"/> row summing every query below the surfacing
    /// threshold (<c>LuceneSuite:Analytics:Surfacing</c>). The threshold is met over every source, so each source names the same queries,
    /// with their counts within that source.
    /// </summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <param name="sort">The order, and for <see cref="SuiteMetricsQuerySort.NoResults"/> and <see cref="SuiteMetricsQuerySort.DidYouMean"/> the rows kept.</param>
    /// <param name="skip">Rows to skip; at least 0.</param>
    /// <param name="take">Rows to return; 1 to 200.</param>
    /// <param name="source">The searches counted: <see cref="SuiteSearchSource.All"/> (the default), the page searches, or one endpoint's.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Overview"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="skip"/> or <paramref name="take"/> is out of range.</exception>
    SuiteMetricsQueryPage Queries(string indexName, DateOnly from, DateOnly to, SuiteMetricsQuerySort sort, int skip, int take, SuiteSearchSource source = default);

    /// <summary>A page of the items clicked or converted from search results.</summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <param name="sort">The order.</param>
    /// <param name="skip">Rows to skip; at least 0.</param>
    /// <param name="take">Rows to return; 1 to 200.</param>
    /// <param name="source">The searches counted: <see cref="SuiteSearchSource.All"/> (the default), the page searches, or one endpoint's.</param>
    /// <returns>The page, with the count and sums of every item in range.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Overview"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="skip"/> or <paramref name="take"/> is out of range.</exception>
    SuiteMetricsItemPage TopItems(string indexName, DateOnly from, DateOnly to, SuiteMetricsItemSort sort, int skip, int take, SuiteSearchSource source = default);

    /// <summary>Response time percentiles over the range.</summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <param name="source">The searches counted: <see cref="SuiteSearchSource.All"/> (the default), the page searches, or one endpoint's.</param>
    /// <returns>p50, p95 and p99.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Overview"/>.</exception>
    SuiteMetricsLatency Latency(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default);

    /// <summary>The sources with searches in the range: the endpoint names, and whether page searches exist.</summary>
    /// <param name="indexName">A registered Kentico Lucene index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day; not after today.</param>
    /// <returns>The sources, each usable as a <see cref="SuiteSearchSource"/>.</returns>
    /// <exception cref="ArgumentException">As for <see cref="Overview"/>.</exception>
    SuiteMetricsSources Sources(string indexName, DateOnly from, DateOnly to);
}
