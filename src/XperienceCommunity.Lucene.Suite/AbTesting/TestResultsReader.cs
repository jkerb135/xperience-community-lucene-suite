using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Analytics.Rollup;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>One variant's counts summed over a period of its test, with the rates the comparison report shows.</summary>
/// <param name="VariantKey">The variant ("control", "b", "c" or "d").</param>
/// <param name="Searches">Logical searches that counted toward the variant.</param>
/// <param name="ZeroResultSearches">Of those, searches that found nothing.</param>
/// <param name="ClickedSearches">Searches with a counted click.</param>
/// <param name="Clicks">Counted clicks.</param>
/// <param name="ClickPositionSum">Sum of the counted clicks' positions.</param>
/// <param name="ConvertedSearches">Searches with a counted conversion.</param>
/// <param name="Conversions">Counted conversions.</param>
/// <param name="SessionDays">Daily distinct search sessions, summed: a session searching on two days counts twice.</param>
internal sealed record VariantTotals(
    string VariantKey,
    int Searches,
    int ZeroResultSearches,
    int ClickedSearches,
    int Clicks,
    long ClickPositionSum,
    int ConvertedSearches,
    int Conversions,
    int SessionDays)
{
    /// <summary>Share of searches with a counted click; null without searches.</summary>
    public double? ClickThroughRate => Rate(ClickedSearches, Searches);

    /// <summary>Share of searches that found nothing; null without searches.</summary>
    public double? ZeroResultRate => Rate(ZeroResultSearches, Searches);

    /// <summary>Share of searches with a counted conversion; null without searches.</summary>
    public double? ConversionRate => Rate(ConvertedSearches, Searches);

    /// <summary>Average 1-based position of the counted clicks; null without clicks.</summary>
    public double? AverageClickPosition => Rate(ClickPositionSum, Clicks);

    /// <summary>Divides, or null at a zero denominator.</summary>
    /// <param name="part">The numerator.</param>
    /// <param name="whole">The denominator.</param>
    /// <returns>The quotient, or null when <paramref name="whole"/> is 0.</returns>
    private static double? Rate(long part, long whole) => whole == 0 ? null : (double)part / whole;
}

/// <summary>Reads an A/B test's per-variant totals from its daily counts (TestDaily) for the comparison report.</summary>
/// <param name="days">Provider of the daily counts per variant.</param>
/// <param name="tests">Provider of the tests.</param>
/// <param name="variants">Provider of the tests' variants.</param>
internal sealed class TestResultsReader(IInfoProvider<TestDailyInfo> days, IInfoProvider<TestInfo> tests, IInfoProvider<TestVariantInfo> variants)
{
    /// <summary>Sums a test's daily counts per variant, over its whole run or the UTC days from <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <param name="testGuid">The test.</param>
    /// <param name="from">First UTC day included, or null from the first counted day.</param>
    /// <param name="to">Last UTC day included, or null through the last rolled day.</param>
    /// <returns>
    /// One entry per variant of the test (zeros for a variant without counts) and per variant key that still has counts, control first, then
    /// by key; empty for an unknown test without counts. Reads the database.
    /// </returns>
    public IReadOnlyList<VariantTotals> Read(Guid testGuid, DateOnly? from = null, DateOnly? to = null)
    {
        var query = days.Get().WhereEquals(nameof(TestDailyInfo.TestGuid), testGuid);
        if (from is { } first)
        {
            query = query.WhereGreaterOrEquals(nameof(TestDailyInfo.Day), RollupScheduler.Midnight(first));
        }

        if (to is { } last)
        {
            query = query.WhereLessOrEquals(nameof(TestDailyInfo.Day), RollupScheduler.Midnight(last));
        }

        var counted = query.ToList().ToLookup(day => day.VariantKey, StringComparer.Ordinal);
        int testId = tests.Get().WhereEquals(nameof(TestInfo.TestGuid), testGuid).Column(nameof(TestInfo.TestID)).GetScalarResult(0);
        var keys = variants.Get().WhereEquals(nameof(TestVariantInfo.TestID), testId).Column(nameof(TestVariantInfo.VariantKey)).GetListResult<string>()
            .Concat(counted.Select(group => group.Key))
            .Distinct(StringComparer.Ordinal);

        // The control is the baseline every other variant is read against, so it comes first.
        return [.. keys
            .OrderBy(key => key == TestValidator.Control ? 0 : 1)
            .ThenBy(key => key, StringComparer.Ordinal)
            .Select(key => Totals(key, [.. counted[key]]))];
    }

    /// <summary>Sums one variant's daily rows.</summary>
    /// <param name="key">The variant.</param>
    /// <param name="rows">Its daily rows in the period; may be empty.</param>
    /// <returns>The totals.</returns>
    private static VariantTotals Totals(string key, List<TestDailyInfo> rows) => new(
        key,
        rows.Sum(row => row.Searches),
        rows.Sum(row => row.ZeroResultSearches),
        rows.Sum(row => row.ClickedSearches),
        rows.Sum(row => row.Clicks),
        rows.Sum(row => row.ClickPositionSum),
        rows.Sum(row => row.ConvertedSearches),
        rows.Sum(row => row.Conversions),
        rows.Sum(row => row.SessionCount));
}
