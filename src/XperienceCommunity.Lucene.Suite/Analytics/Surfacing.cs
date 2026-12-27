using System.Globalization;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Surfaced membership in SQL, shared by reports and suggestions so both name exactly the same queries.</summary>
internal static class Surfacing
{
    /// <summary>
    /// The QueryText of every query of <paramref name="indexName"/> that meets the surfacing threshold over all kept days, every source
    /// (pages and endpoints) except <paramref name="excludedSources"/>, and every language, for use in a WhereIn. A language never names a
    /// query the whole index would not.
    /// </summary>
    /// <param name="daily">Kentico provider of daily KPI rows.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="surfacing">The threshold.</param>
    /// <param name="excludedSources">Sources whose rows are not counted; null or empty counts every source.</param>
    /// <returns>The subquery.</returns>
    public static ObjectQuery<SearchDailyInfo> Query(IInfoProvider<SearchDailyInfo> daily, string indexName, SuiteSurfacingOptions surfacing, IReadOnlyCollection<string>? excludedSources = null) =>
        daily.Get()
            .Column(nameof(SearchDailyInfo.QueryText))
            .WhereEquals(nameof(SearchDailyInfo.IndexName), indexName)
            // All searches: segment rows repeat their counts, and a segment never names a query the whole index would not.
            .WhereEquals(nameof(SearchDailyInfo.SegmentID), 0)
            .WhereNotNull(nameof(SearchDailyInfo.QueryText))
            .ExceptSources(excludedSources)
            .GroupBy(nameof(SearchDailyInfo.QueryText))
            .Having(Threshold(surfacing));

    /// <summary>
    /// The same rule as a SQL condition on rows of several indexes: a row's query must meet the threshold in the row's own index, so indexes
    /// never meet it together.
    /// </summary>
    /// <param name="surfacing">The threshold.</param>
    /// <param name="alias">The alias of the daily KPI rows in the outer query; trusted SQL.</param>
    /// <returns>The condition.</returns>
    public static string Condition(SuiteSurfacingOptions surfacing, string alias) => $"""
        EXISTS (SELECT 1 FROM (
            SELECT IndexName, QueryText FROM LuceneSuite_SearchDaily WHERE SegmentID = 0 GROUP BY IndexName, QueryText HAVING {Threshold(surfacing)}
        ) surfaced WHERE surfaced.IndexName = {alias}.IndexName AND surfaced.QueryText = {alias}.QueryText)
        """;

    /// <summary>The threshold over the daily KPI rows of one query on one index.</summary>
    /// <param name="surfacing">The threshold.</param>
    /// <returns>The HAVING condition.</returns>
    private static string Threshold(SuiteSurfacingOptions surfacing) =>
        // A day has one row per source and language, so days are counted distinctly; otherwise a query would surface before the privacy threshold. Values are validated ints.
        string.Create(CultureInfo.InvariantCulture, $"SUM([Searches]) >= {surfacing.MinSearches} AND COUNT(DISTINCT [Day]) >= {surfacing.MinDistinctDays}");

    /// <summary>Leaves out the daily rows recorded under any of <paramref name="sources"/>; page searches (no source) are always kept.</summary>
    /// <typeparam name="TWhere">The query or condition type, over a daily table with an <c>Endpoint</c> column.</typeparam>
    /// <param name="query">The daily rows query.</param>
    /// <param name="sources">The source names, trimmed here and compared under the column's case-insensitive collation; null or empty keeps every row.</param>
    /// <returns>The narrowed query, or <paramref name="query"/> when there is nothing to leave out.</returns>
    public static TWhere ExceptSources<TWhere>(this TWhere query, IReadOnlyCollection<string>? sources)
        where TWhere : WhereConditionBase<TWhere>, new() =>
        sources is not { Count: > 0 }
            ? query
            // NOT IN alone would also drop the page searches, whose source is NULL.
            : query.Where(where => where
                .WhereNull(nameof(SearchDailyInfo.Endpoint))
                .Or()
                .WhereNotIn(nameof(SearchDailyInfo.Endpoint), sources.Select(name => name.Trim()).ToList()));
}
