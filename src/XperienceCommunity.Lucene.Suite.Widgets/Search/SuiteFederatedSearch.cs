using Microsoft.AspNetCore.Http;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>A federated search declared with <c>AddLuceneSuiteFederatedSearch</c>, not yet built.</summary>
/// <param name="Name">The federated search's name.</param>
/// <param name="Searches">The names of the declared searches it runs, in the order its groups answer.</param>
internal sealed record SuiteFederatedDeclaration(string Name, IReadOnlyList<string> Searches);

/// <summary>
/// One request that runs several declared searches with the same query text and visitor, each with its own rules, filters, access and paging,
/// and answers one group per search in declaration order.
/// </summary>
/// <param name="name">The federated search's name, recorded in analytics as the source of each group's search.</param>
/// <param name="groups">The declared searches, by name, in declaration order.</param>
/// <param name="limiter">The per-IP search limit; one federated request takes one permit per search it runs.</param>
internal sealed class SuiteFederatedSearch(string name, IReadOnlyList<(string Name, SuiteSearchEndpoint Search)> groups, SuiteSearchRateLimiter limiter)
{
    /// <summary>Answers one request.</summary>
    /// <param name="context">The request; its response gets no-store and refuses output caching.</param>
    /// <returns>
    /// 200 with one group per search (each with the status ok, notSearched or unavailable of its own search); 400 problem details naming the
    /// offending keys when the query string holds anything but <c>q</c> and <c>lang</c> or a group rejects them; 429 over the rate limit.
    /// </returns>
    /// <remarks>May record each group's search in analytics, read the contact's groups and run projectors with the request's services.</remarks>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    public async Task<IResult> HandleAsync(HttpContext context)
    {
        // Each group's results vary by visitor, so the answer is never stored, exactly as a single search's.
        SuiteSearchHttp.DisableCaching(context);
        // Each group is a search, so a federated request spends the visitor's budget as that many single requests would.
        if (groups.Any(_ => !limiter.TryAcquire(context)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        // Filters, pages and search continuation belong to one search, so the shared request carries only the text and the page's language.
        var unknown = context.Request.Query.Keys
            .Where(key => !key.Equals(SuiteSearchUrl.QueryParameter, StringComparison.OrdinalIgnoreCase) && !key.Equals(SuiteSearchUrl.LanguageParameter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (unknown.Count > 0)
        {
            return Results.ValidationProblem(SuiteSearchEndpoint.Problems([], unknown), detail: "The query string does not fit this search.");
        }

        var results = new List<SuiteFederatedGroup>(groups.Count);
        foreach (var (group, search) in groups)
        {
            var (envelope, problems) = await search.GroupAsync(context, context.Request.Query, name);
            if (problems is not null)
            {
                return Results.ValidationProblem(problems, detail: "The query string does not fit this search.");
            }

            results.Add(new SuiteFederatedGroup(group, envelope!));
        }

        return Results.Json(new SuiteFederatedResponse(context.Request.Query[SuiteSearchUrl.QueryParameter].ToString().Trim(), results));
    }
}

/// <summary>The JSON body of a federated search response.</summary>
/// <param name="Query">The trimmed query text.</param>
/// <param name="Groups">One group per declared search, in declaration order.</param>
internal sealed record SuiteFederatedResponse(string Query, IReadOnlyList<SuiteFederatedGroup> Groups);

/// <summary>One declared search's answer within a federated response.</summary>
/// <param name="Name">The declared search's name.</param>
/// <param name="Result">The search's envelope, as its own endpoint would answer the same text.</param>
internal sealed record SuiteFederatedGroup(string Name, SearchEndpointResponse Result);
