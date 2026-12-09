using CMS.Base;

using Kentico.Xperience.ManagementApi;

namespace LuceneSuiteExample.ManagementApi;

/// <summary>
/// Development-only Management API and Component Registry MCP endpoint, used by agents and scripts
/// to create the sample's content model and content.
/// </summary>
public static class ManagementApiRegistration
{
    /// <summary>Configuration key (and environment variable) holding the Management API secret.</summary>
    public const string SecretKey = "XBYK_MANAGEMENT_SECRET";

    /// <summary>
    /// Registers the Management API and the Component Registry MCP server when running in Development with
    /// <see cref="SecretKey"/> set. Does nothing otherwise, so the store runs without any configuration.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The same builder.</returns>
    public static WebApplicationBuilder AddSampleManagementApi(this WebApplicationBuilder builder)
    {
        if (!IsEnabled(builder.Environment, builder.Configuration))
        {
            return builder;
        }

        string secret = builder.Configuration[SecretKey]!;

        // The sample serves plain HTTP; without this, absolute URLs (including the Management API's
        // Page Builder discovery request) are generated with https and fail.
        builder.Services.Configure<UrlResolveOptions>(options => options.UseSSL = false);

        builder.Services.AddKenticoManagementApi(options =>
        {
            options.Secret = secret;

            // The seed script uploads its photos from here.
            options.AssetUploadDirectoryPath = "~/seed/images";
        });
        builder.Services
            .AddComponentRegistryMcpServices()
            .AddMcpServer()
            .WithHttpTransport()
            .WithComponentRegistryTools();

        return builder;
    }

    /// <summary>Adds the Management API middleware when it is registered. Must run before <c>UseKentico</c>.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication UseSampleManagementApi(this WebApplication app)
    {
        if (IsEnabled(app.Environment, app.Configuration))
        {
            app.UseKenticoManagementApi();
        }

        return app;
    }

    /// <summary>Maps the Component Registry MCP endpoint at <c>/mcp</c> when the Management API is registered.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication MapSampleMcp(this WebApplication app)
    {
        if (IsEnabled(app.Environment, app.Configuration))
        {
            app.MapMcp("/mcp");
        }

        return app;
    }

    /// <summary>Whether the Management API and MCP endpoint are on: Development with a secret configured.</summary>
    /// <param name="environment">The hosting environment.</param>
    /// <param name="configuration">Configuration that may hold <see cref="SecretKey"/>.</param>
    /// <returns><see langword="true"/> when both hold.</returns>
    private static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && !string.IsNullOrEmpty(configuration[SecretKey]);
}
