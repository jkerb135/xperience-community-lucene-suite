using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.AbTesting;

/// <summary>An index setting a variant can change, as the variant editor offers it.</summary>
/// <param name="Key">The setting's member in a variant's <c>settings</c>, such as <c>synonymWeight</c>.</param>
/// <param name="Label">The setting's label, as on the Index settings page.</param>
/// <param name="Kind"><c>weights</c> (field weights), <c>switch</c> (on or off) or <c>number</c>.</param>
/// <param name="Min">Smallest number allowed; null for no number.</param>
/// <param name="Max">Largest number allowed; null for no number.</param>
/// <param name="Decimal">Whether the number may have decimals.</param>
/// <param name="Current">The index's value in force now, as text.</param>
public sealed record TestSettingOption(string Key, string Label, string Kind, double? Min, double? Max, bool Decimal, string Current);

/// <summary>A rule of the index as the variant editor's rule pickers show it.</summary>
/// <param name="Guid">The rule's GUID, which variants store.</param>
/// <param name="Name">The rule's name.</param>
/// <param name="Enabled">Whether the rule is enabled.</param>
/// <param name="EditPath">Admin-root-relative path of the rule's edit page.</param>
public sealed record TestRuleOption(Guid Guid, string Name, bool Enabled, string EditPath);

/// <summary>Client properties of <see cref="TestVariantsFormComponent"/>.</summary>
public sealed class TestVariantsClientProperties : FormComponentClientProperties<string>
{
    /// <summary>The variant keys in block order, control first.</summary>
    public IReadOnlyList<string> Keys { get; set; } = TestValidator.VariantKeys;

    /// <summary>Fewest variants, control included.</summary>
    public int MinVariants { get; set; } = TestValidator.MinVariants;

    /// <summary>The registered ranking methods, the standard ranking first.</summary>
    public IReadOnlyList<RankingMethodOption> Methods { get; set; } = [];

    /// <summary>The index settings a variant can change, with the index's current values.</summary>
    public IReadOnlyList<TestSettingOption> Settings { get; set; } = [];

    /// <summary>The rules the stored variants name; a GUID missing here is a deleted rule.</summary>
    public IReadOnlyList<TestRuleOption> Rules { get; set; } = [];

    /// <summary>Whether the index has any rules.</summary>
    public bool HasRules { get; set; }

    /// <summary>The index's fields, for field weights.</summary>
    public IReadOnlyList<string> AvailableFields { get; set; } = [];

    /// <summary>Most field weights.</summary>
    public int MaxFields { get; set; } = IndexSettingsLimits.FieldWeights;

    /// <summary>Longest field name in field weights.</summary>
    public int MaxFieldNameLength { get; set; } = IndexSettingsLimits.FieldNameLength;

    /// <summary>Largest field weight.</summary>
    public double MaxWeight { get; set; } = IndexSettingsLimits.MaxFieldWeight;

    /// <summary>The stored or submitted test's errors under <c>variants</c>, by path (for example <c>variants[1].changes.rulesOff[0]</c>).</summary>
    public IReadOnlyList<RuleError> Errors { get; set; } = [];

    /// <summary><c>running</c> while the test runs (variants and split locked), <c>ended</c> once stopped or applied; null for a Draft.</summary>
    public string? Locked { get; set; }

    /// <summary>The saved test, for View as variant; null on the create page.</summary>
    public int? TestId { get; set; }

    /// <summary>Admin-root-relative path of the index's query tester.</summary>
    public string? TesterPath { get; set; }
}

/// <summary>Edits a test's variants: the split, and each variant's name, ranking method, index settings and rules.</summary>
[ComponentAttribute(typeof(TestVariantsComponentAttribute))]
public sealed class TestVariantsFormComponent : FormComponent<TestVariantsClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/TestVariants";

    /// <summary>What the editor offers and shows; set by the test edit pages.</summary>
    internal TestVariantsClientProperties Editor { get; set; } = new();

    /// <summary>The errors to show; set by the test edit pages after loading or a failed save.</summary>
    internal IReadOnlyList<RuleError> Errors { get; set; } = [];

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(TestVariantsClientProperties clientProperties)
    {
        clientProperties.Methods = Editor.Methods;
        clientProperties.Settings = Editor.Settings;
        clientProperties.Rules = Editor.Rules;
        clientProperties.HasRules = Editor.HasRules;
        clientProperties.AvailableFields = Editor.AvailableFields;
        clientProperties.Locked = Editor.Locked;
        clientProperties.TestId = Editor.TestId;
        clientProperties.TesterPath = Editor.TesterPath;
        clientProperties.Errors = TestEditMapping.Localized(Errors);
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Edits the property with <see cref="TestVariantsFormComponent"/>.</summary>
public sealed class TestVariantsComponentAttribute : FormComponentAttribute;
