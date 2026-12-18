using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class RelevancePageDatabaseTests
{
    private const string Index = SearchReportDatabaseTests.Index;
    private static readonly Guid First = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid Third = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    // Bug: a save adds a second row for an item instead of replacing its grade, keeps a cleared grade, deletes a grade it was not given, stores
    // "Lathe " apart from the reports' "lathe", or another language's grades are touched.
    [DatabaseFact]
    public void SaveGrades_UpsertsAndDeletesCleared_UnderTheReportsQueryForm()
    {
        var grades = Grades();
        Cleanup(grades);
        try
        {
            RelevancePage.Save(grades, Index, "de", "lathe", [Change(First, 1)]);
            RelevancePage.Save(grades, Index, null, "Lathe", [Change(First, 1), Change(Second, 2), Change(Third, 3, draft: true)]);

            var result = RelevancePage.Save(grades, Index, null, "  LATHE ", [Change(First, 3), Change(Second, null)]);

            Assert.Equal((null, 1), (result.Error, result.Count));
            Assert.Equal(
                Sorted("de|lathe||0|False", "de|lathe|cccccccc-0000-0000-0000-000000000001|1|False", "|lathe||0|False", "|lathe|cccccccc-0000-0000-0000-000000000001|3|False",
                    "|lathe|cccccccc-0000-0000-0000-000000000003|3|True"),
                Stored(grades));
        }
        finally
        {
            Cleanup(grades);
        }
    }

    // Bug: a grade outside 0 to 3 is stored, a refused save stores part of the grades, or a save for a deleted index writes rows.
    [DatabaseTheory]
    [InlineData(Index, 4, "Each grade is 0 (Not relevant) to 3 (Perfect). Nothing was saved.")]
    [InlineData(Index, -1, "Each grade is 0 (Not relevant) to 3 (Perfect). Nothing was saved.")]
    [InlineData(null, 2, "The index does not exist.")]
    public void SaveGrades_IsRefused_ForAGradeOutOfRangeOrAMissingIndex(string? indexName, int grade, string error)
    {
        var grades = Grades();
        Cleanup(grades);
        try
        {
            var result = RelevancePage.Save(grades, indexName, null, "lathe", [Change(First, 2), Change(Second, grade)]);

            Assert.Equal(error, result.Error);
            Assert.Empty(Stored(grades));
        }
        finally
        {
            Cleanup(grades);
        }
    }

    // Bug: Add top searches offers a search that is already listed or the browse row, or adds searches the editor did not pick.
    [DatabaseFact]
    public void TopSearches_OfferOnlyUnlistedSearches_AndAddListsOnlyThePicked()
    {
        var grades = Grades();
        Cleanup(grades);
        RollupDb.Reset();
        try
        {
            KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(
                [.. new[] { ("lathe", 90), ("chisel", 80), ("", 70), ("gouge", 60), ("bowl", 50) }.SelectMany(search => new[] { Row(29, search.Item1, search.Item2), Row(30, search.Item1, search.Item2) })]);
            RelevancePage.Add(grades, Index, null, ["Lathe"]);

            var offered = RelevancePage.BuildTopSearches(SearchReportDatabaseTests.Service(), grades, Index, null, new DateOnly(2030, 1, 31));
            var added = RelevancePage.Add(grades, Index, null, ["gouge", "lathe"]);

            Assert.Equal(["chisel", "gouge", "bowl"], offered.Select(search => search.Query));
            Assert.Equal(1, added.Count);
            Assert.Equal(Sorted("|gouge||0|False", "|lathe||0|False"), Stored(grades));
        }
        finally
        {
            Cleanup(grades);
            RollupDb.Reset();
        }
    }

    // Bug: Delete leaves a search's grades behind (so it scores on), misses it when typed as the reports do not store it, or removes another
    // search or language.
    [DatabaseFact]
    public void DeleteQuery_RemovesTheSearchWithItsGrades_Only()
    {
        var grades = Grades();
        Cleanup(grades);
        try
        {
            RelevancePage.Save(grades, Index, null, "lathe bed", [Change(First, 3)]);
            RelevancePage.Save(grades, Index, "de", "lathe bed", [Change(First, 3)]);
            RelevancePage.Save(grades, Index, null, "chisel", [Change(First, 3)]);

            var result = RelevancePage.Delete(grades, Index, null, " Lathe  BED");

            Assert.Equal(2, result.Count);
            Assert.Equal(
                Sorted("de|lathe bed||0|False", "de|lathe bed|cccccccc-0000-0000-0000-000000000001|3|False", "|chisel||0|False", "|chisel|cccccccc-0000-0000-0000-000000000001|3|False"),
                Stored(grades));
        }
        finally
        {
            Cleanup(grades);
        }
    }

    // Bug: the panel shows an unsafe or missing link, a later hit's link, an item twice, or another item's stored grade or draft flag.
    [DatabaseFact]
    public void SearchResults_ShowEachItemOnce_WithItsSafeLinkAndStoredGrade()
    {
        IReadOnlyList<SuiteSearchHit> hits =
        [
            Hit(First, "Lathe", "~/lathes/one"),
            Hit(Second, "Chisel", "javascript:alert(1)"),
            Hit(First, "Lathe again", "/other"),
            Hit(Third, "Gouge", null),
        ];
        RelevanceGradeInfo[] stored =
        [
            new() { IndexName = Index, QueryText = "lathe", ItemGuid = null, Grade = 0 },
            new() { IndexName = Index, QueryText = "lathe", ItemGuid = Second, Grade = 2, IsDraft = true },
            new() { IndexName = Index, QueryText = "lathe", ItemGuid = Third, Grade = 1 },
        ];

        var results = RelevancePage.Results(hits, "Title", stored);

        Assert.Equal(
            ["Lathe|/lathes/one||False", "Chisel||2|True", "Gouge||1|False"],
            results.Select(result => $"{result.Title}|{result.Url}|{result.Grade}|{result.IsDraft}"));
    }

    /// <summary>A hit of <paramref name="item"/> with a title and, unless null, a link.</summary>
    private static SuiteSearchHit Hit(Guid item, string title, string? url) =>
        new(item, 1, url is null
            ? new Dictionary<string, IReadOnlyList<string>> { ["Title"] = [title] }
            : new Dictionary<string, IReadOnlyList<string>> { ["Title"] = [title], [BaseDocumentProperties.URL] = [url] });

    /// <summary>The grade table.</summary>
    private static IInfoProvider<RelevanceGradeInfo> Grades() => KenticoServices.Value.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>();

    /// <summary>A changed grade.</summary>
    private static RelevanceGradeChange Change(Guid item, int? grade, bool draft = false) => new() { ItemGuid = item, Grade = grade, IsDraft = draft };

    /// <summary>The test index's rows as language|query|item|grade|draft, ordered.</summary>
    private static string[] Stored(IInfoProvider<RelevanceGradeInfo> grades) =>
        [.. grades.Get().WhereEquals(nameof(RelevanceGradeInfo.IndexName), Index).GetEnumerableTypedResult()
            .Select(row => $"{row.LanguageName}|{row.QueryText}|{row.ItemGuid}|{row.Grade}|{row.IsDraft}")
            .Order(StringComparer.Ordinal)];

    /// <summary>The rows in <see cref="Stored"/>'s order.</summary>
    private static string[] Sorted(params string[] rows) => [.. rows.Order(StringComparer.Ordinal)];

    /// <summary>Deletes every grade row of the test index.</summary>
    private static void Cleanup(IInfoProvider<RelevanceGradeInfo> grades) =>
        grades.BulkDelete(new WhereCondition().WhereEquals(nameof(RelevanceGradeInfo.IndexName), Index));

    /// <summary>A daily row of the report index: <paramref name="searches"/> searches of <paramref name="queryText"/> on January <paramref name="day"/>, 2030.</summary>
    private static SearchDailyInfo Row(int day, string queryText, int searches)
    {
        var buckets = new int[SearchDailyInfo.LatencyBucketCount];
        buckets[0] = searches;
        return DailyRollupStore.ToInfo(new DailyKpi(new DateOnly(2030, 1, day), Index, queryText, searches, 0, searches, 0, 0, 0, 0, 0, 1, buckets));
    }
}
