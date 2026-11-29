using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.IndexSettings;

namespace XperienceCommunity.Lucene.Suite.Admin.IndexSettings;

/// <summary>Client properties of <see cref="FieldWeightsFormComponent"/>: the index's fields, the query tester path and the limits the editor enforces before the server does.</summary>
public sealed class FieldWeightsClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Fields the index holds, ordinal-sorted; empty when the index is empty, rebuilding or unreadable.</summary>
    public IReadOnlyList<string> AvailableFields { get; set; } = [];

    /// <summary>Admin path of the index's query tester, which "Try in query tester" opens; null when it cannot be built.</summary>
    public string? TesterPath { get; set; }

    /// <summary>Most fields in the list.</summary>
    public int MaxFields { get; set; } = IndexSettingsLimits.FieldWeights;

    /// <summary>Most characters in a field name.</summary>
    public int MaxFieldNameLength { get; set; } = IndexSettingsLimits.FieldNameLength;

    /// <summary>Largest weight (the smallest is just above 0).</summary>
    public double MaxWeight { get; set; } = IndexSettingsLimits.MaxFieldWeight;
}

/// <summary>Ordered field weights editor of the index settings page.</summary>
[ComponentAttribute(typeof(FieldWeightsComponentAttribute))]
public sealed class FieldWeightsFormComponent : FormComponent<FieldWeightsClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/FieldWeights";

    /// <summary>The index's fields; set by the index settings page on every request, never by the client.</summary>
    internal IReadOnlyList<string> AvailableFields { get; set; } = [];

    /// <summary>The index's query tester path; set by the index settings page.</summary>
    internal string? TesterPath { get; set; }

    /// <inheritdoc />
    protected override Task ConfigureClientProperties(FieldWeightsClientProperties clientProperties)
    {
        clientProperties.AvailableFields = AvailableFields;
        clientProperties.TesterPath = TesterPath;
        return base.ConfigureClientProperties(clientProperties);
    }
}

/// <summary>Edits the property with <see cref="FieldWeightsFormComponent"/>.</summary>
public sealed class FieldWeightsComponentAttribute : FormComponentAttribute;
