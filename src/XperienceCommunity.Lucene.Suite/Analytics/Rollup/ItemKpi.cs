namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>
/// Rollup output for one (UTC day, index, endpoint, language, item); maps onto <see cref="ItemDailyInfo"/>. A null endpoint is the page searches,
/// a null language the searches not limited to one, segment 0 all searches and another segment only the searches of that report segment.
/// </summary>
internal sealed record ItemKpi(DateOnly Day, string IndexName, Guid ItemGuid, int ClickedSearches, long ClickPositionSum, int Conversions, string? Endpoint = null, string? LanguageName = null, int SegmentId = 0);

/// <summary>One rolled day: query KPIs (SearchDaily), item KPIs (ItemDaily) and A/B test variant KPIs (TestDaily) from the same attribution pass.</summary>
internal sealed record DailyRollup(IReadOnlyList<DailyKpi> Kpis, IReadOnlyList<ItemKpi> Items)
{
    /// <summary>Counts per A/B test variant, ordered by test and variant.</summary>
    public IReadOnlyList<TestKpi> Tests { get; init; } = [];
}

/// <summary>Rollup output for one (UTC day, A/B test, variant); maps onto <see cref="AbTesting.TestDailyInfo"/>.</summary>
/// <param name="Day">The rolled UTC day.</param>
/// <param name="TestGuid">The test.</param>
/// <param name="VariantKey">The variant.</param>
/// <param name="IndexName">The test's index (of the variant's first logical search).</param>
/// <param name="Searches">Logical searches that started on the day and count toward the variant.</param>
/// <param name="ZeroResultSearches">Of those, searches whose counted text found nothing.</param>
/// <param name="ClickedSearches">Searches with a counted click.</param>
/// <param name="Clicks">Counted clicks.</param>
/// <param name="ClickPositionSum">Sum of the counted clicks' positions.</param>
/// <param name="ConvertedSearches">Searches with a counted conversion.</param>
/// <param name="Conversions">Counted conversions.</param>
/// <param name="SessionCount">Distinct search sessions.</param>
internal sealed record TestKpi(
    DateOnly Day,
    Guid TestGuid,
    string VariantKey,
    string IndexName,
    int Searches,
    int ZeroResultSearches,
    int ClickedSearches,
    int Clicks,
    long ClickPositionSum,
    int ConvertedSearches,
    int Conversions,
    int SessionCount);
