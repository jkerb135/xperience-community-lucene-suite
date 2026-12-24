using CMS.ContentEngine;
using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Reporting.Resources;
using XperienceCommunity.Reporting;

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>What the data sources and widgets of this package share when they read the daily search totals.</summary>
internal static class SearchDaily
{
    /// <summary>The alias of the daily totals in the data sources' queries.</summary>
    public const string Alias = "d";

    /// <summary>Declares the daily totals with their day, the dimensions index, language and source, the index filter and the measures.</summary>
    /// <param name="source">Collects the tables and fields.</param>
    /// <returns>The builder.</returns>
    public static SqlReportDataSourceBuilder DescribeSearches(this SqlReportDataSourceBuilder source) => source
        .From<SearchDailyInfo>(Alias)
        .LeftJoin<SearchDailyInfo, ContentLanguageInfo>("l", d => d.LanguageName, l => l.ContentLanguageName)
        .TimeDimension<SearchDailyInfo>(SuiteReporting.Fields.Day, "{$lucenesuite.reporting.fields.day$}", d => d.Day)
        .Dimension<SearchDailyInfo>(SuiteReporting.Fields.Index, "{$lucenesuite.reporting.fields.index$}", d => d.IndexName)
        .LinksTo<SearchDailyInfo>(SuiteReporting.IndexFilter, d => d.IndexName)
        // A language deleted since keeps its code name. '' stands for searches without a language or source, which get a name of their own.
        .Dimension(SuiteReporting.Fields.Language, "{$lucenesuite.reporting.fields.language$}",
            $"COALESCE(l.{nameof(ContentLanguageInfo.ContentLanguageDisplayName)}, {Alias}.{nameof(SearchDailyInfo.LanguageName)}, '')",
            labels: language => LuceneSuiteReportingResources.Label(language, "lucenesuite.reporting.language.none"))
        .Dimension(SuiteReporting.Fields.Source, "{$lucenesuite.reporting.fields.source$}",
            $"COALESCE({Alias}.{nameof(SearchDailyInfo.Endpoint)}, '')",
            labels: endpoint => LuceneSuiteReportingResources.Label(endpoint, "lucenesuite.reporting.source.pages"))
        .FilterBy<SearchDailyInfo>(SuiteReporting.IndexFilter, d => d.IndexName)
        .Sum<SearchDailyInfo>(SuiteReporting.Fields.Searches, "{$lucenesuite.reporting.fields.searches$}", d => d.Searches, ReportFormat.Number)
        .Sum<SearchDailyInfo>(SuiteReporting.Fields.NoResultSearches, "{$lucenesuite.reporting.fields.noresultsearches$}", d => d.ZeroResultSearches, ReportFormat.Number)
        .LowerIsBetter()
        .RateOfSearches(SuiteReporting.Fields.NoResultRate, "{$lucenesuite.reporting.fields.noresultrate$}", nameof(SearchDailyInfo.ZeroResultSearches))
        .LowerIsBetter()
        .RateOfSearches(SuiteReporting.Fields.ClickThroughRate, "{$lucenesuite.reporting.fields.clickthroughrate$}", nameof(SearchDailyInfo.ClickedSearches))
        .Sum<SearchDailyInfo>(SuiteReporting.Fields.Conversions, "{$lucenesuite.reporting.fields.conversions$}", d => d.Conversions, ReportFormat.Number);

    /// <summary>
    /// Keeps the rows that count all searches. The other rows repeat the searches that matched a report segment, so reading them too would count
    /// those searches twice.
    /// </summary>
    /// <typeparam name="TWhere">The query or condition type.</typeparam>
    /// <param name="where">The query or condition.</param>
    /// <param name="alias">What the column name starts with in the query, such as <c>d.</c>; empty for none.</param>
    /// <returns>The narrowed query or condition.</returns>
    public static TWhere WhereAllSearches<TWhere>(this TWhere where, string alias = "")
        where TWhere : WhereConditionBase<TWhere>, new() =>
        where.WhereEquals($"{alias}{nameof(SearchDailyInfo.SegmentID)}", 0);

    /// <summary>Adds up columns of the daily totals over a tile's range and chosen indexes. Reads the database.</summary>
    /// <param name="daily">Reads the daily totals.</param>
    /// <param name="context">The range and the chosen indexes.</param>
    /// <param name="columns">The names of the number columns to add up.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One row with the sums in the same columns; 0 without searches.</returns>
    public static async Task<SearchDailyInfo> Sum(this IInfoProvider<SearchDailyInfo> daily, ReportContext context, IEnumerable<string> columns, CancellationToken cancellationToken)
    {
        var query = daily.Get()
            .Columns([.. columns.Select(column => new AggregatedColumn(AggregationType.Sum, column).As(column))])
            .WhereAllSearches()
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), context.From.ToDateTime(TimeOnly.MinValue))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), context.To.ToDateTime(TimeOnly.MinValue));
        if (context.Filters.TryGetValue(SuiteReporting.IndexFilter, out var indexes))
        {
            query = query.WhereIn(nameof(SearchDailyInfo.IndexName), [.. indexes]);
        }

        return (await query.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single();
    }

    /// <summary>Declares a share of the searches: the total of a column divided by the total of searches, and no value for a group without searches.</summary>
    /// <param name="source">Collects the field.</param>
    /// <param name="identifier">The measure's identifier.</param>
    /// <param name="displayName">The name people see.</param>
    /// <param name="column">The column that counts the searches of the share.</param>
    /// <returns>The builder.</returns>
    private static SqlReportDataSourceBuilder RateOfSearches(this SqlReportDataSourceBuilder source, string identifier, string displayName, string column) =>
        source.Measure(identifier, displayName,
            $"CAST(SUM({Alias}.{column}) AS decimal(19, 6)) / NULLIF(SUM({Alias}.{nameof(SearchDailyInfo.Searches)}), 0)", ReportFormat.Percent, additive: false);
}
