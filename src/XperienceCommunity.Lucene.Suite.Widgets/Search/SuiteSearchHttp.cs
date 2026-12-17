using System.Globalization;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Request rules of declared searches, on a page or at the search endpoint: same-origin continuation, caching, and the tracking parameters.</summary>
internal static class SuiteSearchHttp
{
    /// <summary>Request header that turns recording off for one request when its value is <c>off</c>; it can never turn recording on.</summary>
    internal const string RecordHeader = "Lucene-Suite-Record";

    /// <summary>Whether the request asks not to be recorded (<see cref="RecordHeader"/> is <c>off</c>, any case).</summary>
    /// <param name="request">The request.</param>
    /// <returns>True when the header is <c>off</c>; any other value, or none, leaves recording to the other rules.</returns>
    public static bool IsRecordOff(HttpRequest request) =>
        string.Equals(request.Headers[RecordHeader].FirstOrDefault(), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the request came from a page of the same origin, or from a client that sends no <c>Sec-Fetch-Site</c> header. A pasted, bookmarked
    /// or cross-site link starts a new search instead of colliding with the original visitor's rows.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>False when the header is present and not <c>same-origin</c>.</returns>
    public static bool IsSameOrigin(HttpRequest request) =>
        request.Headers["Sec-Fetch-Site"].FirstOrDefault() is null or "same-origin";

    /// <summary>
    /// The tracking rules of a search rendered on a page: a link with <c>sid</c> continues that search only from a same-origin request, so a pasted,
    /// bookmarked or cross-site link starts a new one; a new search with text is the visitor's submit, a continued one only when the link says so;
    /// a "Did you mean" link is credited only from same-origin navigation.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="searchId">The search id the link carries (set only together with its sequence), or null.</param>
    /// <param name="isSubmit">Whether the link marks itself as the visitor's submit (<c>submit=1</c>).</param>
    /// <param name="didYouMeanOf">The search whose "Did you mean" suggestion the link came from, or null.</param>
    /// <param name="query">The trimmed query text.</param>
    /// <returns>Whether the search continues <paramref name="searchId"/>, whether it is a submit, and the "Did you mean" search to credit.</returns>
    public static (bool Continues, bool IsSubmit, Guid? DidYouMeanOf) PageStep(HttpRequest request, Guid? searchId, bool isSubmit, Guid? didYouMeanOf, string query)
    {
        bool sameOrigin = IsSameOrigin(request);
        bool continues = searchId is not null && sameOrigin;
        return (continues, query.Length > 0 && (!continues || isSubmit), sameOrigin ? didYouMeanOf : null);
    }

    /// <summary>
    /// Sends <c>Cache-Control: no-store</c> (when the response has not started) and refuses output cache storage: a cached response would replay
    /// search ids and context-specific results to other visitors and skip analytics.
    /// </summary>
    /// <param name="context">The request whose response is changed.</param>
    public static void DisableCaching(HttpContext context)
    {
        if (!context.Response.HasStarted)
        {
            context.Response.Headers.CacheControl = "no-store";
        }

        if (context.Features.Get<IOutputCacheFeature>() is { } outputCache)
        {
            outputCache.Context.AllowCacheStorage = false;
        }
    }

    /// <summary>Parses a search id (<c>sid</c> or <c>dym</c>): any GUID format, except the empty GUID.</summary>
    /// <param name="value">The raw value, or null.</param>
    /// <param name="id">The id when the method returns true.</param>
    /// <returns>Whether the value is a non-empty GUID.</returns>
    public static bool TryParseSearchId(string? value, out Guid id) => Guid.TryParse(value, out id) && id != Guid.Empty;

    /// <summary>Parses a whole number in a range: digits only, no sign or spaces.</summary>
    /// <param name="value">The raw value, or null.</param>
    /// <param name="min">Lowest accepted value.</param>
    /// <param name="max">Highest accepted value.</param>
    /// <returns>The number, or null when the value is missing, not digits only, or outside the range.</returns>
    public static int? TryParseInt(string? value, int min, int max) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result) && result >= min && result <= max ? result : null;
}
