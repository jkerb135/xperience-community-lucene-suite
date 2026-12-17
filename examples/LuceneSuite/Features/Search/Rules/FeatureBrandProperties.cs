using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

/// <summary>The settings an editor gives each use of <see cref="FeatureBrandAction"/>: the brand and how far it is raised.</summary>
public sealed class FeatureBrandProperties : IRuleActionProperties
{
    /// <summary>The brand to raise, one of <see cref="BrandOptions"/>; required.</summary>
    [RequiredValidationRule]
    [DropDownComponent(Label = "{$heartwood.rules.featurebrand.brand.label$}", DataProviderType = typeof(BrandOptions), Order = 1)]
    public string Brand { get; set; } = string.Empty;

    /// <summary>How far the brand's products are raised, 1 to 100.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(100)]
    [NumberInputComponent(Label = "{$heartwood.rules.featurebrand.strength.label$}", ExplanationText = "{$heartwood.rules.featurebrand.strength.explain$}", Order = 2)]
    public int Strength { get; set; } = 25;
}
