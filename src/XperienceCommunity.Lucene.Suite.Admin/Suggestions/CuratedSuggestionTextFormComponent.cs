using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>Client properties of <see cref="CuratedSuggestionTextFormComponent"/>: the native ones only.</summary>
public sealed class CuratedSuggestionTextClientProperties : FormComponentClientProperties<string>;

/// <summary>A text input for a curated suggestion's text, which a new suggestion takes from a Search reports row action.</summary>
[ComponentAttribute(typeof(CuratedSuggestionTextComponentAttribute))]
public sealed class CuratedSuggestionTextFormComponent : FormComponent<CuratedSuggestionTextClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/CuratedSuggestionText";
}

/// <summary>Edits the property with <see cref="CuratedSuggestionTextFormComponent"/>.</summary>
public sealed class CuratedSuggestionTextComponentAttribute : FormComponentAttribute;
