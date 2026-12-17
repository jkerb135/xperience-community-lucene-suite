using System.Globalization;
using System.Resources;

using CMS.Base;
using CMS.Core;
using CMS.Helpers;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

// The admin's server strings in English, the fallback for every admin UI language.
[assembly: RegisterLocalizationResource(typeof(LuceneSuiteAdminResources), LocalizationTarget.Server, SystemContext.SYSTEM_CULTURE_NAME)]

namespace XperienceCommunity.Lucene.Suite.Admin.Resources;

/// <summary>
/// The Site search admin's server strings (page names, columns, actions, labels, messages), from LuceneSuiteAdminResources.resx, read in the
/// editor's admin language through Kentico's localization.
/// </summary>
internal sealed class LuceneSuiteAdminResources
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
}
