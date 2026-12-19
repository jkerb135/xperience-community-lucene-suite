using System.Threading.RateLimiting;

using Heartwood.Features.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Filters;

namespace Heartwood.Features.Burl;

/// <summary>One message of the conversation the browser sends.</summary>
/// <param name="Role"><c>user</c> for the visitor, <c>assistant</c> for an earlier answer of Burl.</param>
/// <param name="Text">The message's plain text.</param>
public sealed record BurlMessage(string? Role, string? Text);

/// <summary>The body of <c>POST /burl/ask</c>: the conversation so far, ending with the visitor's new message.</summary>
/// <param name="Messages">The messages, oldest first.</param>
/// <param name="Language">The page's content language code name, for example <c>en</c> or <c>de</c>; the search is limited to it.</param>
public sealed record BurlRequest(IReadOnlyList<BurlMessage>? Messages, string? Language);

/// <summary>Burl's answer.</summary>
/// <param name="Status">One of the <see cref="BurlStatus"/> values.</param>
/// <param name="Text">The model's plain-text answer; null unless the status is <see cref="BurlStatus.Answer"/> or <see cref="BurlStatus.NoResults"/>.</param>
/// <param name="Hits">The hits of the last search the model ran, at most 5; empty when it found nothing or did not search.</param>
/// <param name="Total">Matching documents of that search; 0 when it did not search.</param>
/// <param name="SearchUrl">The store's search page with the same text and filters; null when the model did not search.</param>
/// <param name="ResetsAt">When the client address may send again; set only with <see cref="BurlStatus.RateLimited"/>.</param>
public sealed record BurlAnswer(string Status, string? Text, IReadOnlyList<HitView> Hits, int Total, string? SearchUrl, DateTimeOffset? ResetsAt)
{
    /// <summary>An answer with only a status: no text, hits or links.</summary>
    /// <param name="status">One of the <see cref="BurlStatus"/> values.</param>
    /// <returns>The answer.</returns>
    public static BurlAnswer Of(string status) => new(status, null, [], 0, null, null);
}

/// <summary>The values of <see cref="BurlAnswer.Status"/>.</summary>
public static class BurlStatus
{
    /// <summary>The model answered; any hits are those of its last search.</summary>
    public const string Answer = "answer";

    /// <summary>The model's last search found nothing.</summary>
    public const string NoResults = "noResults";

    /// <summary>The client address sent more than its hourly messages (HTTP 429).</summary>
    public const string RateLimited = "rateLimited";

    /// <summary>The conversation has more visitor messages than allowed; the model was not called.</summary>
    public const string TurnLimit = "turnLimit";

    /// <summary>The model failed, timed out or answered nothing (HTTP 503).</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>Registers and maps Burl, the store's chat assistant, at <see cref="Path"/>.</summary>
public static class BurlEndpoints
{
    /// <summary>The path of Burl's endpoint.</summary>
    public const string Path = "/burl/ask";

    /// <summary>The rate limiter policy of Burl's endpoint.</summary>
    private const string RateLimitPolicy = "Burl";

    /// <summary>Largest request body read: the longest conversation the limits allow, with room for JSON.</summary>
    private const long MaxBodyBytes = 128 * 1024;

    /// <summary>
    /// Adds <see cref="BurlOptions"/> from <c>Heartwood:Burl</c> (validated at startup), <see cref="BurlAssistant"/> and the rate limiter
    /// policy of Burl's endpoint. The application must call <c>UseRateLimiter</c>.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddBurl(this IServiceCollection services)
    {
        services.AddOptions<BurlOptions>().BindConfiguration(BurlOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<BurlAssistant>();
        services.AddRateLimiter(options => options.AddPolicy<string, BurlRateLimitPolicy>(RateLimitPolicy));
        return services;
    }

    /// <summary>
    /// Maps <c>POST</c> <see cref="Path"/>, answering from the declared search <paramref name="searchName"/>, when Burl is enabled and a chat client
    /// is registered; maps nothing otherwise. Requests are rate limited per client address and bodies over 128 KB are refused.
    /// </summary>
    /// <param name="endpoints">The application.</param>
    /// <param name="searchName">The declared search whose filters the model may set, by name.</param>
    /// <param name="definition">That search's definition, which binds the filter values.</param>
    /// <returns>The same endpoint builder.</returns>
    public static IEndpointRouteBuilder MapBurl(this IEndpointRouteBuilder endpoints, string searchName, SuiteSearchDefinition definition)
    {
        if (ChatClient(endpoints.ServiceProvider) is null)
        {
            return endpoints;
        }

        endpoints.MapPost(Path, (HttpContext context, BurlAssistant burl) => burl.AskAsync(context, searchName, definition))
            .RequireRateLimiting(RateLimitPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));
        return endpoints;
    }

    /// <summary>The chat client Burl answers with.</summary>
    /// <param name="services">The application's or request's services.</param>
    /// <returns>The registered chat client; null when Burl is turned off or none is registered.</returns>
    public static IChatClient? ChatClient(IServiceProvider services) =>
        services.GetRequiredService<IOptions<BurlOptions>>().Value.Enabled ? services.GetService<IChatClient>() : null;
}

/// <summary>
/// Burl's rate limit: <see cref="BurlOptions.MessagesPerHour"/> requests per client address in a fixed hour, without queuing. A rejected request
/// gets 429 with the <see cref="BurlStatus.RateLimited"/> answer and when the window resets.
/// </summary>
/// <param name="options">The hourly limit.</param>
/// <param name="clock">The current time, for the reset time.</param>
internal sealed class BurlRateLimitPolicy(IOptions<BurlOptions> options, TimeProvider clock) : IRateLimiterPolicy<string>
{
    /// <summary>Writes the 429 answer with the reset time, when the limiter gives one.</summary>
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        DateTimeOffset? resetsAt = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? clock.GetUtcNow() + retryAfter : null;
        return new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(BurlAnswer.Of(BurlStatus.RateLimited) with { ResetsAt = resetsAt }, cancellationToken));
    };

    /// <summary>The fixed-window partition of the request's client address.</summary>
    /// <param name="httpContext">The request.</param>
    /// <returns>The partition; requests without an address share one.</returns>
    public RateLimitPartition<string> GetPartition(HttpContext httpContext) =>
        RateLimitPartition.GetFixedWindowLimiter(httpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.MessagesPerHour,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0,
        });
}
