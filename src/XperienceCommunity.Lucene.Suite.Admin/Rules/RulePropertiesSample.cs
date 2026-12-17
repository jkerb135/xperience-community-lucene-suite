using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>
/// Stands in for a site developer's condition properties class: one field per editing component the rule editor renders, plus one it
/// does not (the notes), which must keep its value.
/// </summary>
internal sealed class RulePropertiesSample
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
