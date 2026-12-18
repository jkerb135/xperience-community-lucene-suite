using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Segments;

namespace XperienceCommunity.Lucene.Suite.Admin.Segments;

/// <summary>The segment editor form: a name, whether searches are counted, and the rule conditions editor.</summary>
public sealed class SegmentEditModel
{
    /// <summary>Name shown to marketers.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.segments.field.name.required$}")]
    [MaxLengthValidationRule(SegmentInfo.DisplayNameMaxLength)]
    [TextInputComponent(Label = "{$lucenesuite.admin.segments.field.name$}", Order = 1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether searches are counted for the segment.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.segments.field.enabled$}", ExplanationText = "{$lucenesuite.admin.segments.field.enabled.explanation$}", Order = 2)]
    public bool Enabled { get; set; } = true;

    /// <summary>Conditions JSON in the rules' grouped shape; conditions that need the searched index are refused.</summary>
    [RuleJsonValidationRule(RuleJsonSection.SegmentConditions)]
    [RuleConditionsComponent(Label = "{$lucenesuite.admin.segments.field.conditions$}", ExplanationText = "{$lucenesuite.admin.segments.field.conditions.explanation$}", Order = 3)]
    public string Conditions { get; set; } = """{"match":"any","groups":[]}""";
}
