using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

/// <summary>The settings an editor gives each use of <see cref="SeasonalSaleCondition"/>: the sale's months and its name.</summary>
public sealed class SeasonalSaleProperties : IRuleConditionProperties
{
    /// <summary>First month of the sale, 1 (January) to 12 (December).</summary>
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(12)]
    [NumberInputComponent(Label = "{$heartwood.rules.seasonalsale.frommonth.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.frommonth.explain$}", Order = 1)]
    public int FromMonth { get; set; } = 1;

    /// <summary>Last month of the sale, 1 to 12; earlier than <see cref="FromMonth"/> when the sale runs over the new year.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(12)]
    [NumberInputComponent(Label = "{$heartwood.rules.seasonalsale.tomonth.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.tomonth.explain$}", Order = 2)]
    public int ToMonth { get; set; } = 12;

    /// <summary>The sale's name, for editors reading the rule; required.</summary>
    [RequiredValidationRule]
    [TextInputComponent(Label = "{$heartwood.rules.seasonalsale.label.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.label.explain$}", Order = 3)]
    public string Label { get; set; } = string.Empty;
}
