using Heartwood.Features.Search.Rules;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Rules;

[assembly: RegisterRuleAction<FeatureBrandAction>(FeatureBrandAction.Identifier, "{$heartwood.rules.featurebrand.name$}",
    Description = "{$heartwood.rules.featurebrand.description$}", IconName = Icons.StarFull)]

namespace Heartwood.Features.Search.Rules;

/// <summary>Heartwood's own rule action: raises the products of one brand in the results of the searches its rule fires for.</summary>
public sealed class FeatureBrandAction : RuleAction<FeatureBrandProperties>
{
    /// <summary>The identifier rules store the action under.</summary>
    public const string Identifier = "Heartwood.FeatureBrand";

    /// <summary>The index field that holds a product's brand, the Brand property of the Heartwood document.</summary>
    public const string BrandField = "Brand";

    /// <summary>Boosts documents whose brand is the chosen one by the chosen strength.</summary>
    /// <param name="properties">The brand and strength.</param>
    /// <param name="context">The search; not read.</param>
    /// <param name="actions">Receives the boost.</param>
    /// <param name="cancellationToken">Not used; the action does no I/O.</param>
    /// <returns>A completed task.</returns>
    public override ValueTask Apply(FeatureBrandProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken)
    {
        actions.Boost(BrandField, properties.Brand, properties.Strength);
        return ValueTask.CompletedTask;
    }
}
