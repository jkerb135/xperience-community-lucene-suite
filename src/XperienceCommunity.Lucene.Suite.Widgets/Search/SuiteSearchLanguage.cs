using System.Collections.Concurrent;

using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Content.Web.Mvc.Routing;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Reads the Kentico languages a search's language scope is decided from; replaceable in tests, which run without Kentico.</summary>
internal interface ISuiteContentLanguages
{
    /// <summary>Kentico's preferred language of a request: the page's language, or the channel's primary language on a route without one.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The language's code name; null when unknown.</returns>
    string? Preferred(HttpContext context);

    /// <summary>The formatting culture of a Kentico language, as set on the language (for example <c>de-DE</c>).</summary>
    /// <param name="context">The request, whose services read the language.</param>
    /// <param name="languageName">The language's code name.</param>
    /// <returns>The culture name; null when the language or its culture is unknown.</returns>
    string? CultureFormat(HttpContext context, string languageName);

    /// <summary>Whether a name is the code name of a Kentico content language.</summary>
    /// <param name="context">The request, whose services read the language.</param>
    /// <param name="languageName">The name to check.</param>
    /// <returns>True when a content language has that code name; false when none has, or outside Kentico.</returns>
    bool IsContentLanguage(HttpContext context, string languageName);
}

/// <summary>
/// Reads the languages from Kentico: the preferred language through <see cref="IPreferredLanguageRetriever"/> and each language's culture through
/// Kentico's cached content language provider. Outside Kentico (no language services) all are unknown.
/// </summary>
internal sealed class KenticoContentLanguages : ISuiteContentLanguages
{
    /// <inheritdoc/>
    public string? Preferred(HttpContext context) =>
        context.RequestServices.GetService<IPreferredLanguageRetriever>()?.Get() is { Length: > 0 } name ? name : null;

    /// <inheritdoc/>
    /// <remarks>Reads the content language through Kentico's info provider, which serves it from Kentico's cache.</remarks>
    public string? CultureFormat(HttpContext context, string languageName) =>
        context.RequestServices.GetService<IInfoProvider<ContentLanguageInfo>>()?.Get(languageName)?.ContentLanguageCultureFormat is { Length: > 0 } format ? format : null;

    /// <inheritdoc/>
    /// <remarks>Reads the content language through Kentico's info provider, which serves it from Kentico's cache.</remarks>
    public bool IsContentLanguage(HttpContext context, string languageName) =>
        context.RequestServices.GetService<IInfoProvider<ContentLanguageInfo>>()?.Get(languageName) is not null;
}

/// <summary>
/// Decides the language a search is limited to. Only an index that lists more than one language is scoped, and only while
/// <see cref="SuiteWidgetsOptions.ScopeToLanguage"/> is on. A page searches in Kentico's preferred language of the request; an endpoint request
/// with <c>lang</c> searches in the index language that tag names, one without it in the preferred language.
/// </summary>
internal sealed class SuiteSearchLanguage
{
    /// <summary>Longest <c>lang</c> value accepted.</summary>
    internal const int MaxTagLength = 35;

    private readonly ILuceneIndexManager indexes;
    private readonly ISuiteContentLanguages languages;
    private readonly IOptions<SuiteWidgetsOptions> options;
    private readonly ILogger<SuiteSearchLanguage> logger;
    private readonly LogThrottle failures;

    /// <summary>
    /// Most index and request value pairs warned about per process: <c>lang</c> tags and preferred language names that are no Kentico content
    /// language. Visitors choose these, so later ones are not logged.
    /// </summary>
    private const int MaxWarnedTags = 256;

    /// <summary>Index and request value pairs already warned about, so each is logged once per process; holds at most <see cref="MaxWarnedTags"/>.</summary>
    private readonly ConcurrentDictionary<(string Index, string Language), bool> warnedTags = new();

    /// <summary>
    /// Index and Kentico content language pairs already warned about, so each is logged once per process. Not capped: content languages are a
    /// set admins define, so visitors cannot grow it.
    /// </summary>
    private readonly ConcurrentDictionary<(string Index, string Language), bool> warnedLanguages = new();

    /// <summary>Creates the decider.</summary>
    /// <param name="indexes">Kentico's index registry, which lists each index's languages.</param>
    /// <param name="languages">Reads the preferred language, the languages' cultures and whether a name is a content language.</param>
    /// <param name="options">Whether searches are scoped at all.</param>
    /// <param name="timeProvider">Times the failure log throttle.</param>
    /// <param name="logger">
    /// Receives a warning per index and preferred language or <c>lang</c> tag the index does not list, and lookup failures at most once a minute.
    /// </param>
    public SuiteSearchLanguage(ILuceneIndexManager indexes, ISuiteContentLanguages languages, IOptions<SuiteWidgetsOptions> options, TimeProvider timeProvider,
        ILogger<SuiteSearchLanguage> logger)
    {
        (this.indexes, this.languages, this.options, this.logger) = (indexes, languages, options, logger);
        failures = new LogThrottle(timeProvider, TimeSpan.FromMinutes(1));
    }

