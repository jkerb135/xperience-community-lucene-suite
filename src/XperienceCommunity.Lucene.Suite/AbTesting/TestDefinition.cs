namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>A running A/B test as searches read it.</summary>
/// <param name="TestGuid">The test's stable identifier.</param>
/// <param name="IndexName">The tested index.</param>
/// <param name="Variants">The variants, control included; their percents add up to 100.</param>
internal sealed record TestDefinition(Guid TestGuid, string IndexName, IReadOnlyList<TestVariantDefinition> Variants)
{
    /// <summary>The test's ID, which the admin links to.</summary>
    public int TestId { get; init; }

    /// <summary>The test's name.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>What each variant changes, by key; a variant without an entry changes nothing.</summary>
    public IReadOnlyDictionary<string, TestVariantChanges> VariantChanges { get; init; } = new Dictionary<string, TestVariantChanges>();

    /// <summary>What a variant changes.</summary>
    /// <param name="key">The variant key.</param>
    /// <returns>Its changes; <see cref="TestVariantChanges.None"/> for the control or a variant without changes.</returns>
    public TestVariantChanges ChangesOf(string key) => VariantChanges.GetValueOrDefault(key) ?? TestVariantChanges.None;
}

/// <summary>A test variant: its key, name and share of the test's visitors.</summary>
/// <param name="Key">"control", "b", "c" or "d".</param>
/// <param name="DisplayName">Name shown to marketers.</param>
/// <param name="TrafficPercent">Percent of the test's visitors assigned to it.</param>
/// <param name="Changes">The changes JSON (<see cref="TestVariantChanges"/>), or null for none.</param>
internal sealed record TestVariantDefinition(string Key, string DisplayName, int TrafficPercent, string? Changes = null);

/// <summary>A rule that a variant of a running test turns on or off for its visitors.</summary>
/// <param name="TestId">The running test.</param>
/// <param name="TestName">Its name.</param>
/// <param name="VariantKey">The variant.</param>
/// <param name="TurnsOn">True when the variant turns the disabled rule on, false when it turns the enabled rule off.</param>
internal sealed record TestRuleChange(int TestId, string TestName, string VariantKey, bool TurnsOn);

/// <summary>What validating a variant's changes needs to know about the test's index and the site.</summary>
/// <param name="IndexRules">The rules of the test's index: GUID to whether the rule is enabled.</param>
/// <param name="IsRankingMethod">Whether a ranking method identifier is registered.</param>
internal sealed record TestChangeContext(IReadOnlyDictionary<Guid, bool> IndexRules, Func<string, bool> IsRankingMethod);
