using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Content.Web.Mvc;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace Heartwood.Features.Pages.LanguageSwitch;

/// <summary>One language of the switch.</summary>
/// <param name="DisplayName">The language's name as the admin shows it, for example "Deutsch".</param>
/// <param name="Culture">The language's culture, for example "de-DE", for the link's hreflang.</param>
/// <param name="Href">The current page in the language, with the search text when there is one.</param>
/// <param name="IsCurrent">Whether it is the page's own language.</param>
public sealed record LanguageLink(string DisplayName, string Culture, string Href, bool IsCurrent);

/// <summary>
/// Links to the current page in each of the site's languages. A search keeps its text (q) and starts over in the other language, whose store
/// search may run over another index; filters, paging and the search's continuation are left behind. Renders nothing on a route that is not
/// a Kentico page, such as /search/mvc, which has no URL per language.
/// </summary>
/// <param name="page">Tells whether the request is a Kentico page.</param>
/// <param name="language">The page's language and the path prefix of each language.</param>
/// <param name="languages">Reads the site's languages (cached by Kentico).</param>
public sealed class LanguageSwitchViewComponent(IWebPageDataContextRetriever page, PageLanguage language, IInfoProvider<ContentLanguageInfo> languages)
    : ViewComponent
{
    /// <summary>Renders the switch, or nothing outside a Kentico page.</summary>
    public IViewComponentResult Invoke()
    {
        if (!page.TryRetrieve(out _))
        {
            return Content(string.Empty);
        }

        string current = language.Name;
        string currentPrefix = language.PathPrefix();
        string query = Request.Query[SuiteSearchUrl.QueryParameter].ToString();
        var links = languages.Get().OrderBy(nameof(ContentLanguageInfo.ContentLanguageID)).AsEnumerable()
            .Select(other => new LanguageLink(other.ContentLanguageDisplayName, other.ContentLanguageCultureFormat,
                Href(Request.Path, currentPrefix, language.PathPrefix(other.ContentLanguageName), query),
                string.Equals(other.ContentLanguageName, current, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return View("~/Features/Pages/LanguageSwitch/_LanguageSwitch.cshtml", links);
    }

    /// <summary>
    /// The current page's path in another language: the current language's prefix replaced by the other's, and the search text, when there
    /// is one, as the only query parameter. Kentico routes a page without a variant in the other language through that language's fallback, so
    /// the link always resolves when the variants share the page's URL slug.
    /// </summary>
    /// <param name="path">The request path, for example "/de/journal".</param>
    /// <param name="currentPrefix">The current language's prefix, for example "/de"; empty for the unprefixed primary language.</param>
    /// <param name="targetPrefix">The other language's prefix, for example "/en-GB"; empty for the unprefixed primary language.</param>
    /// <param name="query">The search text; null or empty for none.</param>
    /// <returns>The link, for example "/en-GB/journal?q=bowl", or "/" for the primary language's home page.</returns>
    public static string Href(string path, string currentPrefix, string targetPrefix, string? query)
    {
        // The rest of the path after the current prefix, compared by whole segments, so "/de" never matches "/design".
        PathString rest = currentPrefix.Length > 0 && new PathString(path).StartsWithSegments(currentPrefix, StringComparison.OrdinalIgnoreCase, out var remaining)
            ? remaining
            : new PathString(path);
        string target = targetPrefix + (rest.Value == "/" ? string.Empty : rest.Value);
        string text = string.IsNullOrEmpty(query) ? string.Empty : QueryString.Create(SuiteSearchUrl.QueryParameter, query).Value!;
        return (target.Length == 0 ? "/" : target) + text;
    }
}
