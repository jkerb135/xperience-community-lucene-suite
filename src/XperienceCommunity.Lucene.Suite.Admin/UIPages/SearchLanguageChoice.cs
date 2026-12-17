using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>A content language a page offers as a choice.</summary>
/// <param name="Name">The language's code name, sent back as the choice.</param>
/// <param name="DisplayName">The name shown: Kentico's display name, or the code name of a language Kentico no longer has.</param>
public sealed record SearchLanguageChoice(string Name, string DisplayName)
{
    /// <summary>Reads the display names of the content languages from Kentico (one query) and describes <paramref name="names"/> with them.</summary>
    /// <param name="languages">Kentico's content language provider.</param>
    /// <param name="names">Language code names, as recorded or as an index lists them.</param>
    /// <returns>The choices; see <see cref="Describe(IEnumerable{string}, IEnumerable{ValueTuple{string, string}})"/>.</returns>
    internal static IReadOnlyList<SearchLanguageChoice> Describe(IInfoProvider<ContentLanguageInfo> languages, IReadOnlyCollection<string> names) =>
        names.Count == 0
            ? []
            : Describe(names, languages.Get()
                .Columns(nameof(ContentLanguageInfo.ContentLanguageName), nameof(ContentLanguageInfo.ContentLanguageDisplayName))
                .GetEnumerableTypedResult()
                .Select(language => (language.ContentLanguageName, language.ContentLanguageDisplayName)));

    /// <summary>Describes each code name with its Kentico display name, matched ignoring case; a name Kentico does not have (deleted or renamed) shows as itself.</summary>
    /// <param name="names">Language code names.</param>
    /// <param name="kentico">Kentico's content languages: code name and display name.</param>
    /// <returns>One choice per name, ordered by the shown name ignoring case.</returns>
    internal static IReadOnlyList<SearchLanguageChoice> Describe(IEnumerable<string> names, IEnumerable<(string Name, string DisplayName)> kentico)
    {
        var displayNames = kentico
            .Where(language => !string.IsNullOrWhiteSpace(language.DisplayName))
            .DistinctBy(language => language.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(language => language.Name, language => language.DisplayName, StringComparer.OrdinalIgnoreCase);
        return [.. names
            .Select(name => new SearchLanguageChoice(name, displayNames.GetValueOrDefault(name) ?? name))
            .OrderBy(choice => choice.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The languages a search of <paramref name="index"/> can be limited to, with their display names; offered only when the index lists several.</summary>
    /// <param name="services">Resolves Kentico's content language provider, read only for an index with several languages.</param>
    /// <param name="index">The searched index.</param>
    /// <returns>The index's languages; empty when it lists one or none, so no choice is shown.</returns>
    internal static IReadOnlyList<SearchLanguageChoice> OfIndex(IServiceProvider services, LuceneIndex index) =>
        index.LanguageNames.Count > 1 ? Describe(services.GetRequiredService<IInfoProvider<ContentLanguageInfo>>(), index.LanguageNames) : [];

    /// <summary>The index's spelling of a requested search language, which limits the search as a visitor's page in that language does.</summary>
    /// <param name="listed">The languages the index lists.</param>
    /// <param name="requested">The language code name the client sent; null searches every language.</param>
    /// <param name="error">Why <paramref name="requested"/> is refused (the index does not list it); null when it is accepted.</param>
    /// <returns>The listed name; null for every language and for a refused one.</returns>
    internal static string? Accept(IEnumerable<string> listed, string? requested, out string? error)
    {
        string? name = Listed(listed, requested);
        error = requested is not null && name is null ? LuceneSuiteAdminResources.Format("lucenesuite.admin.language.notheld", requested) : null;
        return name;
    }

    /// <summary>The listed spelling of <paramref name="requested"/>, compared ignoring case as the language columns and the index compare it.</summary>
    /// <param name="listed">The names the page accepts.</param>
    /// <param name="requested">The name the client sent.</param>
    /// <returns>The listed name; null when <paramref name="requested"/> is not listed.</returns>
    internal static string? Listed(IEnumerable<string> listed, string? requested) =>
        requested is null ? null : listed.FirstOrDefault(name => string.Equals(name, requested, StringComparison.OrdinalIgnoreCase));
}
