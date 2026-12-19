using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SuiteSearchMetricsTests
{
    [Fact]
    public void UnregisteredOrBlankIndex_Throws_BeforeAnyQuery()
    {
        // A null report service proves nothing is queried: the index check throws first.
        var metrics = new SuiteSearchMetrics(null!, new NamedIndexes("known"));
        var day = new DateOnly(2030, 1, 1);

        Assert.Contains("'typo'", Assert.Throws<ArgumentException>(() => metrics.Overview("typo", day, day)).Message);
        Assert.Throws<ArgumentException>(() => metrics.Trend("typo", day, day));
        Assert.Throws<ArgumentException>(() => metrics.Queries("typo", day, day, SuiteMetricsQuerySort.Searches, 0, 10));
        Assert.Throws<ArgumentException>(() => metrics.TopItems("typo", day, day, SuiteMetricsItemSort.Conversions, 0, 10));
        Assert.Throws<ArgumentException>(() => metrics.Latency(" ", day, day));
    }

    [Fact]
    public void EndpointSource_RejectsABlankOrTooLongName()
    {
        Assert.Throws<ArgumentException>(() => SuiteSearchSource.Endpoint(" "));
        Assert.Throws<ArgumentException>(() => SuiteSearchSource.Endpoint(new string('e', SearchEventInfo.EndpointMaxLength + 1)));
        Assert.NotEqual(SuiteSearchSource.All, SuiteSearchSource.Endpoint(new string('e', SearchEventInfo.EndpointMaxLength)));
    }

    [Fact]
    public void QueryRows_FlagPlaceholders_AndOtherTextsAreNeverNull()
    {
        static ReportQueryRow Row(string? text) => new(text, text is { Length: 0 }, 1, 0, 0, 0, null, null, null, null, null);

        Assert.True(SuiteSearchMetrics.Query(Row("order {number}")).HasPlaceholder);
        Assert.True(SuiteSearchMetrics.Query(Row("{email}")).HasPlaceholder);
        Assert.False(SuiteSearchMetrics.Query(Row("coffee")).HasPlaceholder);
        Assert.False(SuiteSearchMetrics.Query(Row(null)).HasPlaceholder);
        Assert.True(SuiteSearchMetrics.Query(Row("")).IsBrowse);
        Assert.Empty(SuiteSearchMetrics.Query(Row("coffee")).DidYouMeanOtherTexts);
    }

    [Fact]
    public void AddLuceneSuite_RegistersTheMetrics_AndKeepsAHostRegistration()
    {
        var services = new ServiceCollection().AddLuceneSuite();
        Assert.Equal(typeof(SuiteSearchMetrics), Assert.Single(services, service => service.ServiceType == typeof(ISuiteSearchMetrics)).ImplementationType);

        var hosted = new ServiceCollection().AddSingleton<ISuiteSearchMetrics, HostMetrics>().AddLuceneSuite();
        Assert.Equal(typeof(HostMetrics), Assert.Single(hosted, service => service.ServiceType == typeof(ISuiteSearchMetrics)).ImplementationType);
    }

    /// <summary>
    /// Asserts every property of <paramref name="actual"/> that <paramref name="expected"/> also has, by name, holds the same value,
    /// following nested records and lists; latency percentiles compare by value and bound. Returns the names compared.
    /// </summary>
    internal static List<string> AssertSameNamed(object? expected, object? actual, string path = "")
    {
        var compared = new List<string>();
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && (actual is null || actual is IEnumerable { } empty && !empty.Cast<object>().Any()), $"{path}: {expected} vs {actual}");
            return compared;
        }

        if (expected is LatencyPercentile percentile && actual is SuiteMetricsLatencyValue value)
        {
            Assert.Equal((percentile.Ms, percentile.IsOverflow), (value.Milliseconds, value.IsOverTopBucket));
            return [path];
        }

        if (actual is string || actual.GetType().IsValueType)
        {
            Assert.True(Equals(expected, actual), $"{path}: expected {expected}, got {actual}");
            return [path];
        }

        if (actual is IEnumerable list)
        {
            var expectedItems = ((IEnumerable)expected).Cast<object?>().ToList();
            var actualItems = list.Cast<object?>().ToList();
            Assert.True(expectedItems.Count == actualItems.Count, $"{path}: {expectedItems.Count} vs {actualItems.Count} items");
            for (int i = 0; i < actualItems.Count; i++)
            {
                compared.AddRange(AssertSameNamed(expectedItems[i], actualItems[i], $"{path}[{i}]"));
            }

            return compared;
        }

        foreach (var property in actual.GetType().GetProperties().Where(property => property.Name != "EqualityContract"))
        {
            if (expected.GetType().GetProperty(property.Name) is { } source)
            {
                compared.AddRange(AssertSameNamed(source.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}"));
            }
        }

        return compared;
    }

    /// <summary>Knows exactly the given index names.</summary>
    private sealed class NamedIndexes(params string[] names) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) =>
            names.Contains(indexName) ? (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex)) : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>A host's own metrics service, for the registration test.</summary>
    private sealed class HostMetrics : ISuiteSearchMetrics
    {
        public SuiteMetricsOverview Overview(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null) => throw new NotSupportedException();

        public SuiteMetricsTrend Trend(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null) => throw new NotSupportedException();

        public SuiteMetricsQueryPage Queries(string indexName, DateOnly from, DateOnly to, SuiteMetricsQuerySort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null) =>
            throw new NotSupportedException();

        public SuiteMetricsItemPage TopItems(string indexName, DateOnly from, DateOnly to, SuiteMetricsItemSort sort, int skip, int take, SuiteSearchSource source = default, string? languageName = null) =>
            throw new NotSupportedException();

        public SuiteMetricsLatency Latency(string indexName, DateOnly from, DateOnly to, SuiteSearchSource source = default, string? languageName = null) => throw new NotSupportedException();

        public SuiteMetricsSources Sources(string indexName, DateOnly from, DateOnly to) => throw new NotSupportedException();

        public SuiteMetricsLanguages Languages(string indexName, DateOnly from, DateOnly to) => throw new NotSupportedException();
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class SuiteSearchMetricsDatabaseTests
{
    private const string Index = SearchReportDatabaseTests.Index;
    private static readonly DateOnly From = new(2030, 1, 21);
    private static readonly DateOnly To = new(2030, 1, 30);

    [DatabaseFact]
    public void EveryMethodAndSort_EqualsTheReportsPage()
    {
        SearchReportDatabaseTests.Seed();
        var reports = SearchReportDatabaseTests.Service();
        var metrics = Metrics(reports);

        var overview = metrics.Overview(Index, From, To);
        var compared = SuiteSearchMetricsTests.AssertSameNamed(reports.Overview(Index, From, To), overview);
        Assert.Contains(".Current.Ctr", compared);
        Assert.Contains(".Deltas.NoResultRate", compared);

        // A partial previous period keeps every delta null.
        Assert.True(metrics.Overview(Index, From.AddDays(-1), To) is { PreviousIsPartial: true, Deltas.Searches: null, Deltas.Ctr: null });

        var trend = reports.Trend(Index, From, To);
        var mappedTrend = metrics.Trend(Index, From, To);
        SuiteSearchMetricsTests.AssertSameNamed(trend, mappedTrend);
        Assert.Equal(
            trend.Days.Select(day => day.Clicks == 0 ? (double?)null : (double)day.ClickPositionSum / day.Clicks),
            mappedTrend.Days.Select(day => day.AvgClickPosition));

        foreach (var sort in Enum.GetValues<SuiteMetricsQuerySort>())
        {
            var expected = reports.Queries(Index, From, To, Enum.Parse<QuerySort>(sort.ToString()), 0, 50);
            SuiteSearchMetricsTests.AssertSameNamed(expected, metrics.Queries(Index, From, To, sort, 0, 50));
        }

        SuiteSearchMetricsTests.AssertSameNamed(reports.Latency(Index, From, To), metrics.Latency(Index, From, To));
    }

    [DatabaseFact]
    public void TopItems_EveryOrder_EqualsTheReportsPage()
    {
        SearchReportDatabaseTests.SeedItems();
        var reports = SearchReportDatabaseTests.Service();
        var metrics = Metrics(reports);

        foreach (var sort in Enum.GetValues<SuiteMetricsItemSort>())
        {
            var expected = reports.TopItems(Index, From, To, Enum.Parse<ItemSort>(sort.ToString()), 0, 2);
            var actual = metrics.TopItems(Index, From, To, sort, 0, 2);
            Assert.NotEmpty(actual.Rows);
            SuiteSearchMetricsTests.AssertSameNamed(expected, actual);
        }
    }

    [DatabaseFact]
    public void DidYouMeanTexts_AreSetInTheirOrderOnly()
    {
        SearchReportDatabaseTests.SeedDidYouMean();
        var reports = SearchReportDatabaseTests.Service();
        var metrics = Metrics(reports);

        var view = metrics.Queries(Index, From, To, SuiteMetricsQuerySort.DidYouMean, 0, 50);
        SuiteSearchMetricsTests.AssertSameNamed(reports.Queries(Index, From, To, QuerySort.DidYouMean, 0, 50), view);
        Assert.Equal("columbia", view.Rows[0].DidYouMeanText);
        Assert.Equal(["colombo"], view.Rows[0].DidYouMeanOtherTexts);

        var bySearches = metrics.Queries(Index, From, To, SuiteMetricsQuerySort.Searches, 0, 50);
        Assert.Contains(bySearches.Rows, row => row.DidYouMeanShownSearches > 0);
        Assert.All(bySearches.Rows, row => Assert.True(row.DidYouMeanText is null && row.DidYouMeanOtherTexts.Count == 0));
    }

    [DatabaseFact]
    public void InvalidRangesAndPaging_FailLikeTheReportsPage()
    {
        var reports = SearchReportDatabaseTests.Service();
        var metrics = Metrics(reports);
        var future = new DateOnly(2030, 2, 1);

        Assert.Equal(
            Assert.Throws<ArgumentException>(() => reports.Trend(Index, From, future)).Message,
            Assert.Throws<ArgumentException>(() => metrics.Trend(Index, From, future)).Message);
        Assert.Equal(
            Assert.Throws<ArgumentException>(() => reports.Overview(Index, To, From)).Message,
            Assert.Throws<ArgumentException>(() => metrics.Overview(Index, To, From)).Message);
        Assert.Equal(
            Assert.Throws<ArgumentException>(() => reports.Latency(Index, new DateOnly(2020, 1, 1), To)).Message,
            Assert.Throws<ArgumentException>(() => metrics.Latency(Index, new DateOnly(2020, 1, 1), To)).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => metrics.Queries(Index, From, To, SuiteMetricsQuerySort.Searches, 0, 201));
        Assert.Throws<ArgumentOutOfRangeException>(() => metrics.TopItems(Index, From, To, SuiteMetricsItemSort.Conversions, -1, 10));
    }

    [DatabaseTheory]
    [InlineData(nameof(ISuiteSearchMetrics.Overview), 9, 3, 6)]
    [InlineData(nameof(ISuiteSearchMetrics.Trend), 9, 3, 6)]
    [InlineData(nameof(ISuiteSearchMetrics.Queries), 8, 3, 5)]
    [InlineData(nameof(ISuiteSearchMetrics.TopItems), 3, 1, 2)]
    [InlineData(nameof(ISuiteSearchMetrics.Latency), 1000, 25, 1000)]
    public void EveryMethod_CountsTheSourcesSearches_AllBeingTheirSum(string method, long all, long pages, long endpoint)
    {
        SeedSources();
        var metrics = Metrics(SearchReportDatabaseTests.Service());
        long Measure(SuiteSearchSource source) => method switch
        {
            nameof(ISuiteSearchMetrics.Overview) => metrics.Overview(Index, From, To, source).Current.Searches,
            nameof(ISuiteSearchMetrics.Trend) => metrics.Trend(Index, From, To, source).Days.Sum(day => day.Searches),
            // Surfacing is decided over every source, so "oil" is named in each, with that source's searches.
            nameof(ISuiteSearchMetrics.Queries) => metrics.Queries(Index, From, To, SuiteMetricsQuerySort.Searches, 0, 50, source).Rows.Single(row => row.QueryText == "oil").Searches,
            nameof(ISuiteSearchMetrics.TopItems) => metrics.TopItems(Index, From, To, SuiteMetricsItemSort.ClickedSearches, 0, 10, source).ClickedSearches,
            _ => metrics.Latency(Index, From, To, source).P50!.Milliseconds!.Value,
        };

        // Endpoint names compare ignoring case.
        Assert.Equal((all, pages, endpoint), (Measure(SuiteSearchSource.All), Measure(SuiteSearchSource.Pages), Measure(SuiteSearchSource.Endpoint("/API/STORE"))));
        Assert.Equal(Measure(default), Measure(SuiteSearchSource.All));
    }

    // Bug: a list of popular searches read with the suggestible source shows a chat assistant's recorded questions (a source in
    // Suggestions:ExcludedSources) to every visitor, or names a query that meets the surfacing threshold only through those questions.
    [DatabaseFact]
    public void Queries_OfTheSuggestibleSource_NeverNameAQueryOfAnExcludedSource_AndNameTheSameUnderAnotherSource()
    {
        SeedExcludedSource();
        var metrics = Metrics(SearchReportDatabaseTests.Service(ExcludingBurl()));
        IEnumerable<(string?, long)> Named(SuiteSearchSource source) =>
            metrics.Queries(Index, From, To, SuiteMetricsQuerySort.Searches, 0, 50, source).Rows.Select(row => (row.QueryText, row.Searches)).OrderBy(row => row.QueryText);

        // Every query meets the surfacing threshold over all sources.
        Assert.Equal([("bowl gouge", 6L), ("burl question", 6L), ("propped", 6L)], Named(SuiteSearchSource.All));
        Assert.Equal([("bowl gouge", 6L)], Named(SuiteSearchSource.Suggestible));
    }

    // Bug: the suggestible source counts an excluded source's searches or clicks, or leaves out the page searches, whose source is NULL.
    [DatabaseFact]
    public void OverviewAndTopItems_OfTheSuggestibleSource_CountEverySourceButTheExcludedOnes()
    {
        SeedExcludedSource();
        var metrics = Metrics(SearchReportDatabaseTests.Service(ExcludingBurl()));

        Assert.Equal(7, metrics.Overview(Index, From, To, SuiteSearchSource.Suggestible).Current.Searches);
        Assert.Equal(5, metrics.TopItems(Index, From, To, SuiteMetricsItemSort.ClickedSearches, 0, 10, SuiteSearchSource.Suggestible).ClickedSearches);
    }

    [DatabaseFact]
    public void Sources_ListTheEndpointsAndPageSearchesOfTheRange_AndAnUnknownEndpointCountsNothing()
    {
        SeedSources();
        var metrics = Metrics(SearchReportDatabaseTests.Service());
        var range = metrics.Sources(Index, From, To);
        var lastDay = metrics.Sources(Index, To, To);

        Assert.Equal(["/api/store"], range.Endpoints);
        Assert.True(range.HasPageSearches);
        Assert.Equal(["/api/store"], lastDay.Endpoints);
        Assert.False(lastDay.HasPageSearches);
        Assert.Equal(0, metrics.Overview(Index, From, To, SuiteSearchSource.Endpoint("/api/other")).Current.Searches);
    }

    [DatabaseTheory]
    [InlineData(nameof(ISuiteSearchMetrics.Overview), 6, 3, 2)]
    [InlineData(nameof(ISuiteSearchMetrics.Trend), 6, 3, 2)]
    [InlineData(nameof(ISuiteSearchMetrics.Queries), 6, 3, 2)]
    [InlineData(nameof(ISuiteSearchMetrics.TopItems), 4, 1, 2)]
    [InlineData(nameof(ISuiteSearchMetrics.Latency), 25, 25, 1000)]
    public void EveryMethod_CountsOnlyTheLanguagesSearches_AndEveryLanguageWithoutOne(string method, long all, long english, long german)
    {
        SeedLanguages();
        var metrics = Metrics(SearchReportDatabaseTests.Service());
        long? Measure(string? languageName) => method switch
        {
            nameof(ISuiteSearchMetrics.Overview) => metrics.Overview(Index, From, To, languageName: languageName).Current.Searches,
            nameof(ISuiteSearchMetrics.Trend) => metrics.Trend(Index, From, To, languageName: languageName).Days.Sum(day => day.Searches),
            // "oil" meets the surfacing threshold only over every language, and is still named in each, with that language's searches.
            nameof(ISuiteSearchMetrics.Queries) => metrics.Queries(Index, From, To, SuiteMetricsQuerySort.Searches, 0, 50, languageName: languageName).Rows.SingleOrDefault(row => row.QueryText == "oil")?.Searches,
            nameof(ISuiteSearchMetrics.TopItems) => metrics.TopItems(Index, From, To, SuiteMetricsItemSort.ClickedSearches, 0, 10, languageName: languageName).ClickedSearches,
            _ => metrics.Latency(Index, From, To, languageName: languageName).P50?.Milliseconds,
        };

        // Language names compare ignoring case.
        Assert.Equal((all, english, german), (Measure(null), Measure("en"), Measure("DE")));
        Assert.True(Measure("fr") is null or 0);
    }

    [DatabaseFact]
    public void Languages_ListTheRecordedLanguagesOfTheRange_AndTheirCountsAddUpWithTheUnlimitedSearches()
    {
        SeedLanguages();
        var metrics = Metrics(SearchReportDatabaseTests.Service());

        var range = metrics.Languages(Index, From, To);
        var lastDay = metrics.Languages(Index, new DateOnly(2030, 1, 22), new DateOnly(2030, 1, 22));

        Assert.Equal(["de", "en"], range.LanguageNames);
        Assert.True(range.HasUnlimitedSearches);
        Assert.Equal(["de"], lastDay.LanguageNames);
        Assert.False(lastDay.HasUnlimitedSearches);
        // One search was not limited to a language.
        Assert.Equal(
            metrics.Overview(Index, From, To).Current.Searches,
            range.LanguageNames.Sum(language => metrics.Overview(Index, From, To, languageName: language).Current.Searches) + 1);
        Assert.Throws<ArgumentException>(() => metrics.Overview(Index, From, To, languageName: " "));
        Assert.Throws<ArgumentException>(() => metrics.Trend(Index, From, To, languageName: new string('l', SearchEventInfo.LanguageNameMaxLength + 1)));
    }

    /// <summary>
    /// Daily rows of the metrics index: "oil" in English (3 searches on 01-21, 25 ms bucket), in German (2 on 01-22, 1000 ms bucket) and not
    /// limited to a language (1 on 01-23, 25 ms bucket), and one item clicked once in English, twice in German and once without a language.
    /// </summary>
    internal static void SeedLanguages()
    {
        RollupDb.Reset();
        static SearchDailyInfo Row(string day, int searches, int bucket, string? languageName)
        {
            var buckets = new int[SearchDailyInfo.LatencyBucketCount];
            buckets[bucket] = searches;
            return DailyRollupStore.ToInfo(new DailyKpi(
                DateOnly.Parse(day, CultureInfo.InvariantCulture), Index, "oil", searches, 0, searches, 0, 0, 0, 0, 0, 1, buckets, LanguageName: languageName));
        }

        static ItemDailyInfo Item(int clicked, string? languageName) => DailyRollupStore.ToInfo(
            new ItemKpi(new DateOnly(2030, 1, 21), Index, SearchReportDatabaseTests.ItemA, clicked, clicked, 0, LanguageName: languageName));

        var services = KenticoServices.Value;
        services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert([Row("2030-01-21", 3, 1, "en"), Row("2030-01-22", 2, 6, "de"), Row("2030-01-23", 1, 1, null)]);
        services.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkInsert([Item(1, "en"), Item(2, "de"), Item(1, null)]);
    }

    /// <summary>
    /// Daily rows of the metrics index: "oil" from pages (3 searches, 25 ms bucket) and from "/api/store" (5, 1000 ms bucket) on 01-21 and 01-22,
    /// an endpoint-only "rare" search on 01-30, and one item clicked once from pages and twice from the endpoint.
    /// </summary>
    internal static void SeedSources()
    {
        RollupDb.Reset();
        static SearchDailyInfo Row(string day, string query, int searches, int bucket, string? endpoint)
        {
            var buckets = new int[SearchDailyInfo.LatencyBucketCount];
            buckets[bucket] = searches;
            var info = DailyRollupStore.ToInfo(new DailyKpi(DateOnly.Parse(day, CultureInfo.InvariantCulture), Index, query, searches, 0, searches, 0, 0, 0, 0, 0, 1, buckets));
            info.Endpoint = endpoint;
            return info;
        }

        static ItemDailyInfo Item(int clicked, string? endpoint) => DailyRollupStore.ToInfo(
            new ItemKpi(new DateOnly(2030, 1, 21), Index, SearchReportDatabaseTests.ItemA, clicked, clicked, 0, endpoint));

        var services = KenticoServices.Value;
        services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            Row("2030-01-21", "oil", 2, 1, null),
            Row("2030-01-22", "oil", 1, 1, null),
            Row("2030-01-21", "oil", 3, 6, "/api/store"),
            Row("2030-01-22", "oil", 2, 6, "/api/store"),
            Row("2030-01-30", "rare", 1, 6, "/api/store"),
        ]);
        services.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkInsert([Item(1, null), Item(2, "/api/store")]);
    }

    /// <summary>
    /// Seeds, under the default surfacing threshold (5 searches on 2 days): "burl question" searched only through the excluded source Burl (its
    /// name in two cases), "bowl gouge" only through pages and an endpoint, and "propped" once on a page and 5 times through Burl; and clicked
    /// searches of 1 from pages, 2 from Burl and 4 from an endpoint.
    /// </summary>
    private static void SeedExcludedSource()
    {
        RollupDb.Reset();
        static SearchDailyInfo Row(string day, string query, int searches, string? endpoint)
        {
            var info = DailyRollupStore.ToInfo(new DailyKpi(DateOnly.Parse(day, CultureInfo.InvariantCulture), Index, query, searches, 0, searches, 0, 0, 0, 0, 0, 1, new int[SearchDailyInfo.LatencyBucketCount]));
            info.Endpoint = endpoint;
            return info;
        }

        static ItemDailyInfo Item(int clicked, string? endpoint) => DailyRollupStore.ToInfo(
            new ItemKpi(new DateOnly(2030, 1, 21), Index, SearchReportDatabaseTests.ItemA, clicked, clicked, 0, endpoint));

        var services = KenticoServices.Value;
        services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            Row("2030-01-21", "burl question", 3, "Burl"),
            Row("2030-01-22", "burl question", 3, "burl"),
            Row("2030-01-21", "bowl gouge", 3, null),
            Row("2030-01-22", "bowl gouge", 3, "/api/store"),
            Row("2030-01-21", "propped", 1, null),
            Row("2030-01-22", "propped", 5, "Burl"),
        ]);
        services.GetRequiredService<IInfoProvider<ItemDailyInfo>>().BulkInsert([Item(1, null), Item(2, "Burl"), Item(4, "/api/store")]);
    }

    /// <summary>Options whose suggestions leave out the source Burl.</summary>
    private static SuiteSearchOptions ExcludingBurl()
    {
        var options = new SuiteSearchOptions();
        options.Suggestions.ExcludedSources = ["Burl"];
        return options;
    }

    private static SuiteSearchMetrics Metrics(SearchReportService reports) => new(reports, new AnyIndex());

    /// <summary>Knows every index name.</summary>
    private sealed class AnyIndex : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex));

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
