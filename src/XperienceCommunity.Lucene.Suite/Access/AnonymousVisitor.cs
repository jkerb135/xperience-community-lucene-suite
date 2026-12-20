using System.Globalization;
using System.Reflection;

using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Runs code as if the web request came from a visitor nothing is known about.</summary>
internal static class AnonymousVisitor
{
    /// <summary>Where Kentico keeps a request's website channel; not a documented name, so <see cref="Run"/> checks the outcome.</summary>
    private const string ChannelKey = "Kentico.WebsiteChannelContext";

    /// <summary>An execution context outside every request, in which setting the accessor's request touches no other code's.</summary>
    private static readonly Lazy<ExecutionContext> OutsideRequests = new(() =>
    {
        ExecutionContext? context = null;
        var thread = new Thread(() => context = ExecutionContext.Capture());
        // Unlike Start, it does not carry over the current request.
        thread.UnsafeStart();
        thread.Join();
        return context!;
    });

    /// <summary>
    /// Runs <paramref name="action"/> with a request that keeps only the scheme, host and website channel of <paramref name="from"/>: no user, cookies,
    /// path, query string, other headers, session or preview. The caller's own request is unchanged.
    /// </summary>
    /// <param name="accessor">Gives the action its request; null when the site has none, and the action then runs as it is.</param>
    /// <param name="from">The request to keep those of; null gives the action a blank one.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    /// <exception cref="InvalidOperationException">When the website channel cannot be carried over, before <paramref name="action"/> runs.</exception>
    public static void Run(IHttpContextAccessor? accessor, HttpContext? from, IServiceProvider services, Action action)
    {
        if (accessor is null)
        {
            action();
            return;
        }

        var anonymous = new DefaultHttpContext { RequestServices = services };
        if (from is not null)
        {
            anonymous.RequestAborted = from.RequestAborted;
            (anonymous.Request.Scheme, anonymous.Request.Host) = (from.Request.Scheme, from.Request.Host);
            if (from.Items.TryGetValue(ChannelKey, out object? data) && data is not null)
            {
                anonymous.Items[ChannelKey] = WithoutPreview(data);
            }
        }

        // Kentico's service reads the accessor's request each time it is asked.
        var channel = services.GetService<IWebsiteChannelContext>();
        int? channelId = channel?.WebsiteChannelID;
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

        // Setting the accessor's request clears it for all code of the request that shares the execution context, so it is set in another one.
        ExecutionContext.Run(OutsideRequests.Value, _ =>
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
            accessor.HttpContext = anonymous;
            if (from is not null && channel?.WebsiteChannelID != channelId || channel?.IsPreview == true)
            {
                // A filter that restricts one channel would otherwise take this for another one.
                throw new InvalidOperationException("The website channel could not be carried over to the anonymous request.");
            }

            action();
        }, null);
    }

    /// <summary>A copy of Kentico's channel data outside preview, so the request's own stays as it is.</summary>
    /// <param name="channel">The data.</param>
    /// <returns>The copy.</returns>
    private static object WithoutPreview(object channel)
    {
        object copy = typeof(object).GetMethod(nameof(MemberwiseClone), BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(channel, null)!;
        copy.GetType().GetProperty(nameof(IWebsiteChannelContext.IsPreview))?.SetValue(copy, false);
        return copy;
    }
}
