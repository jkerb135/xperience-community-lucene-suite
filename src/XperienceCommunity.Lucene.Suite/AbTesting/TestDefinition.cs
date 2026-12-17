namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>A running A/B test as searches read it.</summary>
/// <param name="TestGuid">The test's stable identifier.</param>
/// <param name="IndexName">The tested index.</param>
/// <param name="Variants">The variants, control included; their percents add up to 100.</param>
internal sealed record TestDefinition(Guid TestGuid, string IndexName, IReadOnlyList<TestVariantDefinition> Variants);

/// <summary>A test variant: its key, name and share of the test's visitors.</summary>
/// <param name="Key">"control", "b", "c" or "d".</param>
/// <param name="DisplayName">Name shown to marketers.</param>
/// <param name="TrafficPercent">Percent of the test's visitors assigned to it.</param>
internal sealed record TestVariantDefinition(string Key, string DisplayName, int TrafficPercent);
