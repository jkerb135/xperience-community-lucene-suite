using System.Globalization;
using System.Reflection;

using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Reporting;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using Fields = XperienceCommunity.Lucene.Suite.Reporting.SuiteReporting.Fields;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>What the dashboards of the Reporting package show. The default threshold names a term with at least 5 searches on at least 2 days.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReportingDatabaseTests
{
    private const string A = "reporting-a";
    private const string B = "reporting-b";

    // Bug: a rare search, which may be private, is shown, exported or emailed.
    [DatabaseFact]
    public async Task SearchTerms_LeavesOutTermsWithTooFewSearchesOrDays()
    {
        await LeaveTestContext();
        Seed(
            Row("2030-01-01", A, "common", 3), Row("2030-01-02", A, "common", 2),
            Row("2030-01-01", A, "few", 2), Row("2030-01-02", A, "few", 2),
            Row("2030-01-01", A, "oneday", 50),
            // Rare terms, which the daily totals already hold without their text.
            Row("2030-01-01", A, null, 9), Row("2030-01-02", A, null, 9));

        Assert.Equal(["common|5"], await Terms(null, Fields.Searches));
    }

    // Bug: the searches of several indexes are added up before the threshold, so a term that is rare in each of them is named.
    [DatabaseFact]
    public async Task SearchTerms_AppliesTheThresholdToEachIndexOnItsOwn()
    {
        await LeaveTestContext();
        Seed(
            Row("2030-01-01", A, "split", 3), Row("2030-01-02", B, "split", 3),
            Row("2030-01-01", A, "half", 5), Row("2030-01-02", A, "half", 5), Row("2030-01-02", B, "half", 2));

        Assert.Equal(["half|10"], await Terms(null, Fields.Searches));
        Assert.Empty(await Terms([B], Fields.Searches));
    }

    // Bug: the threshold looks at the dashboard's range only, so a well-known term disappears from a short range.
    [DatabaseFact]
    public async Task SearchTerms_NamesATermThatWasCommonBeforeTheRange()
    {
        await LeaveTestContext();
        Seed(Row("2029-11-01", A, "old", 4), Row("2029-11-02", A, "old", 4), Row("2030-01-02", A, "old", 1));

        Assert.Equal(["old|1"], await Terms(null, Fields.Searches));
    }

    // Bug: the rows that repeat the searches of a report segment are added to the totals, or lift a rare term over the threshold.
    [DatabaseFact]
    public async Task SegmentRows_ChangeNoNumberAndNameNoTerm()
    {
        await LeaveTestContext();
        Seed(
            Row("2030-01-01", A, "common", 5, noResult: 1, clicked: 2, converted: 1), Row("2030-01-02", A, "common", 5),
            Row("2030-01-01", A, "rare", 2), Row("2030-01-02", A, "rare", 2));
        string[] before = await Everything(null);

        RollupDb.CopyAsSegment(5);
        RollupDb.CopyAsSegment(6);

        Assert.Equal(before, await Everything(null));
        Assert.DoesNotContain("rare", string.Join(' ', before), StringComparison.Ordinal);
    }

    // Bug: the rates of the days are averaged or added up, or a day without searches divides by zero.
    [DatabaseFact]
    public async Task Rates_DivideTheTotals_AndAreEmptyWithoutSearches()
    {
        await LeaveTestContext();
        Seed(
            Row("2030-01-01", A, "coffee", 9, noResult: 0, clicked: 9), Row("2030-01-02", A, "coffee", 1, noResult: 1, clicked: 0),
            Row("2030-01-03", A, "coffee", 0));

        Assert.Equal(["0.1|0.9"], await Searches(null, [], Fields.NoResultRate, Fields.ClickThroughRate));
        Assert.Equal(["coffee|0.1|0.9"], await Terms(null, Fields.NoResultRate, Fields.ClickThroughRate));
        Assert.Equal(["2030-01-01|0|1", "2030-01-02|1|0", "2030-01-03||"], await Searches(null, [Fields.Day], Fields.NoResultRate, Fields.ClickThroughRate));
    }

    // Bug: the setting drops the days on which a term found something, so its share of searches without results is always 100%.
    [DatabaseFact]
    public async Task OnlyWithoutResults_DropsTermsThatAlwaysFoundSomething_AndKeepsTheFullNumbersOfTheRest()
    {
        await LeaveTestContext();
        Seed(
            Row("2030-01-01", A, "mixed", 6), Row("2030-01-02", A, "mixed", 2, noResult: 2),
            Row("2030-01-01", A, "found", 5), Row("2030-01-02", A, "found", 5),
            // Found nothing before the range only.
            Row("2029-12-01", A, "fixed", 5, noResult: 5), Row("2030-01-02", A, "fixed", 5));

        Assert.Equal(["mixed|8|2|0.25"],
            await Terms(null, new SearchTermsSettings { OnlyWithoutResults = true }, Fields.Searches, Fields.NoResultSearches, Fields.NoResultRate));
    }

    // Bug: a tile ignores the chosen index and shows the numbers of all of them.
    [DatabaseFact]
    public async Task IndexFilter_NarrowsBothDataSourcesAndBothWidgets()
    {
        await LeaveTestContext();
        SearchDailyInfo[] ofA = [Row("2030-01-01", A, "coffee", 5, noResult: 1, clicked: 2, converted: 1), Row("2030-01-02", A, "coffee", 5)];
        Seed(ofA);
        string[] onlyA = await Everything(null);
        Seed([.. ofA, Row("2030-01-01", B, "coffee", 70, noResult: 7, clicked: 9, converted: 3), Row("2030-01-02", B, "coffee", 70)]);

        Assert.Equal(onlyA, await Everything([A]));
        Assert.All((await Everything(null)).Zip(onlyA), pair => Assert.NotEqual(pair.Second, pair.First));
    }

    // Bug: a mistyped identifier, field or setting, or overlapping tiles, are only noticed when a site creates the dashboard.
    [DatabaseFact]
    public void SearchOverviewDashboard_IsAcceptedByReporting()
    {
        _ = KenticoServices.Value;
        var definition = SearchOverviewDashboard.Define();
        using var services = new ServiceCollection().AddXperienceReporting(options =>
        {
            foreach (var (index, tile) in definition.Tiles.Index())
            {
                options.ReadyMadeTiles.Add(new ReadyMadeTile($"Test.Tile{index}", "Test", tile.Title, tile.ComponentIdentifier)
                {
                    View = tile.View,
                    Properties = tile.Properties,
                    Width = tile.Width,
                    Height = tile.Height,
                });
            }
        }).BuildServiceProvider();

        // Reading the options runs Reporting's checks of ready-made tiles, which are those of a dashboard's tiles; it throws with every problem.
        _ = services.GetRequiredService<IOptions<ReportingOptions>>().Value;

        (int X, int Y)[] cells = [.. definition.Tiles.SelectMany(tile => Enumerable.Range(tile.X, tile.Width).SelectMany(x => Enumerable.Range(tile.Y, tile.Height).Select(y => (x, y))))];
        Assert.Equal(cells.Length, cells.Distinct().Count());
        Assert.All(cells, cell => Assert.InRange(cell.X, 0, 11));
    }

    // Bug: the dashboard doesn't offer the index filter, or one of its data sources or widgets doesn't declare it, so a tile keeps showing every index.
    [DatabaseFact]
    public void SearchOverviewDashboard_EveryTileFollowsTheIndexFilter()
    {
        _ = KenticoServices.Value;
        string[] following = [.. typeof(SuiteReporting).Assembly.GetCustomAttributes()
            .OfType<RegisterReportComponentAttribute>()
            .Where(component => component.Filters.Contains(SuiteReporting.IndexFilter))
            .Select(component => component.Identifier)];

        var definition = SearchOverviewDashboard.Define();
        Assert.Contains(SuiteReporting.IndexFilter, definition.Filters);
        Assert.All(definition.Tiles, tile =>
        {
            Assert.Contains(tile.ComponentIdentifier, following);
            Assert.Empty(tile.Filters);
        });
    }

    /// <summary>Empties the analytics tables and stores daily totals.</summary>
    /// <param name="rows">The totals.</param>
    private static void Seed(params SearchDailyInfo[] rows)
    {
        RollupDb.Reset();
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(rows);
    }

    /// <summary>Creates the totals of a term on a day.</summary>
    /// <param name="day">The day.</param>
    /// <param name="index">The searched index.</param>
    /// <param name="term">The term; null for the searches of rare terms.</param>
    /// <param name="searches">How many searches; all took the shortest time.</param>
    /// <param name="noResult">How many found nothing.</param>
    /// <param name="clicked">How many had a click.</param>
    /// <param name="converted">How many converted, once each.</param>
    /// <returns>The totals.</returns>
    private static SearchDailyInfo Row(string day, string index, string? term, int searches, int noResult = 0, int clicked = 0, int converted = 0)
    {
        var row = new SearchDailyInfo
        {
            Day = DateTime.Parse(day, CultureInfo.InvariantCulture),
            IndexName = index,
            QueryText = term!,
            Searches = searches,
            ZeroResultSearches = noResult,
            SubmittedSearches = searches,
            ClickedSearches = clicked,
            Clicks = clicked,
            ClickPositionSum = clicked,
            ConvertedSearches = converted,
            Conversions = converted,
            SessionCount = 1,
        };
        for (int bucket = 0; bucket < SearchDailyInfo.LatencyBucketCount; bucket++)
        {
            row.SetValue($"LatencyBucket{bucket}", bucket == 0 ? searches : 0);
        }

        return row;
    }

    /// <summary>Creates the context of a tile for January 1 to 5, 2030.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <returns>The context.</returns>
    private static ReportContext Context(string[]? indexes) => new(
        new DateOnly(2030, 1, 1), new DateOnly(2030, 1, 5),
        indexes is null ? new Dictionary<string, IReadOnlyList<string>>() : new Dictionary<string, IReadOnlyList<string>> { [SuiteReporting.IndexFilter] = indexes },
        false);

    /// <summary>Reads the numbers per search term. Reads the database.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <param name="measures">The numbers.</param>
    /// <returns>One text per term, the numbers separated by "|".</returns>
    private static Task<string[]> Terms(string[]? indexes, params string[] measures) => Terms(indexes, new SearchTermsSettings(), measures);

    /// <summary>Reads the numbers per search term. Reads the database.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <param name="settings">The tile's settings.</param>
    /// <param name="measures">The numbers.</param>
    /// <returns>One text per term, the numbers separated by "|".</returns>
    private static async Task<string[]> Terms(string[]? indexes, SearchTermsSettings settings, params string[] measures) => Texts(
        await new SearchTermsSource(Options.Create(new SuiteSearchOptions())).Query(Query(indexes, [Fields.Term], measures), settings, CancellationToken.None));

    /// <summary>Reads the numbers of the Searches data source. Reads the database.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <param name="groupBy">The dimensions; none for one total.</param>
    /// <param name="measures">The numbers.</param>
    /// <returns>One text per group, separated by "|".</returns>
    private static async Task<string[]> Searches(string[]? indexes, string[] groupBy, params string[] measures) => Texts(
        await new SearchesSource().Query(Query(indexes, groupBy, measures), new NoReportSettings(), CancellationToken.None));

    /// <summary>Creates a tile's query.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <param name="groupBy">The dimensions.</param>
    /// <param name="measures">The numbers.</param>
    /// <returns>The query.</returns>
    private static ReportQuery Query(string[]? indexes, string[] groupBy, string[] measures) => new(
        Context(indexes), ReportQueryKind.Aggregate, [.. groupBy.Select(field => new ReportGrouping(field, field == Fields.Day ? ReportGrain.Day : null))], measures, [], null, 100);

    /// <summary>Writes the rows of a result as texts, ordered.</summary>
    /// <param name="result">The result.</param>
    /// <returns>One text per row; days as yyyy-MM-dd, numbers without trailing zeros, nothing for a missing value.</returns>
    private static string[] Texts(ReportRows result) =>
    [
        .. result.Rows.Select(row => string.Join('|', row.Select(value => value switch
        {
            DateTime day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            decimal number => number.ToString("0.######", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        }))).Order(StringComparer.Ordinal),
    ];

    /// <summary>Reads both data sources and both widgets. Reads the database.</summary>
    /// <param name="indexes">The chosen indexes; null for all.</param>
    /// <returns>One text per data source and widget.</returns>
    private static async Task<string[]> Everything(string[]? indexes)
    {
        string[] measures = [Fields.Searches, Fields.NoResultSearches, Fields.NoResultRate, Fields.ClickThroughRate, Fields.Conversions];
        var daily = KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>();
        return
        [
            string.Join(' ', await Searches(indexes, [], measures)),
            string.Join(' ', await Terms(indexes, measures)),
            await Bars(new SearchFunnelWidget(daily)),
            await Bars(new ResponseTimesWidget(daily)),
        ];

        async Task<string> Bars(ReportWidget widget) =>
            string.Join(' ', Assert.IsType<BreakdownResult>(await widget.Load(Context(indexes), CancellationToken.None)).Rows.Select(row => $"{row.Label}={row.Value}"));
    }
}
