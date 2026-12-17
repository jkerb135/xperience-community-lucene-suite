using System.Globalization;

using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Websites.Routing;

using Kentico.Content.Web.Mvc.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>The cultures a request's visitor strings are chosen for.</summary>
/// <param name="Request">The formatting culture of the page's language: strings, plural categories and numbers follow it.</param>
/// <param name="SiteDefault">The formatting culture of the website channel's primary language, tried when the request culture has no site string; null when unknown.</param>
internal readonly record struct SuiteCultures(CultureInfo Request, CultureInfo? SiteDefault);

/// <summary>Reads <see cref="SuiteCultures"/> of a request; replaceable in tests, which run without Kentico.</summary>
internal interface ISuiteLanguageCultures
{
    /// <summary>The cultures of <paramref name="context"/>.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The cultures.</returns>
    SuiteCultures Get(HttpContext context);
}

/// <summary>
/// Reads the cultures from Kentico: the request's preferred language (the page's language, or the channel's primary language on a route without
/// one) and the website channel's primary language, each through its content language's formatting culture. Outside Kentico (no language
/// services) the request culture is <see cref="CultureInfo.CurrentUICulture"/> and there is no site default.
/// </summary>
internal sealed class KenticoLanguageCultures : ISuiteLanguageCultures
{
    /// <inheritdoc/>
    /// <remarks>Reads the content language and website channel through Kentico's info providers.</remarks>
    public SuiteCultures Get(HttpContext context)
    {
        var services = context.RequestServices;
        if (services.GetService<IInfoProvider<ContentLanguageInfo>>() is not { } languages)
        {
            return new(CultureInfo.CurrentUICulture, null);
        }

        var request = services.GetService<IPreferredLanguageRetriever>()?.Get() is { Length: > 0 } name ? Culture(languages.Get(name)) : null;

        // A channel routing by language domains has no primary language (0), so it gets no site default.
        CultureInfo? siteDefault = null;
        if (services.GetService<IWebsiteChannelContext>() is { WebsiteChannelID: > 0 } channel
            && services.GetService<IInfoProvider<WebsiteChannelInfo>>()?.Get(channel.WebsiteChannelID) is { WebsiteChannelPrimaryContentLanguageID: > 0 } website)
        {
            siteDefault = Culture(languages.Get(website.WebsiteChannelPrimaryContentLanguageID));
        }

        return new(request ?? CultureInfo.CurrentUICulture, siteDefault);
    }

    /// <summary>The formatting culture of a content language.</summary>
    /// <param name="language">The language, or null when it was not found.</param>
    /// <returns>The culture; null without a language or a valid culture code.</returns>
    private static CultureInfo? Culture(ContentLanguageInfo? language)
    {
        if (language?.ContentLanguageCultureFormat is not { Length: > 0 } format)
        {
            return null;
        }

        try
        {
            return CultureInfo.GetCultureInfo(format);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>The cultures every component of a request shares: read once per request, and the current UI culture when they cannot be read.</summary>
internal sealed class SuiteCultureReader
{
    private readonly ISuiteLanguageCultures source;
    private readonly ILogger<SuiteCultureReader> logger;
    private readonly LogThrottle failures;

    /// <summary>Creates the reader.</summary>
    /// <param name="source">Reads the cultures.</param>
    /// <param name="timeProvider">Times the failure log throttle.</param>
    /// <param name="logger">Receives read failures, at most one a minute.</param>
    public SuiteCultureReader(ISuiteLanguageCultures source, TimeProvider timeProvider, ILogger<SuiteCultureReader> logger)
    {
        (this.source, this.logger) = (source, logger);
        failures = new LogThrottle(timeProvider, TimeSpan.FromMinutes(1));
    }

    /// <summary>The cultures of <paramref name="context"/>, read on the first call and cached in its <see cref="HttpContext.Items"/>.</summary>
    /// <param name="context">The request; null outside one.</param>
    /// <returns>
    /// The cultures; <see cref="CultureInfo.CurrentUICulture"/> without a site default outside a request or when they cannot be read, with a
    /// warning logged at most once a minute.
    /// </returns>
    /// <exception cref="OperationCanceledException">When reading the cultures is canceled.</exception>
    public SuiteCultures Get(HttpContext? context)
    {
        if (context is null)
        {
            return new(CultureInfo.CurrentUICulture, null);
        }

        if (context.Items.TryGetValue(typeof(SuiteCultures), out var cached))
        {
            return (SuiteCultures)cached!;
        }

        SuiteCultures cultures;
        try
        {
            cultures = source.Get(context);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cultures = new(CultureInfo.CurrentUICulture, null);
            if (failures.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite could not read the request's content language; visitor strings use the current UI culture {Culture}.", cultures.Request.Name);
            }
        }

        context.Items[typeof(SuiteCultures)] = cultures;
        return cultures;
    }
}
