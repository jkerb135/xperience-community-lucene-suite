using System.Globalization;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>Surfaced membership in SQL, shared by reports and suggestions so both name exactly the same queries.</summary>
internal static class Surfacing
{
    /// <summary>
    /// The QueryText of every query of <paramref name="indexName"/> that meets the surfacing threshold over all kept days and every source
    /// (pages and endpoints), for use in a WhereIn.
    /// </summary>
    public static ObjectQuery<SearchDailyInfo> Query(IInfoProvider<SearchDailyInfo> daily, string indexName, SuiteSurfacingOptions surfacing) =>
        daily.Get()
            .Column(nameof(SearchDailyInfo.QueryText))
            .WhereEquals(nameof(SearchDailyInfo.IndexName), indexName)
            .WhereNotNull(nameof(SearchDailyInfo.QueryText))
            .GroupBy(nameof(SearchDailyInfo.QueryText))
            // A day has one row per source, so days are counted distinctly; otherwise a query would surface before the privacy threshold. Values are validated ints.
            .Having(string.Create(CultureInfo.InvariantCulture, $"SUM([Searches]) >= {surfacing.MinSearches} AND COUNT(DISTINCT [Day]) >= {surfacing.MinDistinctDays}"));
}
