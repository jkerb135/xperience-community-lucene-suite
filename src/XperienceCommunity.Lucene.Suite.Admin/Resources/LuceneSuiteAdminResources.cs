using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

using CMS.Base;
using CMS.Core;
using CMS.Helpers;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Rules;

// The admin's server strings in English, the fallback for every admin UI language.
[assembly: RegisterLocalizationResource(typeof(LuceneSuiteAdminResources), LocalizationTarget.Server, SystemContext.SYSTEM_CULTURE_NAME)]

namespace XperienceCommunity.Lucene.Suite.Admin.Resources;

/// <summary>
/// The Site search admin's server strings (page names, columns, actions, labels, messages), from LuceneSuiteAdminResources.resx, read in the
/// editor's admin language through Kentico's localization.
/// </summary>
internal sealed partial class LuceneSuiteAdminResources
{
    private static readonly ResourceManager EnglishStrings = new(typeof(LuceneSuiteAdminResources));

    /// <summary>Kentico's localization, set when the admin module starts; null before, when the strings are English.</summary>
    internal static ILocalizationService? Localization { get; set; }

    /// <summary>The string of a key in the editor's admin language.</summary>
    /// <param name="key">A <c>lucenesuite.admin.*</c> key without placeholders.</param>
    /// <returns>The string; English when the language has none, the key itself when no language has it.</returns>
    internal static string Get(string key) => Localization?.GetString(key) ?? English(key);

    /// <summary>The string of a key in the editor's admin language, with its placeholders filled.</summary>
    /// <param name="key">A <c>lucenesuite.admin.*</c> key with <c>{0}</c>-style placeholders.</param>
    /// <param name="arguments">The values of the placeholders, formatted in the current culture.</param>
    /// <returns>The formatted string; the English one when the translation does not fit the arguments.</returns>
    /// <exception cref="FormatException">Neither the translation nor the English string fits the arguments.</exception>
    internal static string Format(string key, params object?[] arguments) =>
        Localization?.GetStringFormat(key, arguments) ?? string.Format(CultureInfo.CurrentCulture, English(key), arguments);

    /// <summary>The English string of a key, for the event log, which stays English whatever the editor's language.</summary>
    /// <param name="key">A <c>lucenesuite.admin.*</c> key.</param>
    /// <returns>The English string; the key itself when the resource file lacks it.</returns>
    internal static string English(string key) => EnglishStrings.GetString(key, CultureInfo.InvariantCulture) ?? key;

    /// <summary>A text with Kentico localization expressions, such as a registered rule type's <c>{$key$}</c> name, in the editor's admin language.</summary>
    /// <param name="text">The text; any key registered with Kentico resolves, not only the admin's own.</param>
    /// <returns>The text with each expression resolved; before the admin module starts, the admin's English strings.</returns>
    internal static string Localize(string text) =>
        Localization?.LocalizeString(text) ?? LocalizationExpression().Replace(text, match => English(match.Groups[1].Value));

    /// <summary>An error's message in the editor's admin language.</summary>
    /// <param name="error">An error from a validator, or one the admin created.</param>
    /// <returns>A known failure reason worded from the <c>lucenesuite.admin.validation.*</c> key of its code with its values; any other message as it is.</returns>
    internal static string Message(RuleError error) =>
        error.Code is null ? error.Message : Format(ValidationPrefix + error.Code, [.. error.Arguments]);

    /// <summary>Errors with their messages in the editor's admin language, for the client, which shows the messages as they are.</summary>
    /// <param name="errors">The errors.</param>
    /// <returns>The errors in order, each with its path and its <see cref="Message"/>.</returns>
    internal static IReadOnlyList<RuleError> Localized(IEnumerable<RuleError> errors) =>
        [.. errors.Select(error => new RuleError(error.Path, Message(error)))];

    /// <summary>Prefix of the keys that word the validators' failure reasons; the code of the reason follows it.</summary>
    internal const string ValidationPrefix = "lucenesuite.admin.validation.";

    /// <summary>A Kentico localization expression, as in <c>{$lucenesuite.rules.type.pin.name$}</c>; group 1 holds the key.</summary>
    [GeneratedRegex(@"\{\$([^$]+)\$\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex LocalizationExpression();
}
