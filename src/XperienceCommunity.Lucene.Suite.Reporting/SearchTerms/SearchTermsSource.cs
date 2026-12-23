using System.Globalization;

using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Lucene.Suite.Reporting.Resources;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Reporting;

// No AllowAssistant: the terms are text visitors typed, which must not leave the site.
[assembly: RegisterReportDataSource<SearchTermsSource>(
    SuiteReporting.SearchTermsSource,
    "{$lucenesuite.reporting.sources.searchterms.name$}",
    Description = "{$lucenesuite.reporting.sources.searchterms.description$}",
    IconName = Icons.Magnifier,
    Permission = ReportingPermissions.MarketingData,
    Filters = [SuiteReporting.IndexFilter],
    DefaultWidth = 6,
    DefaultHeight = 5)]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>
/// The site's searches per search term, from the daily totals of Search reports. Reads only the terms Search reports names, so a rare term, which
/// may be something private a visitor typed, never reaches a dashboard, an export or an email.
/// </summary>
/// <param name="options">Gives how often a term must have been searched to be named.</param>
internal sealed class SearchTermsSource(IOptions<SuiteSearchOptions> options) : SqlReportDataSource<SearchTermsSettings>
{
    /// <summary>Declares the search term and the fields of the Searches data source.</summary>
    /// <param name="source">Collects the tables and fields.</param>
    public override void Describe(SqlReportDataSourceBuilder source) => source
        .DescribeSearches()
        .EmptyHint("{$lucenesuite.reporting.sources.searchterms.emptyhint$}")
        .Dimension<SearchDailyInfo>(SuiteReporting.Fields.Term, "{$lucenesuite.reporting.fields.term$}", d => d.QueryText,
            // Visitors who open a results page without typing anything search for ''.
            labels: term => LuceneSuiteReportingResources.Label(term, "lucenesuite.reporting.term.browse"));

    /// <summary>Counts every search once, and only those of terms that may be named; with the setting, only of terms that found nothing in the range.</summary>
    /// <param name="where">Collects the conditions.</param>
    /// <param name="query">Gives the range.</param>
    /// <param name="settings">The tile's settings.</param>
    public override void Where(WhereCondition where, ReportQuery query, SearchTermsSettings settings)
    {
        where
            .WhereAllSearches($"{SearchDaily.Alias}.")
            .Where(Surfacing.Condition(options.Value.Analytics.Surfacing, SearchDaily.Alias));

        if (settings.OnlyWithoutResults)
        {
            where.Where(FoundNothing(query.Context));
        }
    }

    /// <summary>
    /// Writes the condition that a row's term found nothing at least once in its index. It looks at the term, not the row, so that a listed term
    /// keeps the days on which it found something, and its rates stay right.
    /// </summary>
    /// <param name="context">The range; a tile that ignores the range looks at every kept day.</param>
    /// <returns>The SQL condition; it holds no text people entered.</returns>
    private static string FoundNothing(ReportContext context)
    {
        string range = context.Date == ReportContext.AllDates
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $" AND n.Day >= '{context.From:yyyyMMdd}' AND n.Day <= '{context.To:yyyyMMdd}'");
        return $"EXISTS (SELECT 1 FROM LuceneSuite_SearchDaily n WHERE n.IndexName = {SearchDaily.Alias}.IndexName AND n.QueryText = {SearchDaily.Alias}.QueryText AND n.SegmentID = 0 AND n.ZeroResultSearches > 0{range})";
    }
}
