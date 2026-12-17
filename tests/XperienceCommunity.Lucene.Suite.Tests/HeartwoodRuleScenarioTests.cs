using Heartwood.Features.Search.Rules;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's own rule condition and action, its rule created in code, and its stored rules from before condition groups.</summary>
public sealed class HeartwoodRuleScenarioTests
{
    // Bug: a range over the year end never fires (December to February in January), or a plain range fires outside its months.
    [Theory]
    [InlineData(3, 5, 4, true)]
    [InlineData(3, 5, 3, true)]
    [InlineData(3, 5, 5, true)]
    [InlineData(3, 5, 6, false)]
    [InlineData(12, 2, 1, true)]
    [InlineData(12, 2, 12, true)]
    [InlineData(12, 2, 2, true)]
    [InlineData(12, 2, 3, false)]
    [InlineData(12, 2, 11, false)]
    public async Task SeasonalSale_FiresInItsMonths_InUtc_WrappingOverTheYearEnd(int from, int to, int month, bool fires)
    {
        // Late on the last day of the month in UTC, so a local-time reading would land in the next month.
        var now = new DateTimeOffset(2026, month, DateTime.DaysInMonth(2026, month), 23, 30, 0, TimeSpan.Zero);
        var condition = new SeasonalSaleCondition(new ManualClock(now));

        bool result = await condition.Evaluate(new SeasonalSaleProperties { FromMonth = from, ToMonth = to, Label = "Sale" },
            new RuleConditionContext("Heartwood", null, "chisel", new Dictionary<string, IReadOnlyList<string>>(), new HashSet<string>(), 1),
            CancellationToken.None);

        Assert.Equal(fires, result);
    }
}
