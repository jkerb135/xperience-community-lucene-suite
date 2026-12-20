using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Ai;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SuiteAiFunctionsDatabaseTests
{
    private const string Index = SearchReportDatabaseTests.Index;
    private static readonly DateOnly From = new(2030, 1, 21);
    private static readonly DateOnly To = new(2030, 1, 30);

    // Bug: the overview maps a total or rate from the wrong report field, so the model reads numbers the admin report contradicts.
    [DatabaseFact]
    public void SearchOverview_HasTheReportTotals()
    {
        SearchReportDatabaseTests.Seed();
        var report = SearchReportDatabaseTests.Service().Overview(Index, From, To);

        var overview = SuiteAiFunctionsTests.Functions(SearchReportDatabaseTests.Service()).SearchOverview(Index, From, To);

        var c = report.Current;
        Assert.Equal(
            (c.Searches, c.ZeroResultSearches, c.NoResultRate, c.Ctr, c.ConversionRate, c.AvgClickPosition, report.Previous.Searches, report.CompleteThrough),
            (overview.Searches, overview.NoResultSearches, overview.NoResultRate, overview.ClickThroughRate, overview.ConversionRate, overview.AverageClickPosition, overview.PreviousSearches, overview.CompleteThrough));
    }

    // Bug: a query text recorded before masking existed reaches the model with a customer's order number or email, or a large take floods
    // the model's context with every query.
    [DatabaseFact]
    public void TopSearches_MasksQueryTexts_AndReturnsAtMostFifty()
    {
        RollupDb.Reset();
        KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
        [
            .. new[] { 21, 22 }.SelectMany(day => (IEnumerable<SearchDailyInfo>)
            [
                Row(day, "order 1234567", 90),
                Row(day, "mail jo@example.com", 80),
                .. Enumerable.Range(0, 60).Select(i => Row(day, $"query {(char)('a' + (i / 26))}{(char)('a' + (i % 26))}", 10)),
            ]),
        ]);
        var functions = SuiteAiFunctionsTests.Functions(SearchReportDatabaseTests.Service());

        var page = functions.TopSearches(Index, From, To, take: 500);

        Assert.Equal(["order {number}", "mail {email}"], page.Queries.Take(2).Select(query => query.Query));
        Assert.Equal(SuiteAiFunctions.MaxTake, page.Queries.Count);
        Assert.Equal(62, page.TotalQueries);
    }

    // Bug: a graded search holding an order number or an email reaches the model unmasked through the relevance baseline.
    [DatabaseFact]
    public async Task RelevanceBaseline_MasksQueryTexts()
    {
        var grades = KenticoServices.Value.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>();
        RelevanceGradeDatabaseTests.Cleanup(grades);
        try
        {
            RelevanceGradeDatabaseTests.Add(grades, null, "order 1234567", SuiteRelevanceTests.Tea, 3, false);
            RelevanceGradeDatabaseTests.Add(grades, null, "mail jo@example.com", SuiteRelevanceTests.Tea, 3, false);
            var (relevance, _) = await SuiteRelevanceTests.RelevanceAsync(grades);

            var measure = await SuiteAiFunctionsTests.Functions(relevance: relevance).RelevanceBaselineAsync(SuiteRelevanceTests.Index);

            Assert.Equal(["mail {email}", "order {number}"], measure.Searches.Select(score => score.Query));
        }
        finally
        {
            RelevanceGradeDatabaseTests.Cleanup(grades);
        }
    }

    // Bug: a segment filter shows a query only one or two of the segment's visitors searched for.
    [DatabaseFact]
    public void TopSearches_InASegment_HidesQueriesBelowTheSegmentMinimum()
    {
        var segments = KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>();
        var segment = new SegmentInfo { DisplayName = "Narrow", Conditions = """{"conditions":[]}""", Enabled = false };
        segments.Set(segment);
        try
        {
            SearchReportDatabaseTests.Seed();
            RollupDb.CopyAsSegment(segment.SegmentID);
            var functions = SuiteAiFunctionsTests.Functions(SearchReportDatabaseTests.Service());
            var day = new DateOnly(2030, 1, 22);

            // "surfaced" has 2 searches on the day, in the segment as in all searches.
            Assert.DoesNotContain("surfaced", functions.TopSearches(Index, day, day, segment: segment.SegmentID).Queries.Select(query => query.Query));
            Assert.Contains("surfaced", functions.TopSearches(Index, day, day).Queries.Select(query => query.Query));
        }
        finally
        {
            segments.Delete(segment);
        }
    }

    // Bug: titles of members-only items members clicked reach the AI caller's model provider, public items are dropped with them, or a total
    // tells the caller how many hidden items were clicked.
    [DatabaseFact]
    public async Task TopItems_ListsOnlyItemsEveryVisitorMaySee_WithoutATotal()
    {
        SearchReportDatabaseTests.SeedItems();
        var searcher = SuiteItemLookupTests.BuildIndex(
            Secured(SuiteItemLookupTests.Document(SearchReportDatabaseTests.ItemA, "Plane", null), SuiteAccess.Public),
            Secured(SuiteItemLookupTests.Document(SearchReportDatabaseTests.ItemB, "Payroll", null), SuiteAccess.Members),
            Secured(SuiteItemLookupTests.Document(SearchReportDatabaseTests.ItemC, "Pay grades", null), SuiteAccess.Roles(["HR"])));
        var services = new ServiceCollection().AddSingleton(Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true })).AddSiteAccess().BuildServiceProvider();
        var items = new SuiteItemLookup(
            new NamedIndexes((Index, typeof(DefaultLuceneIndexingStrategy))), new FakeLuceneSearch(searcher), new FixedIndexSettings(new SuiteSearchOptions()), services);

        var function = SuiteAiFunctionsTests.Functions(SearchReportDatabaseTests.Service(), items: items).Functions.Single(function => function.Name == "top_items");

        var page = Assert.IsType<JsonElement>(await function.InvokeAsync(new AIFunctionArguments(
            new Dictionary<string, object?> { ["index"] = Index, ["from"] = From.ToString("O"), ["to"] = To.ToString("O") })));

        Assert.Equal(["items"], page.EnumerateObject().Select(property => property.Name));
        Assert.Equal([SearchReportDatabaseTests.ItemA.ToString()], page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("itemGuid").GetString()));
    }

    /// <summary>Adds <paramref name="access"/> to <paramref name="document"/> as the writer does.</summary>
    private static Document Secured(Document document, SuiteAccess access)
    {
        foreach (string token in access.Tokens)
        {
            document.Add(new StringField(SuiteAccess.FieldName, token, Field.Store.NO));
        }

        return document;
    }

    /// <summary>A daily row of the report index on a day of January 2030 with <paramref name="searches"/> searches and no clicks.</summary>
    private static SearchDailyInfo Row(int day, string queryText, int searches)
    {
        var buckets = new int[SearchDailyInfo.LatencyBucketCount];
        buckets[0] = searches;
        return DailyRollupStore.ToInfo(new DailyKpi(new DateOnly(2030, 1, day), Index, queryText, searches, 0, searches, 0, 0, 0, 0, 0, 1, buckets));
    }
}
