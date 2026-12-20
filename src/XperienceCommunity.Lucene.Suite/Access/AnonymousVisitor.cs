using System.Globalization;
using System.Reflection;

using CMS.Websites.Routing;

using Kentico.Content.Web.Mvc;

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
    /// path, query string, other headers, session or preview; for an admin search. Outside a web request every value but the user and the
    /// cookies is unknown and throws (<see cref="RequestlessVisitor"/>). The caller's own request is unchanged.
    /// </summary>
    /// <param name="accessor">Gives the action its request; null when the site has none, and the action then runs as it is.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    /// <param name="leavesSite">
    /// Whether what the action decides is sent to an AI service: then every value but the website channel and its scheme and host throws as
    /// well, and so do those three when the request has no channel, as in the admin.
    /// </param>
    /// <exception cref="InvalidOperationException">When the website channel cannot be carried over, before <paramref name="action"/> runs.</exception>
    public static void Run(IHttpContextAccessor? accessor, IServiceProvider services, Action action, bool leavesSite = false)
    {
        if (accessor?.HttpContext is not { } from)
        {
            Run(accessor, new RequestlessVisitor(null), services, action);
            return;
        }

        // Kentico's service reads the accessor's request each time it is asked.
        var channel = services.GetService<IWebsiteChannelContext>();
        if (leavesSite)
        {
            // Without a website channel, as in the admin or an API endpoint, the request's host is not a visitor's, so it is unknown as well.
            var visitor = channel is { WebsiteChannelID: > 0 } known
                ? new RequestlessVisitor(new WebsiteChannel(known.WebsiteChannelID, known.WebsiteChannelName), from.Request.Scheme, from.Request.Host)
                : new RequestlessVisitor(null);
            Run(accessor, visitor, services, action);
            return;
        }

        var anonymous = new DefaultHttpContext { RequestServices = services, RequestAborted = from.RequestAborted };
        (anonymous.Request.Scheme, anonymous.Request.Host) = (from.Request.Scheme, from.Request.Host);
        if (from.Items.TryGetValue(ChannelKey, out object? data) && data is not null)
        {
            anonymous.Items[ChannelKey] = WithoutPreview(data);
        }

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
    /// <exception cref="InvalidOperationException">
    /// When the website channel cannot be set, or the site's channel service says something else, before <paramref name="action"/> runs.
    /// </exception>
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
        var known = channel is null ? null : visitor.Channel ?? (visitor.WebsiteChannelName is { } name ? services.GetService<WebsiteChannels>()?.Find(name) : null);
        var context = visitor.CreateContext(services, out var items);
        RunIn(accessor, context, () =>
        {
            if (known is not null)
            {
                SetChannel(accessor, known);
            }

            items.Complete = true;
            if (channel is not null && !IsAsKnown(channel, known))
            {
                throw visitor.Unknown("the website channel (the site's own IWebsiteChannelContext does not read it from the request)");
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

    /// <summary>
    /// Makes a channel the current one of the accessor's request with Kentico's own service, so a service of the site that wraps it says the same.
    /// </summary>
    /// <param name="accessor">Holds the request.</param>
    /// <param name="website">The channel.</param>
    /// <exception cref="InvalidOperationException">When this Kentico version has no such service.</exception>
    private static void SetChannel(IHttpContextAccessor accessor, WebsiteChannel website)
    {
        var type = typeof(IWebPageDataContextInitializer).Assembly.GetType("Kentico.Content.Web.Mvc.WebsiteChannelContext")
            ?? throw new InvalidOperationException("Kentico's website channel service was not found.");
        object service = Activator.CreateInstance(type, accessor)!;
        type.GetProperty(nameof(IWebsiteChannelContext.WebsiteChannelID))!.SetValue(service, website.Id);
        type.GetProperty(nameof(IWebsiteChannelContext.WebsiteChannelName))!.SetValue(service, website.Name);
    }

    /// <summary>Whether the channel service says what is known, and throws when the channel is not known.</summary>
    /// <param name="channel">The service.</param>
    /// <param name="known">The known website channel, or null.</param>
    /// <returns>False when a filter would be told another channel, a preview, or that there is none.</returns>
    private static bool IsAsKnown(IWebsiteChannelContext channel, WebsiteChannel? known)
    {
        try
        {
            return new WebsiteChannel(channel.WebsiteChannelID, channel.WebsiteChannelName) == known && !channel.IsPreview;
        }
        catch (UnknownValueException)
        {
            return known is null;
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
