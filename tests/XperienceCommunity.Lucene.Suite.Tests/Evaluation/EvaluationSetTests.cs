using Xunit.Abstractions;

using static XperienceCommunity.Lucene.Suite.Tests.Evaluation.HeartwoodEvaluationSet;

namespace XperienceCommunity.Lucene.Suite.Tests.Evaluation;

/// <summary>The relevance gate: Hybrid ranks the Heartwood evaluation set at least as well as the standard ranking, and above a floor.</summary>
/// <param name="output">Receives the two scores.</param>
public sealed class EvaluationSetTests(ITestOutputHelper output)
{
    // The measured Hybrid mean NDCG@10 on the Heartwood example corpus with the recorded vectors, minus 0.02. It guards that corpus against
    // regressions; it says nothing about retrieval quality on other sites.
    private const double Floor = 0.7999;

    // Bug: a change to the writer, the query embedding, the fusion or the semantic defaults makes Hybrid rank the store's own queries worse
    // than keywords alone, or worse than it did; or the recorded vectors no longer match the texts the Suite embeds.
    [Fact]
    public async Task Hybrid_RanksTheHeartwoodSet_AtLeastAsWellAsStandard_AndAboveTheFloor()
    {
        var embeddings = new ReplayingEmbeddings(Vectors(OutputFolder));
        var index = await BuildAsync(embeddings);

        double standard = await MeanNdcgAsync(index, Standard, embeddings);
        double hybrid = await MeanNdcgAsync(index, Hybrid, embeddings);

        output.WriteLine($"Mean NDCG@{Depth}: Standard {standard:F4}, Hybrid {hybrid:F4}");
        Assert.Empty(embeddings.Missing);
        Assert.True(hybrid >= standard, $"Hybrid {hybrid:F4} ranks below Standard {standard:F4}.");
        Assert.True(hybrid >= Floor, $"Hybrid {hybrid:F4} ranks below the floor {Floor:F4}.");
    }
}
