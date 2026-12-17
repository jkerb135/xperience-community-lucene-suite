using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Projection;

/// <summary>The request a <see cref="SuiteHitProjector{TDocument, THit}"/> projects hits for.</summary>
public sealed class SuiteProjectionContext
{
    /// <summary>Creates the context of one request.</summary>
    /// <param name="indexName">The index searched.</param>
    /// <param name="endpointName">The declared search's name, else the endpoint's name, else its route pattern.</param>
    /// <param name="languageName">The request's Kentico language, or null when it has none.</param>
    /// <param name="isPreview">Whether the request is a Kentico preview; false when the state cannot be read.</param>
    /// <param name="state">The bound filter values.</param>
    /// <param name="httpContext">The request.</param>
    internal SuiteProjectionContext(string indexName, string endpointName, string? languageName, bool isPreview, IReadOnlyDictionary<string, IReadOnlyList<string>> state,
        HttpContext httpContext)
    {
        (IndexName, EndpointName, LanguageName, IsPreview) = (indexName, endpointName, languageName, isPreview);
        (State, HttpContext) = (state, httpContext);
    }

    /// <summary>The index searched.</summary>
    public string IndexName { get; }

    /// <summary>
    /// The name of the search: the declared name of a search added with <c>AddLuceneSuiteSearch</c>, on its pages and its mapped endpoint alike;
    /// for an endpoint mapped with its own definition, the endpoint's name from <c>WithName</c>, else its route pattern.
    /// </summary>
    public string EndpointName { get; }

    /// <summary>
    /// The request's language code name from Kentico's preferred language: the route's language, else the website channel's primary language. Null
    /// when Kentico cannot tell: routes such as <c>/api/…</c> carry no language route value, and when no website channel is resolved either, the
    /// lookup fails; a failing or blank lookup gives null, never an exception.
    /// </summary>
    public string? LanguageName { get; }

    /// <summary>
    /// Whether the request is a Kentico preview, as Kentico reports it, so a projector may load draft content; false when Kentico's preview state
    /// cannot be read. Preview searches, and searches whose preview state cannot be read, are never recorded.
    /// </summary>
    public bool IsPreview { get; }

    /// <summary>The request values of each filter that took effect, by filter name: visitor input, so encode it when writing it into URLs or markup.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> State { get; }

    /// <summary>The request, for request services and the path base.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>
    /// A link a client may follow: Kentico's <c>~/path</c> becomes a site path under the path base; a site path or an http(s) URL is kept;
    /// anything else (<c>javascript:</c>, <c>//host</c>, <c>/\host</c>, a value with a space or control character, blank) gives null. The default
    /// projection uses the same rule, also public as <see cref="SuiteSearchUrl.SafeLink"/>.
    /// </summary>
    /// <param name="url">A stored URL, for example the document's <c>Url</c> or an image path.</param>
    /// <returns>The safe link, or null.</returns>
    public string? Link(string? url) => SafeLink(url, HttpContext.Request).Href;

    /// <summary>Resolves Kentico's <c>~/</c> against the path base, then keeps only site paths and http(s) URLs.</summary>
    /// <param name="url">The stored URL, or null.</param>
    /// <param name="request">The request, for the path base and host.</param>
    /// <returns>The link (null when missing or unsafe) and whether it stays on this site.</returns>
    internal static (string? Href, bool SameSite) SafeLink(string? url, HttpRequest request) =>
        SuiteHitFields.SafeLink(url is not null && url.StartsWith("~/", StringComparison.Ordinal) ? request.PathBase + url[1..] : url, request);
}
