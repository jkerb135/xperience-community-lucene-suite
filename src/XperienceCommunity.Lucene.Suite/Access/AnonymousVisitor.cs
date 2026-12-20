using System.Globalization;

using Microsoft.AspNetCore.Http;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Runs code as if the web request came from a visitor nothing is known about.</summary>
internal static class AnonymousVisitor
{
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
    /// Runs <paramref name="action"/> with a request that keeps only the address without its query string: no user, cookies, headers or session.
    /// Outside a web request it runs as it is. The caller's own request is unchanged.
    /// </summary>
    /// <param name="accessor">Gives the action its request; null when the site has none.</param>
    /// <param name="services">The request's services.</param>
    /// <param name="action">Synchronous code; what it throws reaches the caller.</param>
    public static void Run(IHttpContextAccessor? accessor, IServiceProvider services, Action action)
    {
        if (accessor?.HttpContext is not { } current)
        {
            action();
            return;
        }

        var anonymous = new DefaultHttpContext { RequestServices = services, RequestAborted = current.RequestAborted };
        (anonymous.Request.Scheme, anonymous.Request.Host, anonymous.Request.PathBase, anonymous.Request.Path) =
            (current.Request.Scheme, current.Request.Host, current.Request.PathBase, current.Request.Path);
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

        // Setting the accessor's request clears it for all code of the request that shares the execution context, so it is set in another one.
        ExecutionContext.Run(OutsideRequests.Value, _ =>
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
            accessor.HttpContext = anonymous;
            action();
        }, null);
    }
}
