using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Reporting;

[assembly: RegisterReportDataSource<SearchesSource>(
    SuiteReporting.SearchesSource,
    "{$lucenesuite.reporting.sources.searches.name$}",
    Description = "{$lucenesuite.reporting.sources.searches.description$}",
    IconName = Icons.Magnifier,
    Permission = ReportingPermissions.MarketingData,
    Filters = [SuiteReporting.IndexFilter])]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>The site's searches per day, index, language and source, from the daily totals of Search reports.</summary>
internal sealed class SearchesSource : SqlReportDataSource
{
    /// <summary>Declares the fields.</summary>
    /// <param name="source">Collects the tables and fields.</param>
    public override void Describe(SqlReportDataSourceBuilder source) => source.DescribeSearches();

    /// <summary>Counts every search once.</summary>
    /// <param name="where">Collects the conditions.</param>
    /// <param name="query">Not used.</param>
    /// <param name="settings">Not used: the tile has no settings.</param>
    public override void Where(WhereCondition where, ReportQuery query, NoReportSettings settings) => where.WhereAllSearches($"{SearchDaily.Alias}.");
}
