using CMS.Core;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.Admin.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Suggestions;

/// <summary>The form of a curated suggestion: its text, the language whose visitors get it, and whether it is offered.</summary>
public sealed class CuratedSuggestionEditModel
{
    /// <summary>The <see cref="LanguageName"/> value of a suggestion for every language; never a language code name.</summary>
    public const string EveryLanguage = "*";

    /// <summary>The fields the form loaded, as a token; empty for a new suggestion. A mismatch at save means someone else changed the suggestion.</summary>
    [RuleHiddenComponent(Order = 0)]
    public string? LoadedVersion { get; set; }

    /// <summary>The suggested text as entered.</summary>
    [RequiredValidationRule(ErrorMessage = "Enter a text.")]
    [CuratedSuggestionTextComponent(
        Label = "Text",
        ExplanationText = "Shown in the search box's suggestions, and searched when a visitor picks it. At most 100 characters.",
        Order = 1)]
    public string? Text { get; set; }

    /// <summary><see cref="EveryLanguage"/> or a language the index lists; the page sets the options.</summary>
    [RequiredValidationRule(ErrorMessage = "Choose a language.")]
    [DropDownComponent(Label = "Language", ExplanationText = "Visitors of this language get the suggestion.", Order = 2)]
    public string LanguageName { get; set; } = EveryLanguage;

    /// <summary>Whether visitors are offered the suggestion.</summary>
    [CheckBoxComponent(Label = "Enabled", ExplanationText = "Visitors get only enabled suggestions.", Order = 3)]
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Refuses a text that could not be saved, under the Text field: the text rules, a language the index does not list, a duplicate in the same
/// language, or a blocked text. Added by the edit pages, which know the index; saving checks all of it again under a lock.
/// </summary>
/// <param name="check">Returns the message for a text and the form's language value, or null when it can be saved.</param>
internal sealed class CuratedSuggestionTextValidationRule(Func<string, string?, Task<string?>> check)
    : ValidationRule<CuratedSuggestionTextValidationRuleProperties, ServerValidatedClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientRuleName => RuleJsonValidationRule.ServerOnlyClientRule;

    /// <summary>Runs the page's check with the form's language; an empty text is left to the required rule.</summary>
    /// <param name="value">The entered text.</param>
    /// <param name="formFieldValueProvider">Reads the form's Language value.</param>
    /// <returns>The result; reads the database.</returns>
    public override async Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return await ValidationResult.SuccessResult();
        }

        formFieldValueProvider.TryGet<string>(nameof(CuratedSuggestionEditModel.LanguageName), out var language);
        string? message = await check(value, language);
        return await (message is null ? ValidationResult.SuccessResult() : ValidationResult.FailResult(message));
    }
}

/// <summary>Properties of <see cref="CuratedSuggestionTextValidationRule"/>.</summary>
internal sealed class CuratedSuggestionTextValidationRuleProperties : ValidationRuleProperties
{
    /// <inheritdoc />
    public override string GetDescriptionText(ILocalizationService localizationService) => "Valid suggestion";
}