    /// <summary>The language a search on <paramref name="indexName"/> is limited to.</summary>
    /// <param name="context">The request.</param>
    /// <param name="indexName">The searched index.</param>
    /// <param name="tag">The endpoint request's <c>lang</c> values; null on a page or when the request has none.</param>
    /// <returns>
    /// The language's code name as the index lists it, or null to search every language (scope off, an index with one language, or a preferred
    /// language or well-formed <paramref name="tag"/> the index does not list, which is logged once per index and language). With a
    /// <paramref name="tag"/> that is malformed or matches several languages none of which is preferred, the problem to answer for <c>lang</c>
    /// instead; it never contains the value.
    /// </returns>
    /// <remarks>A failing language lookup searches every language and is logged at most once a minute.</remarks>
    public (string? LanguageName, string? Problem) Resolve(HttpContext context, string indexName, StringValues? tag)
    {
        if (!options.Value.ScopeToLanguage)
        {
            return (null, null);
        }

        try
        {
            if (indexes.GetIndex(indexName)?.LanguageNames is not { Count: > 1 } names)
            {
                return (null, null);
            }

            // The visitor's value is checked before any lookup and never parsed as a culture: it is only compared with the index languages' cultures.
            if (tag is { } values)
            {
                return values.Count == 1 && IsTag(values[0]) ? Match(context, indexName, names, values[0]!) : (null, $"Use one language tag of at most {MaxTagLength} letters, digits and hyphens, such as de-DE.");
            }

            string? preferred = languages.Preferred(context);
            string? listed = names.Find(name => string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase));
            if (listed is null && preferred is not null)
            {
                // A route can take the preferred language from the URL as sent, so only real content languages skip the visitor cap.
                if (languages.IsContentLanguage(context, preferred))
                {
                    WarnUnlisted(warnedLanguages, int.MaxValue, indexName, preferred);
                }
                else
                {
                    WarnUnlisted(warnedTags, MaxWarnedTags, indexName, preferred);
                }
            }

            return (listed, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (failures.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite could not read the languages of index {Index}; its searches show every language.", indexName);
            }

            return (null, null);
        }
    }

    /// <summary>
    /// The index language a BCP 47 tag names: the one whose culture equals the tag, else the one whose culture has the tag's primary subtag
    /// (<c>de-CH</c> finds a <c>de-DE</c> language). When several share the subtag, the preferred language wins if it is one of them. Compared ignoring case.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="indexName">The searched index, named in the warning about a tag it does not list.</param>
    /// <param name="names">The index's language code names.</param>
    /// <param name="tag">The checked tag.</param>
    /// <returns>
    /// The language's code name; null to search every language when no language matches, which is logged once per index and tag; or the
    /// problem to answer for <c>lang</c> when several match and none is the preferred language.
    /// </returns>
    private (string? LanguageName, string? Problem) Match(HttpContext context, string indexName, List<string> names, string tag)
    {
        var cultures = names.Select(name => (Name: name, Culture: languages.CultureFormat(context, name))).Where(language => language.Culture is not null).ToList();
        if (cultures.Find(language => string.Equals(language.Culture, tag, StringComparison.OrdinalIgnoreCase)).Name is { } exact)
        {
            return (exact, null);
        }

        string primary = PrimarySubtag(tag);
        var related = cultures.Where(language => string.Equals(PrimarySubtag(language.Culture!), primary, StringComparison.OrdinalIgnoreCase)).Select(language => language.Name).ToList();
        if (related.Count <= 1)
        {
            // A tag the index has no language for searches every language, as a page in such a language does.
            if (related.Count == 0)
            {
                WarnUnlisted(warnedTags, MaxWarnedTags, indexName, tag);
            }

            return (related.FirstOrDefault(), null);
        }

        string? preferred = languages.Preferred(context);
        return related.Find(name => string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase)) is { } chosen
            ? (chosen, null)
            : (null, "Several languages of this search match this tag; send the full tag, such as de-DE.");
    }

    /// <summary>
    /// Logs, once per process for each index and language and for at most <paramref name="max"/> of them, that the index does not list the
    /// language and its searches show every language.
    /// </summary>
    /// <param name="warned">The pairs already warned about on this path; the pair is added to it.</param>
    /// <param name="max">Most pairs <paramref name="warned"/> remembers; later ones are not logged.</param>
    /// <param name="indexName">The searched index.</param>
    /// <param name="language">The preferred language's code name or the checked <c>lang</c> tag.</param>
    private void WarnUnlisted(ConcurrentDictionary<(string Index, string Language), bool> warned, int max, string indexName, string language)
    {
        // Values a visitor chooses are capped rather than growing with every new value; content languages pass no cap.
        if (warned.Count < max && warned.TryAdd((indexName, language), true))
        {
            logger.LogWarning("Lucene Suite index {Index} does not list the language {Language}; its searches show every language.", indexName, language);
        }
    }

    /// <summary>Whether a value can be a language tag: 1 to <see cref="MaxTagLength"/> ASCII letters, digits and hyphens.</summary>
    /// <param name="value">The value as sent.</param>
    /// <returns>True when it has that shape; whether a language matches it is decided afterwards.</returns>
    private static bool IsTag(string? value) =>
        value is { Length: > 0 and <= MaxTagLength } && value.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    /// <summary>The primary language subtag of a tag: the part before the first hyphen.</summary>
    /// <param name="tag">The tag or culture name.</param>
    /// <returns>For example <c>de</c> for <c>de-CH</c>.</returns>
    private static string PrimarySubtag(string tag) => tag.Split('-')[0];
}
