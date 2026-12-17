using Heartwood.Features.Search.Rules;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Rules;

[assembly: RegisterRuleCondition<SeasonalSaleCondition>(SeasonalSaleCondition.Identifier, "{$heartwood.rules.seasonalsale.name$}",
    Description = "{$heartwood.rules.seasonalsale.description$}", IconName = Icons.Calendar)]

namespace Heartwood.Features.Search.Rules;

/// <summary>
/// Heartwood's own rule condition: matches searches made while a sale runs, from <see cref="SeasonalSaleProperties.FromMonth"/> to
/// <see cref="SeasonalSaleProperties.ToMonth"/> inclusive, in UTC. A range whose last month comes before its first runs over the new year.
/// </summary>
/// <param name="time">The clock the current month is read from.</param>
public sealed class SeasonalSaleCondition(TimeProvider time) : RuleCondition<SeasonalSaleProperties>
{
    /// <summary>The identifier rules store the condition under.</summary>
    public const string Identifier = "Heartwood.SeasonalSale";

    /// <summary>Whether the current UTC month is in the sale's months.</summary>
    /// <param name="properties">The sale's months.</param>
    /// <param name="context">The search; not read.</param>
    /// <param name="cancellationToken">Not used; the check does no I/O.</param>
    /// <returns>True while the sale runs.</returns>
    public override ValueTask<bool> Evaluate(SeasonalSaleProperties properties, RuleConditionContext context, CancellationToken cancellationToken)
    {
        int month = time.GetUtcNow().Month;

        // December to February: a range whose end comes before its start wraps over the year end.
        bool inSale = properties.FromMonth <= properties.ToMonth
            ? month >= properties.FromMonth && month <= properties.ToMonth
            : month >= properties.FromMonth || month <= properties.ToMonth;
        return ValueTask.FromResult(inSale);
    }
}
