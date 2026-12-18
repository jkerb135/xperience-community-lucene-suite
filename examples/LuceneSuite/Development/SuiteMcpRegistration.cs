using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Mcp;

namespace Heartwood.Development;

/// <summary>
/// Development-only Lucene Suite MCP endpoint at <see cref="Path"/>, open to requests that send <see cref="KeySetting"/> as a bearer token.
/// </summary>
public static class SuiteMcpRegistration
{
    /// <summary>Configuration key holding the endpoint's bearer key; the environment variable is <c>Heartwood__Mcp__Key</c>.</summary>
    public const string KeySetting = "Heartwood:Mcp:Key";

    /// <summary>The endpoint's route.</summary>
    public const string Path = "/lucene-suite/mcp";

    /// <summary>The authorization policy the endpoint requires.</summary>
    public const string Policy = "LuceneSuiteMcp";

    /// <summary>
    /// Registers the Suite's MCP server with the bearer key scheme and <see cref="Policy"/> when running in Development with
    /// <see cref="KeySetting"/> set. Does nothing otherwise.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The same builder.</returns>
    public static WebApplicationBuilder AddHeartwoodSuiteMcp(this WebApplicationBuilder builder)
    {
        if (!IsEnabled(builder.Environment, builder.Configuration))
        {
            return builder;
        }

        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, KeyHandler>(KeyHandler.SchemeName, null);
        builder.Services.AddAuthorization(options =>
            options.AddPolicy(Policy, policy => policy.AddAuthenticationSchemes(KeyHandler.SchemeName).RequireAuthenticatedUser()));
        builder.Services.AddLuceneSuiteMcp();
        return builder;
    }

    /// <summary>Maps the endpoint when <see cref="AddHeartwoodSuiteMcp"/> registered it. Must run after <c>UseAuthorization</c>.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication MapHeartwoodSuiteMcp(this WebApplication app)
    {
        if (IsEnabled(app.Environment, app.Configuration))
        {
            app.MapLuceneSuiteMcp(Path, Policy);
        }

        return app;
    }

    /// <summary>Whether the endpoint is on: Development with a key configured.</summary>
    /// <param name="environment">The hosting environment.</param>
    /// <param name="configuration">Configuration that may hold <see cref="KeySetting"/>.</param>
    /// <returns><see langword="true"/> when both hold.</returns>
    private static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && !string.IsNullOrEmpty(configuration[KeySetting]);

    /// <summary>Signs in a request whose <c>Authorization: Bearer</c> value equals the configured key; never logs either value.</summary>
    /// <param name="options">The scheme's options.</param>
    /// <param name="logger">Creates the handler's logger.</param>
    /// <param name="encoder">Encodes URLs.</param>
    /// <param name="configuration">Holds <see cref="KeySetting"/>.</param>
    private sealed class KeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IConfiguration configuration)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <summary>The scheme's name.</summary>
        public const string SchemeName = "HeartwoodMcpKey";

        private const string Bearer = "Bearer ";

        /// <summary>Succeeds when the bearer value matches the key; otherwise no result, so the policy's challenge answers 401.</summary>
        /// <returns>The authentication result.</returns>
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string header = Request.Headers.Authorization.ToString();
            string? key = configuration[KeySetting];
            if (string.IsNullOrEmpty(key) || !header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            // Constant-time, so response timing does not reveal how much of the key a guess got right.
            bool matches = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[Bearer.Length..]), Encoding.UTF8.GetBytes(key));
            return Task.FromResult(matches
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(SchemeName)), SchemeName))
                : AuthenticateResult.NoResult());
        }
    }
}
