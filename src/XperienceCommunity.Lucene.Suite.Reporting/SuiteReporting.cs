using CMS;

[assembly: AssemblyDiscoverable]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>
/// The identifiers this package registers with XperienceCommunity.Reporting, for tiles, filters and extenders in your own code. Stored
/// dashboards hold them, so they never change.
/// </summary>
public static class SuiteReporting
{
    /// <summary>The <b>Search index</b> filter; its values are the names of the site's Lucene indexes.</summary>
    public const string IndexFilter = "LuceneSuite.Index";

    /// <summary>The <b>Searches</b> data source: how many searches there were and what became of them.</summary>
    public const string SearchesSource = "LuceneSuite.Searches";

    /// <summary>The <b>Search terms</b> data source: the same numbers per search term. Its settings are <see cref="SearchTermsSettings"/>.</summary>
    public const string SearchTermsSource = "LuceneSuite.SearchTerms";

    /// <summary>The <b>Search funnel</b> widget: how many searches found something, were clicked and converted.</summary>
    public const string SearchFunnelWidget = "LuceneSuite.SearchFunnel";

    /// <summary>The <b>Search response times</b> widget: how many searches took how long.</summary>
    public const string ResponseTimesWidget = "LuceneSuite.ResponseTimes";

    /// <summary>The code name of the <b>Search overview</b> dashboard, which <see cref="SearchOverviewDashboard.Define"/> defines.</summary>
    public const string SearchOverviewDashboard = "LuceneSuite.SearchOverview";

    /// <summary>The measures and dimensions of the two data sources, for the views of tiles defined in code.</summary>
    public static class Fields
    {
        /// <summary>The UTC day a search started on; both data sources follow the dashboard's range by it.</summary>
        public const string Day = "Day";

        /// <summary>The search term; only <see cref="SearchTermsSource"/> has it.</summary>
        public const string Term = "Term";

        /// <summary>The searched index. Selecting one on a chart sets <see cref="IndexFilter"/>.</summary>
        public const string Index = "Index";

        /// <summary>The content language a search was limited to.</summary>
        public const string Language = "Language";

        /// <summary>The search or endpoint a search came from.</summary>
        public const string Source = "Source";

        /// <summary>Measure: searches.</summary>
        public const string Searches = "Searches";

        /// <summary>Measure: searches that found nothing.</summary>
        public const string NoResultSearches = "NoResultSearches";

        /// <summary>Measure: the share of searches that found nothing.</summary>
        public const string NoResultRate = "NoResultRate";

        /// <summary>Measure: the share of searches with a click on a result.</summary>
        public const string ClickThroughRate = "ClickThroughRate";

        /// <summary>Measure: conversions that followed a search.</summary>
        public const string Conversions = "Conversions";
    }
}
