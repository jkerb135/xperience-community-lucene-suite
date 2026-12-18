using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests.Evaluation;

/// <summary>The evaluation set's metric and files, which the relevance gate's scores are only as good as.</summary>
public sealed class EvaluationSetCheckTests
{
    // Bug: the gain or the rank discount is off by one, or the ideal ranking is not sorted, so the scores compare rankings wrongly.
    [Theory]
    [InlineData(new[] { "a", "b", "c" }, 1.0)]
    [InlineData(new[] { "c", "b", "a" }, 0.6806)]
    [InlineData(new[] { "x", "a" }, 0.4702)]
    [InlineData(new string[0], 0.0)]
    public void Ndcg_ScoresARankingAgainstTheIdealOrder(string[] ranked, double expected)
    {
        var judgments = new Dictionary<string, int> { ["c"] = 1, ["a"] = 3, ["b"] = 2 };

        Assert.Equal(expected, HeartwoodEvaluationSet.Ndcg(ranked, judgments), precision: 4);
    }

    // Bug: a judgment names an id that is not in the corpus (a typo, or a product renamed in the seed data), so its query can never score.
    [Fact]
    public void EveryQuery_HasAnAnswer_AndJudgesOnlyCorpusIds()
    {
        var ids = HeartwoodEvaluationSet.Corpus().Select(entry => entry.Id).ToHashSet();

        Assert.All(HeartwoodEvaluationSet.Queries(), query =>
        {
            Assert.Contains(3, query.Judgments.Values);
            Assert.Subset(ids, query.Judgments.Keys.ToHashSet());
        });
    }

    // Bug: a text the vectors were not recorded for gets no embedding silently (the Suite fails open), so stale vectors make Hybrid rank like
    // the standard ranking and the gate passes; or a query is answered with a document's vector.
    [Fact]
    public async Task ReplayingEmbeddings_ReplaysByPurpose_AndReportsAnUnrecordedText()
    {
        var replaying = new ReplayingEmbeddings(new RecordedVectors("model", 2, new() { ["lathe"] = [1, 0] }, new() { ["lathe"] = [0, 1] }));

        var query = await replaying.GenerateVectorAsync("lathe", new EmbeddingGenerationOptions { AdditionalProperties = new() { [SuiteEmbeddingPurpose.PropertyName] = SuiteEmbeddingPurpose.Query } });
        await Assert.ThrowsAsync<KeyNotFoundException>(() => replaying.GenerateVectorAsync("gouge"));

        Assert.Equal([0f, 1f], query.ToArray());
        Assert.Contains("gouge", Assert.Single(replaying.Missing));
    }
}
