using System.Collections;
using System.Collections.Frozen;
using System.Globalization;
using System.Resources;

namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>
/// The visitor strings of the Suite's components: the marker type of <c>IStringLocalizer&lt;LuceneSuiteStrings&gt;</c>, which a site replaces to
/// supply the strings from anywhere, and the owner of the shipped English strings (keys in <see cref="LuceneSuiteStringKeys"/>).
/// </summary>
public sealed class LuceneSuiteStrings
{
    /// <summary>The shipped English strings, read from the package's own resources so no host localization setting can hide them.</summary>
    private static readonly ResourceManager Shipped = new("XperienceCommunity.Lucene.Suite.Widgets.Resources.LuceneSuiteStrings", typeof(LuceneSuiteStrings).Assembly);

    /// <summary>Not created: the type only names the strings.</summary>
    private LuceneSuiteStrings()
    {
    }

    /// <summary>Every key of the shipped strings, plural keys with their category suffix.</summary>
    internal static FrozenSet<string> ShippedKeys { get; } = Shipped.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
        .Cast<DictionaryEntry>()
        .Select(entry => (string)entry.Key)
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The shipped English string of <paramref name="key"/>.</summary>
    /// <param name="key">The full key, plural keys with their category suffix.</param>
    /// <returns>The string, or null when the package ships no such key.</returns>
    internal static string? ShippedString(string key) => Shipped.GetString(key, CultureInfo.InvariantCulture);
}
