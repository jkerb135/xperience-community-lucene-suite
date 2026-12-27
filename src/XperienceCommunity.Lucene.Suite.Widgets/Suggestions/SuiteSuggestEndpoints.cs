using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Widgets.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Widgets;

/// <summary>Maps the browser endpoint for query suggestions, a thin adapter over <see cref="ISuiteSuggestions"/>.</summary>
public static class SuiteSuggestEndpoints
{
    /// <summary>The last path segment of the Did you mean route.</summary>
    private const string DidYouMeanMode = "did-you-mean";

    /// <summary>
    /// Maps <c>GET {pattern}?index=&amp;q=&amp;lang=</c>, returning a JSON array of strings for an index listed in
    /// <see cref="SuiteWidgetsOptions.SuggestionIndexes"/>: 404 for any other index, 400 when q is longer than
    /// <see cref="ISuiteSuggestions.MaxInputLength"/> or lang is malformed, 429 over <see cref="SuiteWidgetsOptions.SuggestionsPerMinute"/> per client IP.
    /// On an index with several languages the suggestions are the searches of the language the search endpoint would show for the same
    /// <c>lang</c> (<see cref="SuiteSearchUrl.LanguageParameter"/>), else of Kentico's preferred language of the request.
    /// Also maps <c>GET {pattern}/did-you-mean?index=&amp;q=&amp;lang=</c> on the same endpoint, returning a JSON array with zero or one corrected query text
    /// (<see cref="ISuiteSuggestions.DidYouMeanAsync"/>) under the same index opt-in, input limit, language, rate limit and caching.
    /// Both show only what the visitor may see, so only an anonymous visitor's response is publicly cacheable; a signed-in user's or a Kentico
    /// preview's, and any response for an index with a registered access filter, is <c>private, no-store</c>. Records no analytics. Requires AddLuceneSuiteWidgets.
    /// </summary>
    /// <returns>The endpoint serving both routes, for host-specific conventions.</returns>
    public static RouteHandlerBuilder MapLuceneSuiteSuggestions(this IEndpointRouteBuilder endpoints, string pattern = "/lucenesuite/suggest")
    {
        string path = "/" + pattern.Trim('/');
        endpoints.ServiceProvider.GetRequiredService<SuiteSuggestPath>().Value = path;
        // One endpoint with an optional last segment, so conventions the host adds apply to suggestions and Did you mean alike.
        return endpoints.MapGet(path + "/{mode?}", Get);
    }

    /// <summary>Handles a suggestions request, or a Did you mean request when <paramref name="mode"/> is <see cref="DidYouMeanMode"/>.</summary>
    /// <param name="context">The request; its response gets the Cache-Control header.</param>
    /// <param name="mode">The optional last path segment; anything but <see cref="DidYouMeanMode"/> is 404.</param>
    /// <param name="limiter">The per-client suggestions rate limiter, shared by both routes.</param>
    /// <param name="suggestions">The suggestions service.</param>
    /// <param name="language">Decides the language whose searches are suggested, as for the search endpoint.</param>
    /// <param name="options">Widgets options: the opted-in indexes and the cache lifetime.</param>
    /// <returns>
    /// 200 with a JSON string array; 404 for an unknown mode or an index not opted in; 400 for over-long text, and problem details naming
    /// <c>lang</c> (never its value) for a malformed or ambiguous language; 429 over the rate limit.
    /// </returns>
    private static async Task<IResult> Get(HttpContext context, string? mode, SuiteSuggestRateLimiter limiter, ISuiteSuggestions suggestions, SuiteSearchLanguage language,
        IOptions<SuiteWidgetsOptions> options)
    {
        context.Response.Headers.CacheControl = "no-store";
        bool didYouMean = mode is not null;
        if (didYouMean && !string.Equals(mode, DidYouMeanMode, StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        if (!limiter.TryAcquire(context))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var widgets = options.Value;
        string requested = context.Request.Query["index"].ToString();
        string? index = widgets.SuggestionIndexes.FirstOrDefault(name => string.Equals(name, requested, StringComparison.OrdinalIgnoreCase));
        if (index is null)
        {
            return Results.NotFound();
        }

        string q = context.Request.Query["q"].ToString();
        if (q.Length > ISuiteSuggestions.MaxInputLength)
        {
            return Results.BadRequest();
        }

        // The language is decided as for the search endpoint: lang names it, else Kentico's preferred language. That one comes from the URL
        // alone (the route's language, else the language or primary language of the channel the host names), so the public Cache-Control
        // below never lets a shared cache answer one language with another's suggestions.
        var (languageName, languageProblem) = language.Resolve(context, index,
            context.Request.Query.TryGetValue(SuiteSearchUrl.LanguageParameter, out var tag) ? tag : (StringValues?)null);
        if (languageProblem is not null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [SuiteSearchUrl.LanguageParameter] = [languageProblem] },
                detail: "The query string does not fit this endpoint.");
        }

        IReadOnlyList<string> result = [];
        if (q.Length > 0 && didYouMean)
        {
            // Strings only, like suggestions: the source of the correction is not exposed to browsers.
            var correction = await suggestions.DidYouMeanAsync(index, q, languageName, context.RequestAborted);
            result = correction is null ? [] : [correction.Text];
        }
        else if (q.Length > 0)
        {
            result = await suggestions.SuggestAsync(index, q, languageName: languageName, cancellationToken: context.RequestAborted);
        }
        // Suggestions and corrections show only what the visitor may see, so only an anonymous visitor's answer, the same for every anonymous
        // visitor, may be kept by a shared cache. A signed-in user's or a Kentico preview's answer is never stored, nor is any answer of an index
        // with a registered access filter, which may tell anonymous visitors apart (by host name, region or cookie).
        bool shared = context.User.Identity?.IsAuthenticated != true && !SuiteVisitorAccess.InKenticoPreview(context)
            && !context.RequestServices.GetRequiredService<SiteAccessFilters>().Any(index);
        context.Response.Headers.CacheControl = !shared ? "private, no-store"
            : widgets.SuggestionsMaxAgeSeconds == 0 ? "no-store"
            : string.Create(CultureInfo.InvariantCulture, $"public, max-age={widgets.SuggestionsMaxAgeSeconds}");
        return Results.Json(result);
    }
}

/// <summary>The path <see cref="SuiteSuggestEndpoints.MapLuceneSuiteSuggestions"/> mapped, without PathBase; null until it is called.</summary>
internal sealed class SuiteSuggestPath
{
    public string? Value { get; set; }
}
