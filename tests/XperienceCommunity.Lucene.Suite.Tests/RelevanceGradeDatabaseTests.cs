using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Relevance;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class RelevanceGradeDatabaseTests
{
    // Bug: a drafted grade, the listing row or another language's grade counts toward the baseline, so it moves before anyone confirmed a grade.
    [DatabaseFact]
    public async Task Measure_ReadsOnlyConfirmedGradesOfTheLanguage()
    {
        var grades = KenticoServices.Value.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>();
        Cleanup(grades);
        try
        {
            Add(grades, null, "espresso", null, 0, false);
            Add(grades, null, "espresso", SuiteRelevanceTests.Grinder, 3, false);
            Add(grades, null, "espresso", SuiteRelevanceTests.Machine, 1, false);
            Add(grades, null, "tea", SuiteRelevanceTests.Tea, 3, true);
            Add(grades, "de", "espresso", SuiteRelevanceTests.Machine, 3, false);
            var (relevance, _) = await SuiteRelevanceTests.RelevanceAsync(grades);

            var result = await relevance.MeasureAsync(SuiteRelevanceTests.Index);

            var score = Assert.Single(result.Searches);
            Assert.Equal(("espresso", 2), (score.Query, score.GradedResults));
            Assert.Equal(0.131, result.MeanNdcg!.Value, precision: 3);
            Assert.Equal(("espresso", 1), Assert.Single((await relevance.MeasureAsync(SuiteRelevanceTests.Index, languageName: "de")).Searches) is var de ? (de.Query, de.GradedResults) : default);
        }
        finally
        {
            Cleanup(grades);
        }
    }

    // Bug: the page drops a listed search that has no grades yet, counts drafts as graded, scores the index's method when the standard
    // ranking was picked, or fails instead of explaining an unregistered method.
    [DatabaseFact]
    public async Task PageMeasure_ListsEverySearch_WithConfirmedAndDraftCounts_ForThePickedMethod()
    {
        var grades = KenticoServices.Value.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>();
        Cleanup(grades);
        try
        {
            Add(grades, null, "espresso", null, 0, false);
            Add(grades, null, "espresso", SuiteRelevanceTests.Grinder, 3, false);
            Add(grades, null, "espresso", SuiteRelevanceTests.Machine, 1, true);
            Add(grades, null, "tea", null, 0, false);
            var (relevance, _) = await SuiteRelevanceTests.RelevanceAsync(grades);

            var standard = await RelevancePage.BuildMeasure(relevance, grades, SuiteRelevanceTests.Index, null, string.Empty, CancellationToken.None);
            var summary = await RelevancePage.BuildMeasure(relevance, grades, SuiteRelevanceTests.Index, null, "Tests.Summary", CancellationToken.None);
            var unknown = await RelevancePage.BuildMeasure(relevance, grades, SuiteRelevanceTests.Index, null, "typo", CancellationToken.None);

            Assert.Equal((string.Empty, 1), (standard.RankingMethod, standard.ScoredSearches));
            Assert.Equal(["espresso|1|1|True", "tea|0|0|False"], standard.Rows.Select(row => $"{row.Query}|{row.GradedResults}|{row.Drafts}|{row.Ndcg is not null}"));
            Assert.Null(standard.Rows[1].LastGraded);
            Assert.Equal("Tests.Summary", summary.RankingMethod);
            Assert.NotEqual(standard.MeanNdcg, summary.MeanNdcg);
            Assert.Equal("The ranking method \"typo\" is not registered.", unknown.Error);
        }
        finally
        {
            Cleanup(grades);
        }
    }

    /// <summary>Stores one grade row of the test index.</summary>
    internal static void Add(IInfoProvider<RelevanceGradeInfo> grades, string? language, string query, Guid? item, int grade, bool draft) =>
        grades.Set(new RelevanceGradeInfo { IndexName = SuiteRelevanceTests.Index, LanguageName = language, QueryText = query, ItemGuid = item, Grade = grade, IsDraft = draft });

    /// <summary>Deletes every grade row of the test index.</summary>
    internal static void Cleanup(IInfoProvider<RelevanceGradeInfo> grades) =>
        grades.BulkDelete(new WhereCondition().WhereEquals(nameof(RelevanceGradeInfo.IndexName), SuiteRelevanceTests.Index));
}
