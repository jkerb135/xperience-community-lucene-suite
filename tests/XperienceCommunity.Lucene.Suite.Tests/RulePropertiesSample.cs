using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Tests;

[assembly: RegisterRuleCondition<RulePropertiesSampleCondition>(RulePropertiesSampleCondition.Identifier, "Sample phrase", Description = "Matches a sample phrase.")]
[assembly: RegisterRuleAction<RulePropertiesSampleAction>(RulePropertiesSampleAction.Identifier, "Sample weight")]

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// Stands in for a site developer's condition properties class: one field per editing component the rule editor renders, plus one it
/// does not (the notes), which must keep its value.
/// </summary>
internal sealed class RulePropertiesSample : IRuleConditionProperties
{
    /// <summary>Text the query must contain; required.</summary>
    [RequiredValidationRule]
    [TextInputComponent(Label = "Phrase", ExplanationText = "Text the query must contain.", Order = 1)]
    public string Phrase { get; set; } = string.Empty;

    /// <summary>Fewest results; at least 1.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [NumberInputComponent(Label = "Minimum results", Order = 2)]
    public int MinimumResults { get; set; } = 1;

    /// <summary>Whether only whole words match.</summary>
    [CheckBoxComponent(Label = "Match whole words", Order = 3)]
    public bool WholeWords { get; set; }

    /// <summary>The channel, from a static options provider.</summary>
    [DropDownComponent(Label = "Channel", DataProviderType = typeof(RulePropertiesSampleChannels), Order = 4)]
    public string Channel { get; set; } = "web";

    /// <summary>The device, from inline options.</summary>
    [RadioGroupComponent(Label = "Device", Options = "any;Any device\r\ndesktop;Desktop\r\nmobile;Mobile", Order = 5)]
    public string Device { get; set; } = "any";

    /// <summary>Free notes, in a component the rule editor does not render.</summary>
    [TextAreaComponent(Label = "Notes", Order = 6)]
    public string? Notes { get; set; }
}

/// <summary>The channels of <see cref="RulePropertiesSample.Channel"/>.</summary>
internal sealed class RulePropertiesSampleChannels : IDropDownOptionsProvider
{
    /// <inheritdoc />
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult<IEnumerable<DropDownOptionItem>>([new DropDownOptionItem { Value = "web", Text = "Website" }, new DropDownOptionItem { Value = "app", Text = "Mobile app" }]);
}

/// <summary>A site developer's condition whose settings are <see cref="RulePropertiesSample"/>; never evaluated by these tests.</summary>
internal sealed class RulePropertiesSampleCondition : RuleCondition<RulePropertiesSample>
{
    /// <summary>The identifier the condition is registered under.</summary>
    internal const string Identifier = "Tests.Editor.Sample";

    /// <inheritdoc />
    public override ValueTask<bool> Evaluate(RulePropertiesSample properties, RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(true);
}

/// <summary>Stands in for a site developer's action properties class with a form rule.</summary>
internal sealed class RulePropertiesSampleActionSettings : IRuleActionProperties
{
    /// <summary>How much the action weighs; at least 1.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [NumberInputComponent(Label = "Weight", Order = 1)]
    public int Weight { get; set; } = 1;
}

/// <summary>A site developer's action whose settings are <see cref="RulePropertiesSampleActionSettings"/>; never applied by these tests.</summary>
internal sealed class RulePropertiesSampleAction : RuleAction<RulePropertiesSampleActionSettings>
{
    /// <summary>The identifier the action is registered under.</summary>
    internal const string Identifier = "Tests.Editor.SampleAction";

    /// <inheritdoc />
    public override ValueTask Apply(RulePropertiesSampleActionSettings properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}
