using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Lucene.Suite.Reporting.Resources;
using XperienceCommunity.Reporting;

[assembly: RegisterReportWidget<SearchFunnelWidget>(
    SuiteReporting.SearchFunnelWidget,
    "{$lucenesuite.reporting.widgets.funnel.name$}",
    Description = "{$lucenesuite.reporting.widgets.funnel.description$}",
    IconName = Icons.Funnel,
    Permission = ReportingPermissions.MarketingData,
    Filters = [SuiteReporting.IndexFilter],
    DefaultHeight = 4)]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>Shows how many searches found something, had a click and converted: the funnel of Search reports.</summary>
/// <param name="daily">Reads the daily search totals.</param>
internal sealed class SearchFunnelWidget(IInfoProvider<SearchDailyInfo> daily) : ReportWidget
{
    /// <summary>Adds up the searches of the range and the chosen indexes. Reads the database.</summary>
    /// <param name="context">The range and the chosen indexes.</param>
    /// <param name="cancellationToken">Canceled when the tile times out or the request ends.</param>
    /// <returns>The funnel, without its last step while nothing converted; the no-data message without searches.</returns>
    public override async Task<ReportResult> Load(ReportContext context, CancellationToken cancellationToken)
    {
        var total = await daily.Sum(context,
            [nameof(SearchDailyInfo.Searches), nameof(SearchDailyInfo.ZeroResultSearches), nameof(SearchDailyInfo.ClickedSearches), nameof(SearchDailyInfo.ConvertedSearches)],
            cancellationToken);
        if (total.Searches == 0)
        {
            return ReportResult.Empty(LuceneSuiteReportingResources.Get("lucenesuite.reporting.nosearches"));
        }

        List<ReportBreakdownRow> steps =
        [
            new(LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.funnel.searches"), total.Searches),
            new(LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.funnel.withresults"), total.Searches - total.ZeroResultSearches),
            new(LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.funnel.clicked"), total.ClickedSearches),
        ];

        // Many sites record no conversions; a last step of 0 would look like a problem there.
        if (total.ConvertedSearches > 0)
        {
            steps.Add(new(LuceneSuiteReportingResources.Get("lucenesuite.reporting.widgets.funnel.converted"), total.ConvertedSearches));
        }

        return new BreakdownResult(steps, ReportFormat.Number, BreakdownDisplay.Funnel);
    }
}
