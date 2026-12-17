namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>The verdict on one rate of a variant compared with the control's.</summary>
internal enum SignificanceVerdict
{
    /// <summary>The control or the variant has fewer than 1,000 searches, or the test has run fewer than 7 full UTC days.</summary>
    NotEnoughData,

    /// <summary>The sample is large enough, but either side has fewer than 10 events or 10 non-events for this rate.</summary>
    TooFewEvents,

    /// <summary>The difference is not significant at the adjusted level.</summary>
    NotSignificant,

    /// <summary>The variant's rate is significantly higher than the control's.</summary>
    SignificantlyHigher,

    /// <summary>The variant's rate is significantly lower than the control's.</summary>
    SignificantlyLower,
}

/// <summary>One rate of a variant compared with the control's.</summary>
/// <param name="ControlRate">The control's rate; null without searches.</param>
/// <param name="VariantRate">The variant's rate; null without searches.</param>
/// <param name="DifferencePoints">The variant's rate minus the control's, in percentage points; null when either rate is null.</param>
/// <param name="Z">The pooled two-proportion z statistic; null when the rate was not tested.</param>
/// <param name="PValue">Its two-sided p-value; null when the rate was not tested.</param>
/// <param name="Verdict">The verdict; null when either side has no searches.</param>
internal sealed record RateComparison(double? ControlRate, double? VariantRate, double? DifferencePoints, double? Z, double? PValue, SignificanceVerdict? Verdict);

/// <summary>A variant's tested rates compared with the control's.</summary>
/// <param name="VariantKey">The variant.</param>
/// <param name="ClickThrough">Searches with a click, per search.</param>
/// <param name="NoResult">Searches that found nothing, per search.</param>
/// <param name="Conversion">Searches with a conversion, per search.</param>
internal sealed record VariantComparison(string VariantKey, RateComparison ClickThrough, RateComparison NoResult, RateComparison Conversion);

/// <summary>
/// Tests each variant's click-through, no-result and conversion rates against the control's with a two-sided pooled two-proportion z-test,
/// at 95% adjusted by Bonferroni over the variants compared with the control. No verdict is given below the minimum sample.
/// </summary>
internal static class TestSignificance
{
    /// <summary>Fewest counted searches the control and a variant each need before a verdict.</summary>
    public const int MinSearches = 1000;

    /// <summary>Fewest full UTC days a test must have run before a verdict.</summary>
    public const int MinFullDays = 7;

    /// <summary>Fewest events and non-events each side needs for a rate, so the z-test's normal approximation holds.</summary>
    public const int MinEvents = 10;

    /// <summary>The significance level before the adjustment.</summary>
    public const double Alpha = 0.05;

    /// <summary>The full UTC days between a test's start and an end; the start day is not full, nor is the end day.</summary>
    /// <param name="startedUtc">When the test started.</param>
    /// <param name="endUtc">When it stopped, or now while it runs.</param>
    /// <returns>The days, never negative.</returns>
    public static int FullDays(DateTime startedUtc, DateTime endUtc) => Math.Max(0, (endUtc.Date - startedUtc.Date).Days - 1);

    /// <summary>Compares each variant with the control.</summary>
    /// <param name="totals">The test's totals, as <see cref="TestResultsReader.Read"/> returns them.</param>
    /// <param name="fullDays">The full UTC days the test has run (<see cref="FullDays"/>).</param>
    /// <returns>One comparison per variant other than the control, in the given order; empty without a control.</returns>
    public static IReadOnlyList<VariantComparison> Compare(IReadOnlyList<VariantTotals> totals, int fullDays)
    {
        if (totals.FirstOrDefault(variant => variant.VariantKey == TestValidator.Control) is not { } control)
        {
            return [];
        }

        var variants = totals.Where(variant => variant.VariantKey != TestValidator.Control).ToList();

        // Bonferroni: comparing k variants with the control, each comparison is tested at alpha / k.
        double alpha = Alpha / Math.Max(1, variants.Count);
        return [.. variants.Select(variant =>
        {
            bool enough = control.Searches >= MinSearches && variant.Searches >= MinSearches && fullDays >= MinFullDays;
            return new VariantComparison(
                variant.VariantKey,
                Rate(control.ClickedSearches, control.Searches, variant.ClickedSearches, variant.Searches, enough, alpha),
                Rate(control.ZeroResultSearches, control.Searches, variant.ZeroResultSearches, variant.Searches, enough, alpha),
                Rate(control.ConvertedSearches, control.Searches, variant.ConvertedSearches, variant.Searches, enough, alpha));
        })];
    }

