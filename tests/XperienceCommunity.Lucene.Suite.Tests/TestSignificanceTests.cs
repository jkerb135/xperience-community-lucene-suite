using XperienceCommunity.Lucene.Suite.AbTesting;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TestSignificanceTests
{
    // Bug: the z statistic or p-value is miscalculated, the direction is flipped, or the level is not adjusted for the number of variants.
    [Theory]
    [InlineData(2, nameof(SignificanceVerdict.SignificantlyHigher))]
    [InlineData(3, nameof(SignificanceVerdict.SignificantlyHigher))]
    [InlineData(4, nameof(SignificanceVerdict.NotSignificant))]
    public void ClickThrough_300Versus350OfAThousand_IsSignificantAt005And0025_ButNotAt00167(int variants, string expected)
    {
        var totals = new List<VariantTotals> { Totals("control", 1000, clicked: 300), Totals("b", 1000, clicked: 350) };
        totals.AddRange(new[] { "c", "d" }.Take(variants - 2).Select(key => Totals(key, 1000, clicked: 300)));

        var b = TestSignificance.Compare(totals, fullDays: 7)[0].ClickThrough;

        Assert.Equal(2.38705, b.Z!.Value, 4);
        Assert.Equal(0.0169842, b.PValue!.Value, 6);
        Assert.Equal(5.0, b.DifferencePoints!.Value, 9);
        Assert.Equal(Enum.Parse<SignificanceVerdict>(expected), b.Verdict);
    }

    // Bug: a lower rate is reported as higher.
    [Fact]
    public void LowerRate_IsSignificantlyLower()
    {
        var comparison = TestSignificance.Compare([Totals("control", 1000, clicked: 350), Totals("b", 1000, clicked: 300)], 7)[0].ClickThrough;

        Assert.Equal((SignificanceVerdict.SignificantlyLower, -5.0), (comparison.Verdict, Math.Round(comparison.DifferencePoints!.Value, 9)));
    }

    // Bug: a verdict appears one search or one day below the minimum sample, or is withheld once it is met.
    [Theory]
    [InlineData(999, 1000, 7, nameof(SignificanceVerdict.NotEnoughData))]
    [InlineData(1000, 999, 7, nameof(SignificanceVerdict.NotEnoughData))]
    [InlineData(1000, 1000, 6, nameof(SignificanceVerdict.NotEnoughData))]
    [InlineData(1000, 1000, 7, nameof(SignificanceVerdict.SignificantlyHigher))]
    public void MinimumSample_IsAThousandSearchesPerSideAndSevenFullDays(int controlSearches, int variantSearches, int days, string expected) =>
        Assert.Equal(Enum.Parse<SignificanceVerdict>(expected), TestSignificance.Compare([Totals("control", controlSearches, clicked: 300), Totals("b", variantSearches, clicked: 360)], days)[0].ClickThrough.Verdict);

    // Bug: a rate with too few events or non-events on either side is tested anyway, where the normal approximation does not hold.
    [Fact]
    public void FewerThanTenEventsOrNonEvents_OnEitherSide_AreTooFewToCompare()
    {
        var comparison = TestSignificance.Compare(
            [Totals("control", 1000, converted: 9, zero: 991), Totals("b", 1000, converted: 25, zero: 990)],
            7)[0];

        Assert.Equal(SignificanceVerdict.TooFewEvents, comparison.Conversion.Verdict);
        Assert.Equal(SignificanceVerdict.TooFewEvents, comparison.NoResult.Verdict);
        Assert.Equal(
            SignificanceVerdict.SignificantlyHigher,
            TestSignificance.Compare([Totals("control", 1000, converted: 10), Totals("b", 1000, converted: 25)], 7)[0].Conversion.Verdict);
    }

    // Bug: a side without searches divides by zero (NaN or a crash) or gets a verdict.
    [Fact]
    public void NoSearches_GiveNoRateAndNoVerdict()
    {
        var comparison = TestSignificance.Compare([Totals("control", 1000, clicked: 300), Totals("b", 0)], 7)[0].ClickThrough;

        Assert.Equal(new RateComparison(0.3, null, null, null, null, null), comparison);
    }

    // Bug: the start day counts as a full day, or a test ending at midnight loses its last full day.
    [Theory]
    [InlineData("2026-12-02T09:14:00", "2026-12-09T23:59:00", 6)]
    [InlineData("2026-12-02T09:14:00", "2026-12-10T00:00:00", 7)]
    [InlineData("2026-12-02T09:14:00", "2026-12-02T23:00:00", 0)]
    public void FullDays_LeaveOutTheStartAndEndDays(string started, string ended, int expected) =>
        Assert.Equal(expected, TestSignificance.FullDays(DateTime.Parse(started, System.Globalization.CultureInfo.InvariantCulture), DateTime.Parse(ended, System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>A variant's totals with the given counts; the untested counts are zero.</summary>
    private static VariantTotals Totals(string key, int searches, int clicked = 0, int converted = 0, int zero = 0) =>
        new(key, searches, zero, clicked, clicked, clicked, converted, converted, 0);
}
