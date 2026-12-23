using CMS.Base;
using CMS.Helpers;
using CMS.Localization;

using XperienceCommunity.Lucene.Suite.Reporting.Resources;

// The package's texts in English, the fallback for every admin UI language.
[assembly: RegisterLocalizationResource(typeof(LuceneSuiteReportingResources), LocalizationTarget.Server, SystemContext.SYSTEM_CULTURE_NAME)]

namespace XperienceCommunity.Lucene.Suite.Reporting.Resources;

/// <summary>The texts of the package, from LuceneSuiteReportingResources.resx, read in the language of the current thread.</summary>
internal sealed class LuceneSuiteReportingResources
{
    /// <summary>Gives a text with its placeholders filled.</summary>
    /// <param name="key">A <c>lucenesuite.reporting.*</c> key.</param>
    /// <param name="arguments">The values of the placeholders; none for a text without.</param>
    /// <returns>The text.</returns>
    public static string Get(string key, params object[] arguments) =>
        arguments.Length == 0 ? ResHelper.GetString(key) : ResHelper.GetStringFormat(key, arguments);

    /// <summary>Gives the label of a group, with a text for the group that has no name in the data.</summary>
    /// <param name="value">The group's value.</param>
    /// <param name="emptyKey">The key of the text for an empty value.</param>
    /// <returns>The label.</returns>
    public static string Label(object value, string emptyKey) => value is string { Length: > 0 } text ? text : Get(emptyKey);
}
