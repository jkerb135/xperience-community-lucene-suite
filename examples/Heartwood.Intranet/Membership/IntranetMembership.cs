using System.Threading.RateLimiting;

using Kentico.Membership;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Heartwood.Intranet.Membership;

/// <summary>Registers ASP.NET Identity on Kentico members and member roles, with the intranet's sign-in cookie.</summary>
public static class IntranetMembership
{
    /// <summary>Path of the sign-in page; Kentico's router sends anonymous visitors of a secured page here.</summary>
    public const string SignInPath = "/account/sign-in";

    /// <summary>Path of the page a signed-in member sees for a page their roles do not open.</summary>
    public const string AccessDeniedPath = "/account/denied";

    /// <summary>Name of the rate limiting policy on the sign-in post.</summary>
    public const string SignInPolicy = "sign-in";

    /// <summary>Text of the answer to a sign-in post over the limit.</summary>
    public const string TooManyAttempts = "Too many sign-in attempts. Wait a minute and try again.";

    /// <summary>
    /// Adds Identity over Kentico's member and member role stores: members sign in with their user name and password, and the principal carries
    /// one role claim per Kentico member role code name, as Kentico's page check and the Suite's access filter read them. A disabled member
    /// cannot sign in. Sign-in posts are limited to 5 a minute per client IP address (the <see cref="SignInPolicy"/> policy, which needs
    /// <c>UseRateLimiter</c>); a post over the limit gets 429 with <see cref="TooManyAttempts"/>.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddIntranetMembership(this IServiceCollection services)
    {
        services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                // Kentico keeps a member's confirmed state as MemberEnabled, so a disabled member is an unconfirmed account.
                options.SignIn.RequireConfirmedAccount = true;
                options.User.RequireUniqueEmail = true;
            })
            .AddUserStore<ApplicationUserStore<ApplicationUser>>()
            .AddRoleStore<ApplicationRoleStore<ApplicationRole>>()
            .AddUserManager<UserManager<ApplicationUser>>()
            .AddRoleManager<RoleManager<ApplicationRole>>()
            .AddSignInManager<SignInManager<ApplicationUser>>();

        // After AddIdentity, which sets the cookie defaults this replaces. Kentico's router answers 401 for an anonymous visitor of a secured
        // page (sent to the sign-in page) and 403 for a member without one of its roles (sent to the access denied page).
        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = SignInPath;
            options.AccessDeniedPath = AccessDeniedPath;
            options.Cookie.Name = "heartwood.intranet.auth";
        });

        // Kentico's member store keeps no lockout data, so password guessing is slowed per client instead.
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(SignInPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, cancellationToken) =>
                new ValueTask(context.HttpContext.Response.WriteAsync(TooManyAttempts, cancellationToken));
        });

        return services;
    }
}
