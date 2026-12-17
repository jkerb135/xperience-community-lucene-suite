using CMS.Core;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Admin.Stopwords;

/// <summary>Client properties of <see cref="StopwordWordsFormComponent"/>: the limits the chip editor enforces before the server does.</summary>
public sealed class StopwordWordsClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Most words per set.</summary>
    public int MaxWords { get; set; } = StopwordLimits.Words;

    /// <summary>Most characters per word.</summary>
    public int MaxWordLength { get; set; } = StopwordLimits.WordLength;
}

/// <summary>Arguments of the stopword edit pages' ValidateWords command.</summary>
public sealed class StopwordWordsValidationArguments
{
    /// <summary>The component's words JSON.</summary>
    public string? Value { get; set; }
}

/// <summary>Chip editor of a stopword set's words.</summary>
[ComponentAttribute(typeof(StopwordWordsComponentAttribute))]
public sealed class StopwordWordsFormComponent : FormComponent<StopwordWordsClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/StopwordWords";
}

/// <summary>Edits the property with <see cref="StopwordWordsFormComponent"/>.</summary>
public sealed class StopwordWordsComponentAttribute : FormComponentAttribute;

/// <summary>The preset languages for the create-from-preset drop-down, ordered by name.</summary>
public sealed class StopwordPresetOptionsProvider : IDropDownOptionsProvider
{
    /// <inheritdoc />
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(StopwordPresets.All.Select(preset => new DropDownOptionItem { Value = preset.Code, Text = preset.DisplayName }));
}

/// <summary>Splits stopword validation errors by the field that shows them.</summary>
internal static class StopwordFieldErrors
{
    // Index ownership is checked by the pages; validation only needs a well-formed name.
    private const string ValidationIndex = "validation";

    /// <summary>Errors of the words field (paths <c>words</c> and <c>words[i]</c>).</summary>
    /// <param name="words">Words JSON.</param>
    /// <returns>The errors; empty when the words are valid.</returns>
    public static IReadOnlyList<RuleError> Words(string? words) =>
        [.. StopwordSerializer.Parse(ValidationIndex, words).Errors.Where(error => error.Path == "words" || error.Path.StartsWith("words[", StringComparison.Ordinal))];

    /// <summary>Errors of the name field.</summary>
    /// <param name="name">Edited name.</param>
    /// <returns>The errors; empty when the name is valid.</returns>
    public static IReadOnlyList<RuleError> Name(string? name) => StopwordSetEditMapping.NameErrors(name);

    /// <summary>The field-level message: a word-specific summary for chips, the error itself otherwise.</summary>
    /// <param name="errors">Errors of the words field; at least one.</param>
    /// <returns>The message shown under the field.</returns>
    public static string Message(IReadOnlyList<RuleError> errors) =>
        errors.Count == 1 && !errors[0].Path.StartsWith("words[", StringComparison.Ordinal)
            ? LuceneSuiteAdminResources.Message(errors[0])
            : errors.Count == 1 ? LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.fixword") : LuceneSuiteAdminResources.Format("lucenesuite.admin.common.fixproblems.other", errors.Count);

    /// <summary>The message shown when the stored words are not a JSON array of strings.</summary>
    /// <param name="unreadable">The clipped stored text.</param>
    /// <returns>The message.</returns>
    public static string Unreadable(string unreadable) =>
        LuceneSuiteAdminResources.Format("lucenesuite.admin.stopwords.unreadable", unreadable);
}

/// <summary>Validates the words with <see cref="StopwordSerializer"/> on the server, and reports stored words the editor could not read.</summary>
[ValidationRuleAttribute(typeof(StopwordWordsValidationRuleAttribute))]
public sealed class StopwordWordsValidationRule : ValidationRule<StopwordValidationRuleProperties, ServerValidatedClientProperties, string>
{
    /// <inheritdoc />
    public override string ClientRuleName => RuleJsonValidationRule.ServerOnlyClientRule;

    /// <inheritdoc />
    public override Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == "[]")
        {
            // Unreadable stored words load as no chips; say so until valid words replace them.
            formFieldValueProvider.TryGet<string>(nameof(StopwordSetEditModel.UnreadableWords), out var unreadable);
            return string.IsNullOrEmpty(unreadable)
                ? ValidationResult.SuccessResult()
                : ValidationResult.FailResult(StopwordFieldErrors.Unreadable(unreadable));
        }

        var errors = StopwordFieldErrors.Words(value);
        return errors.Count == 0 ? ValidationResult.SuccessResult() : ValidationResult.FailResult(StopwordFieldErrors.Message(errors));
    }
}

/// <summary>Accepts only the code of a listed preset; validated on the server.</summary>
[ValidationRuleAttribute(typeof(StopwordPresetValidationRuleAttribute))]
public sealed class StopwordPresetValidationRule : ValidationRule<StopwordValidationRuleProperties, ServerValidatedClientProperties, string>
{
    /// <summary>Shown when the posted code is not a listed preset.</summary>
    internal static string UnknownMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.field.language.unknown");

    /// <inheritdoc />
    public override string ClientRuleName => RuleJsonValidationRule.ServerOnlyClientRule;

    /// <inheritdoc />
    public override Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider) =>
        // An empty choice is the required rule's case: it is skipped until save.
        string.IsNullOrEmpty(value) || StopwordPresets.Find(value) is not null
            ? ValidationResult.SuccessResult()
            : ValidationResult.FailResult(UnknownMessage);
}

/// <summary>Properties of the stopword validation rules.</summary>
public sealed class StopwordValidationRuleProperties : ValidationRuleProperties
{
    /// <inheritdoc />
    public override string GetDescriptionText(ILocalizationService localizationService) => LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.validation.description");
}

/// <summary>Applies <see cref="StopwordWordsValidationRule"/> to a model property.</summary>
public sealed class StopwordWordsValidationRuleAttribute : ValidationRuleAttribute;

/// <summary>Applies <see cref="StopwordPresetValidationRule"/> to a model property.</summary>
public sealed class StopwordPresetValidationRuleAttribute : ValidationRuleAttribute;
