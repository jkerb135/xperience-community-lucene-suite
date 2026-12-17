namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>The variant of an index's running A/B test a search uses.</summary>
/// <param name="TestGuid">The running test.</param>
/// <param name="VariantKey">"control", "b", "c" or "d".</param>
/// <param name="Included">
/// True when the visitor holds this variant through the variant cookie and counts in the test's metrics; false for a visitor searching the
/// control without an assignment (no consent for the cookie, no HTTP request, or a cookie held by another running test).
/// </param>
internal sealed record SuiteTestVariant(Guid TestGuid, string VariantKey, bool Included)
{
    /// <summary>What the variant changes in the search; none for the control.</summary>
    public TestVariantChanges Changes { get; init; } = TestVariantChanges.None;
}
