using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

using XperienceCommunity.Lucene.Suite.Ai;

namespace XperienceCommunity.Lucene.Suite.Mcp;

/// <summary>Registers and maps an MCP server whose tools are the Suite's <see cref="SuiteAiFunctions"/>.</summary>
public static class LuceneSuiteMcpExtensions
{
    /// <summary>
    /// Adds the MCP server with the HTTP transport, and gives the endpoint that <see cref="MapLuceneSuiteMcp"/> maps the Suite's AI
    /// functions as read-only tools. Other MCP endpoints of the application do not list them. Requires <c>AddLuceneSuite</c>; calling it
    /// again adds nothing.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns><paramref name="services"/>.</returns>
    public static IServiceCollection AddLuceneSuiteMcp(this IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(SuiteTools)))
        {
            return services;
        }

        services.AddSingleton<SuiteTools>();
        services.AddMcpServer().WithHttpTransport();

        // The tools are not registered with the server, which every MCP endpoint of the application shares; each request to the Suite's
        // endpoint gets them, and only them, here. Runs after the application's own session callback, which it keeps.
        services.PostConfigure<HttpServerTransportOptions>(transport =>
        {
            var applicationCallback = transport.ConfigureSessionOptions;
            transport.ConfigureSessionOptions = async (context, server, cancellationToken) =>
            {
                if (applicationCallback is not null)
                {
                    await applicationCallback(context, server, cancellationToken);
                }

                if (context.GetEndpoint()?.Metadata.GetMetadata<SuiteEndpoint>() is not null)
                {
                    context.RequestServices.GetRequiredService<SuiteTools>().Serve(server);
                }
            };
        });
        return services;
    }

    /// <summary>
    /// Maps the Suite's MCP endpoint (Streamable HTTP) at <paramref name="pattern"/>, open only to requests that meet
    /// <paramref name="authorizationPolicy"/>: the tools check no permissions themselves and return search reports, synonyms and rules.
    /// </summary>
    /// <param name="endpoints">The application's endpoints.</param>
    /// <param name="pattern">The endpoint's route, such as <c>/lucene-suite/mcp</c>.</param>
    /// <param name="authorizationPolicy">The name of a registered authorization policy that every request must meet.</param>
    /// <returns>The endpoint's convention builder, for rate limiting or CORS.</returns>
    /// <exception cref="ArgumentException"><paramref name="authorizationPolicy"/> is null, empty or white space.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="AddLuceneSuiteMcp"/> was not called, no policy has the name, or the MCP HTTP transport is not stateless.
    /// </exception>
    public static IEndpointConventionBuilder MapLuceneSuiteMcp(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, string authorizationPolicy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationPolicy);
        var services = endpoints.ServiceProvider;
        if (services.GetService<SuiteTools>() is null)
        {
            throw new InvalidOperationException("Call services.AddLuceneSuiteMcp() before mapping the Lucene Suite MCP endpoint.");
        }

        // A misspelled policy fails here, at startup, rather than on the first call. The default provider answers synchronously.
        if (services.GetRequiredService<IAuthorizationPolicyProvider>().GetPolicyAsync(authorizationPolicy).GetAwaiter().GetResult() is null)
        {
            throw new InvalidOperationException($"No authorization policy named '{authorizationPolicy}' is registered.");
        }

        // A session started here could be continued by its ID at another MCP endpoint of the application that does not require the policy.
        if (services.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value.SessionMode != HttpServerSessionMode.Stateless)
        {
            throw new InvalidOperationException("The Lucene Suite MCP endpoint needs the stateless MCP HTTP transport (HttpServerTransportOptions.SessionMode = Stateless).");
        }

        return endpoints.MapMcp(pattern).RequireAuthorization(authorizationPolicy).WithMetadata(new SuiteEndpoint());
    }

    /// <summary>Marks the endpoint that serves the Suite's tools.</summary>
    private sealed class SuiteEndpoint;

    /// <summary>The Suite's AI functions as MCP tools, created once.</summary>
    /// <param name="functions">The Suite's AI functions.</param>
    private sealed class SuiteTools(SuiteAiFunctions functions)
    {
        private readonly McpServerTool[] tools =
            [.. functions.Functions.Select(function => McpServerTool.Create(function, new McpServerToolCreateOptions { ReadOnly = true }))];

        private readonly string version = typeof(SuiteTools).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        /// <summary>
        /// Makes <paramref name="server"/> a Lucene Suite server: the Suite's tools and nothing else the application registered (its tools,
        /// prompts, resources and handlers).
        /// </summary>
        /// <param name="server">The options of the server that answers the current request; changed in place.</param>
        public void Serve(McpServerOptions server)
        {
            server.ServerInfo = new() { Name = "Lucene Suite", Version = version };
            server.ServerInstructions = null;
            server.Capabilities = null;
            server.Handlers = new();
            server.PromptCollection = null;
            server.ResourceCollection = null;
            server.ToolCollection = [.. tools];
        }
    }
}
