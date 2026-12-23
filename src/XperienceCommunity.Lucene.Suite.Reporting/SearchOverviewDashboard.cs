using XperienceCommunity.Lucene.Suite.Reporting.Resources;
using XperienceCommunity.Reporting;

using Fields = XperienceCommunity.Lucene.Suite.Reporting.SuiteReporting.Fields;

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>The ready-made <b>Search overview</b> dashboard.</summary>
public static class SearchOverviewDashboard
{
    /// <summary>Defines the dashboard. Its titles are in the current thread's language, and are stored as they are when the dashboard is created.</summary>
    /// <returns>The definition, for <see cref="DashboardProvisioner.Ensure"/>. Call it only after Kentico has started, because it reads localized texts.</returns>
    public static DashboardDefinition Define() => new(SuiteReporting.SearchOverviewDashboard, Text("name"),
    [
        new(SuiteReporting.SearchesSource, Text("searches"), 0, 0, 3, 3) { View = ReportView.Number(Fields.Searches, compare: true) },
        new(SuiteReporting.SearchesSource, Text("noresults"), 3, 0, 3, 3) { View = ReportView.Number(Fields.NoResultRate, compare: true) },
        new(SuiteReporting.SearchesSource, Text("clickthroughrate"), 6, 0, 3, 3) { View = ReportView.Number(Fields.ClickThroughRate, compare: true) },
        new(SuiteReporting.SearchesSource, Text("conversions"), 9, 0, 3, 3) { View = ReportView.Number(Fields.Conversions, compare: true) },

        new(SuiteReporting.SearchesSource, Text("overtime"), 0, 3, 8, 4) { View = ReportView.Line([Fields.Searches, Fields.NoResultSearches]) },
        new(SuiteReporting.SearchFunnelWidget, Text("funnel"), 8, 3, 4, 4),

        new(SuiteReporting.SearchTermsSource, Text("topterms"), 0, 7, 6, 5)
        {
            View = ReportView.Table([Fields.Term], [Fields.Searches, Fields.ClickThroughRate, Fields.Conversions], topN: 50),
        },
        new(SuiteReporting.SearchTermsSource, Text("termswithoutresults"), 6, 7, 6, 5)
        {
            View = ReportView.Table([Fields.Term], [Fields.NoResultSearches, Fields.Searches, Fields.NoResultRate], topN: 50),
            Properties = new SearchTermsSettings { OnlyWithoutResults = true },
        },

        new(SuiteReporting.SearchesSource, Text("byindex"), 0, 12, 6, 4) { View = ReportView.Bar(Fields.Index, Fields.Searches) },
        new(SuiteReporting.ResponseTimesWidget, Text("responsetimes"), 6, 12, 6, 4),
    ]);

    /// <summary>Gives a text of the dashboard.</summary>
    /// <param name="key">The end of its key.</param>
    /// <returns>The text.</returns>
    private static string Text(string key) => LuceneSuiteReportingResources.Get($"lucenesuite.reporting.dashboard.{key}");
}
