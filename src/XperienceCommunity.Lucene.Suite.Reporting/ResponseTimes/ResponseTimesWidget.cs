using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Lucene.Suite.Reporting.Resources;
using XperienceCommunity.Reporting;

[assembly: RegisterReportWidget<ResponseTimesWidget>(
    SuiteReporting.ResponseTimesWidget,
    "{$lucenesuite.reporting.widgets.responsetimes.name$}",
    Description = "{$lucenesuite.reporting.widgets.responsetimes.description$}",
    IconName = Icons.Clock,
    Permission = ReportingPermissions.MarketingData,
    Filters = [SuiteReporting.IndexFilter],
    DefaultWidth = 6,
    DefaultHeight = 4)]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>Shows how many searches took how long, fastest first. A widget, because the Bar view of a data source sorts by size.</summary>
/// <param name="daily">Reads the daily search totals.</param>
internal sealed class ResponseTimesWidget(IInfoProvider<SearchDailyInfo> daily) : ReportWidget
{
    /// <summary>The columns that count the searches of each step of response times, fastest first.</summary>
    private static readonly string[] Buckets = [.. Enumerable.Range(0, SearchDailyInfo.LatencyBucketCount).Select(bucket => $"LatencyBucket{bucket}")];

    /// <summary>Adds up the searches per step of response times over the range and the chosen indexes. Reads the database.</summary>
    /// <param name="context">The range and the chosen indexes.</param>
    /// <param name="cancellationToken">Canceled when the tile times out or the request ends.</param>
    /// <returns>One bar per step; the no-data message when no search has a known response time.</returns>
    public override async Task<ReportResult> Load(ReportContext context, CancellationToken cancellationToken)
    {
        var total = await daily.Sum(context, Buckets, cancellationToken);
        ReportBreakdownRow[] rows = [.. Buckets.Select((column, bucket) => new ReportBreakdownRow(Label(bucket), ValidationHelper.GetInteger(total.GetValue(column), 0)))];
        return rows.All(row => row.Value == 0)
            ? ReportResult.Empty(LuceneSuiteReportingResources.Get("lucenesuite.reporting.nosearches"))
            : new BreakdownResult(rows, ReportFormat.Number);
    }

    /// <summary>Names a step of response times.</summary>
    /// <param name="bucket">The step's position, from 0.</param>
    /// <returns>For example "11–25 ms"; the last step has no upper bound.</returns>
    private static string Label(int bucket)
    {
        int[] bounds = DailyKpi.LatencyBucketUpperBoundsMs;
        return bucket == bounds.Length
            ? LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.responsetimes.over", bounds[^1])
            : LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.responsetimes.range", bucket == 0 ? 0 : bounds[bucket - 1] + 1, bounds[bucket]);
    }
}
