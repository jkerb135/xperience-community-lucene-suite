using System.Globalization;
using System.Reflection;

using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Runs code as if the web request came from a visitor nothing is known about.</summary>
internal static class AnonymousVisitor
{
    /// <summary>Where Kentico keeps a request's website channel; not a documented name, so the outcome is checked each time.</summary>
    internal const string ChannelKey = "Kentico.WebsiteChannelContext";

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
    /// Runs <paramref name="action"/> with a request that keeps only the scheme, host and website channel of the current one: no user, cookies,
    /// path, query string, other headers, session or preview. Outside a web request every value but the user and the cookies is unknown and throws
    /// (<see cref="RequestlessVisitor"/>). The caller's own request is unchanged.
    /// </summary>
    /// <param name="accessor">Gives the action its request; null when the site has none, and the action then runs as it is.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    /// <exception cref="InvalidOperationException">When the website channel cannot be carried over, before <paramref name="action"/> runs.</exception>
    public static void Run(IHttpContextAccessor? accessor, IServiceProvider services, Action action)
    {
        if (accessor?.HttpContext is not { } from)
        {
            Run(accessor, new RequestlessVisitor(null), services, action);
            return;
        }

        var anonymous = new DefaultHttpContext { RequestServices = services, RequestAborted = from.RequestAborted };
        (anonymous.Request.Scheme, anonymous.Request.Host) = (from.Request.Scheme, from.Request.Host);
        if (from.Items.TryGetValue(ChannelKey, out object? data) && data is not null)
        {
            anonymous.Items[ChannelKey] = WithoutPreview(data);
        }

        // Kentico's service reads the accessor's request each time it is asked.
        var channel = services.GetService<IWebsiteChannelContext>();
        int? channelId = channel?.WebsiteChannelID;
        RunIn(accessor, anonymous, () =>
        {
            if (channel?.WebsiteChannelID != channelId || channel?.IsPreview == true)
            {
                // A filter that restricts one channel would otherwise take this for another one.
                throw new InvalidOperationException("The website channel could not be carried over to the anonymous request.");
            }

            action();
        });
    }

    /// <summary>
    /// Runs <paramref name="action"/> for a visitor without a web request, whatever request the caller is in: the visitor's website channel, when
    /// it is known, is the current one, and asking for an unknown value throws. The caller's own request is unchanged.
    /// </summary>
    /// <param name="accessor">Gives the action its request; null when the site has none.</param>
    /// <param name="visitor">What is known.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    /// <exception cref="UnknownValueException">When <paramref name="action"/> asked for an unknown value, also when it caught the exception.</exception>
    /// <exception cref="InvalidOperationException">When the website channel cannot be set, before <paramref name="action"/> runs.</exception>
    public static void Run(IHttpContextAccessor? accessor, RequestlessVisitor visitor, IServiceProvider services, Action action)
    {
        var channel = services.GetService<IWebsiteChannelContext>();
        if (accessor is null)
        {
            if (channel is not null)
            {
                throw new InvalidOperationException("The website channel cannot be set without an IHttpContextAccessor.");
            }

            action();
            visitor.ThrowIfAsked();
            return;
        }

        // Read before the request is replaced: Kentico's data access sees the caller's own.
        int? channelId = channel is not null && visitor.WebsiteChannelName is { } name ? services.GetService<WebsiteChannelIds>()?.Find(name) : null;
        var context = visitor.CreateContext(services, out var items);
        RunIn(accessor, context, () =>
        {
            if (channel is not null && channelId is { } id)
            {
                Set(channel, nameof(channel.WebsiteChannelID), id);
                Set(channel, nameof(channel.WebsiteChannelName), visitor.WebsiteChannelName!);
            }

            items.Complete = true;
            if (channel is not null && !IsAsKnown(channel, channelId, visitor.WebsiteChannelName))
            {
                throw new InvalidOperationException("The website channel could not be set for the anonymous visitor.");
            }

            visitor.Forget();
            action();
            visitor.ThrowIfAsked();
        });
    }

    /// <summary>Runs <paramref name="action"/> with <paramref name="context"/> as the accessor's request and the caller's culture.</summary>
    /// <param name="accessor">Gives the action its request.</param>
    /// <param name="context">The request.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    private static void RunIn(IHttpContextAccessor accessor, HttpContext context, Action action)
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

        // Setting the accessor's request clears it for all code of the request that shares the execution context, so it is set in another one.
        ExecutionContext.Run(OutsideRequests.Value, _ =>
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
            accessor.HttpContext = context;
            action();
        }, null);
    }

    /// <summary>Sets a property Kentico's channel service has beside its interface; does nothing when the site's service has none.</summary>
    /// <param name="channel">The service.</param>
    /// <param name="property">The property's name.</param>
    /// <param name="value">The value.</param>
    private static void Set(IWebsiteChannelContext channel, string property, object value)
    {
        if (channel.GetType().GetProperty(property) is { CanWrite: true } settable)
        {
            settable.SetValue(channel, value);
        }
    }

    /// <summary>Whether the channel service says what is known, and throws when the channel is not known.</summary>
    /// <param name="channel">The service.</param>
    /// <param name="channelId">The known website channel's ID, or null.</param>
    /// <param name="channelName">The known website channel's code name.</param>
    /// <returns>False when a filter would be told another channel, a preview, or that there is none.</returns>
    private static bool IsAsKnown(IWebsiteChannelContext channel, int? channelId, string? channelName)
    {
        try
        {
            return channel.WebsiteChannelID == channelId && channel.WebsiteChannelName == channelName && !channel.IsPreview;
        }
        catch (UnknownValueException)
        {
            return channelId is null;
        }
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
