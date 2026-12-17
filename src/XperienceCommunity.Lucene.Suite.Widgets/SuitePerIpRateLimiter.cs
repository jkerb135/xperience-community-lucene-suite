using System.Globalization;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.Widgets;

/// <summary>
/// Per-IP token bucket limit for one of the package's browser endpoints, owned by the package so the host's rate limiter settings and
/// middleware are not involved. Each endpoint has its own subclass, so each has its own budget.
/// </summary>
internal abstract class SuitePerIpRateLimiter : IDisposable
{
    /// <summary>Response header of a rejected request naming the budget it ran out of, so a browser can pause every endpoint sharing that budget.</summary>
    internal const string LimitHeader = "Lucene-Suite-Limit";

    /// <summary>The period the permits are counted over, also the retry time when the limiter's lease gives none.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<HttpContext>? limiter;
    private readonly LogThrottle warnings;
    private readonly ILogger logger;
    private readonly string requests;
    private readonly string setting;
    private readonly string budget;

    /// <summary>Creates the limiter.</summary>
    /// <param name="permits">Requests accepted per client IP per minute, sustained, and the largest burst; 0 turns the limit off.</param>
    /// <param name="budget">The budget's name sent in <see cref="LimitHeader"/>: <c>searches</c>, <c>typeahead</c>, <c>suggestions</c> or <c>events</c>.</param>
    /// <param name="requests">What the endpoint receives, for the warning, for example "suggestions".</param>
    /// <param name="setting">The <see cref="SuiteWidgetsOptions"/> property that sets <paramref name="permits"/>, for the warning.</param>
    /// <param name="timeProvider">Times the warning throttle.</param>
    /// <param name="logger">Receives at most one rejection warning a minute.</param>
    protected SuitePerIpRateLimiter(int permits, string budget, string requests, string setting, TimeProvider timeProvider, ILogger logger)
    {
        if (permits > 0)
        {
            // A bucket of `permits` refilled one token at a time: a burst up to the limit, then `permits` a minute sustained, and a rejection's
            // retry time is the wait for the next token rather than the rest of a minute.
            limiter = PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetTokenBucketLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = permits,
                    TokensPerPeriod = 1,
                    ReplenishmentPeriod = Window / permits,
                    QueueLimit = 0,
                    AutoReplenishment = true,
                }));
        }

        warnings = new LogThrottle(timeProvider, Window);
        this.logger = logger;
        this.requests = requests;
        this.setting = setting;
        this.budget = budget;
    }

    /// <summary>
    /// Takes one permit for the request's client IP. A rejection sets <c>Retry-After</c> (whole seconds, at least 1) and <see cref="LimitHeader"/>
    /// on the response, for the caller's 429.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns>False when the IP is over the limit; the first rejection in a minute logs a warning.</returns>
    public bool TryAcquire(HttpContext context)
    {
        if (limiter is null)
        {
            return true;
        }

        using var lease = limiter.AttemptAcquire(context);
        if (lease.IsAcquired)
        {
            return true;
        }

        var retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : Window;
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        context.Response.Headers[LimitHeader] = budget;
        if (warnings.ShouldLog())
        {
            logger.LogWarning(
                "Lucene Suite {Requests} were rejected by the per-IP limit (LuceneSuite Widgets {Setting}). Behind a proxy or CDN, configure forwarded headers so each visitor has their own IP, or set {Setting} to 0 if the proxy limits requests.",
                requests, setting, setting);
        }

        return false;
    }

    /// <summary>Releases the limiter's timers.</summary>
    public void Dispose()
    {
        limiter?.Dispose();
        GC.SuppressFinalize(this);
    }
}