    /// <summary>Compares one rate of a variant with the control's.</summary>
    /// <param name="controlEvents">The control's searches with the event.</param>
    /// <param name="controlSearches">The control's searches.</param>
    /// <param name="variantEvents">The variant's searches with the event.</param>
    /// <param name="variantSearches">The variant's searches.</param>
    /// <param name="enough">Whether the minimum sample is met.</param>
    /// <param name="alpha">The adjusted significance level.</param>
    /// <returns>The comparison.</returns>
    private static RateComparison Rate(int controlEvents, int controlSearches, int variantEvents, int variantSearches, bool enough, double alpha)
    {
        if (controlSearches == 0 || variantSearches == 0)
        {
            return new(Divide(controlEvents, controlSearches), Divide(variantEvents, variantSearches), null, null, null, null);
        }

        double controlRate = (double)controlEvents / controlSearches;
        double variantRate = (double)variantEvents / variantSearches;
        double difference = (variantRate - controlRate) * 100;
        if (!enough)
        {
            return new(controlRate, variantRate, difference, null, null, SignificanceVerdict.NotEnoughData);
        }

        if (Math.Min(Math.Min(controlEvents, controlSearches - controlEvents), Math.Min(variantEvents, variantSearches - variantEvents)) < MinEvents)
        {
            return new(controlRate, variantRate, difference, null, null, SignificanceVerdict.TooFewEvents);
        }

        // At least 10 events and non-events on each side keep the pooled rate strictly between 0 and 1, so the standard error is positive.
        double pooled = (double)(controlEvents + variantEvents) / (controlSearches + variantSearches);
        double z = (variantRate - controlRate) / Math.Sqrt(pooled * (1 - pooled) * ((1.0 / controlSearches) + (1.0 / variantSearches)));
        double p = Erfc(Math.Abs(z) / Math.Sqrt(2));
        var verdict = p >= alpha ? SignificanceVerdict.NotSignificant
            : z > 0 ? SignificanceVerdict.SignificantlyHigher
            : SignificanceVerdict.SignificantlyLower;
        return new(controlRate, variantRate, difference, z, p, verdict);
    }

    /// <summary>Divides, or null at a zero denominator.</summary>
    /// <param name="events">Numerator.</param>
    /// <param name="searches">Denominator.</param>
    /// <returns>The rate, or null.</returns>
    private static double? Divide(int events, int searches) => searches == 0 ? null : (double)events / searches;

    /// <summary>The complementary error function (Numerical Recipes' Chebyshev fit, relative error below 1.2e-7 everywhere).</summary>
    /// <param name="x">The argument.</param>
    /// <returns>erfc(x).</returns>
    private static double Erfc(double x)
    {
        double z = Math.Abs(x);
        double t = 1 / (1 + (0.5 * z));
        ReadOnlySpan<double> coefficients = [-1.26551223, 1.00002368, 0.37409196, 0.09678418, -0.18628806, 0.27886807, -1.13520398, 1.48851587, -0.82215223, 0.17087277];
        double polynomial = 0;
        for (int i = coefficients.Length - 1; i >= 0; i--)
        {
            polynomial = coefficients[i] + (t * polynomial);
        }

        double r = t * Math.Exp((-z * z) + polynomial);
        return x >= 0 ? r : 2 - r;
    }
}
