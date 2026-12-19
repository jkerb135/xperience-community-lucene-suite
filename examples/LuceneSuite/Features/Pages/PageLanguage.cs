using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;

using Kentico.Content.Web.Mvc.Routing;

using Microsoft.Extensions.Configuration;

namespace Heartwood.Features.Pages;

/// <summary>The request's content language as the layout's links need it, so a visitor on a German page stays on German URLs.</summary>
/// <param name="preferred">The request's content language: the page's language, or the channel's primary language on a route without one.</param>
/// <param name="channel">The request's website channel.</param>
/// <param name="channels">Reads the channel's primary language and prefix setting (cached by Kentico).</param>
/// <param name="languages">Reads the primary language's code name (cached by Kentico).</param>
public sealed class PageLanguage(IPreferredLanguageRetriever preferred, IWebsiteChannelContext channel, IInfoProvider<WebsiteChannelInfo> channels,
    IInfoProvider<ContentLanguageInfo> languages)
{
    /// <summary>The request's content language code name, for example "en", "de" or "en-GB".</summary>
    public string Name => preferred.Get();

    /// <summary>
    /// The path prefix Kentico's routing puts before the request language's page URLs: "/" and the language code name, for example "/de", or
    /// empty for the channel's primary language when the channel does not prefix it.
    /// </summary>
    /// <returns>The prefix; empty outside a website channel and for a channel routing its languages by domain, which has no prefixes.</returns>
    public string PathPrefix() => PathPrefix(Name);

    /// <summary>
    /// The path of the store's search page in a language: that language's widgets search page under its prefix, or, for the unprefixed primary
    /// language, the search interface <c>Heartwood:SearchPath</c> names (<c>/search</c>, <c>/search/mvc</c>, …; <c>/search</c> by default). The
    /// other interfaces are routes without a language prefix, so a prefixed language always gets its widgets page.
    /// </summary>
    /// <param name="prefix">The language's path prefix from <see cref="PathPrefix(string)"/>, for example "/de"; empty for the unprefixed primary language.</param>
    /// <param name="configuration">The application's configuration.</param>
    /// <returns>The path, without the request's path base.</returns>
    public static string SearchPath(string prefix, IConfiguration configuration) =>
        prefix.Length > 0 ? prefix + "/search" : configuration["Heartwood:SearchPath"] ?? "/search";

    /// <summary>The path prefix Kentico's routing puts before the page URLs of <paramref name="language"/>, as <see cref="PathPrefix()"/> describes.</summary>
    /// <param name="language">A content language code name of the channel.</param>
    /// <returns>The prefix; empty outside a website channel and for a channel routing its languages by domain, which has no prefixes.</returns>
    public string PathPrefix(string language)
    {
        if (channel.WebsiteChannelID <= 0 || channels.Get(channel.WebsiteChannelID) is not { WebsiteChannelPrimaryContentLanguageID: > 0 } website)
        {
            return string.Empty;
        }

        bool isPrimary = string.Equals(languages.Get(website.WebsiteChannelPrimaryContentLanguageID)?.ContentLanguageName, language, StringComparison.OrdinalIgnoreCase);
        return isPrimary && !website.WebsiteChannelPrefixPrimaryLanguageUrls ? string.Empty : "/" + language;
    }
}
