using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using XperienceCommunity.Lucene.Suite.Mcp;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class LuceneSuiteMcpTests
{
    private const string SuitePath = "/lucene-suite/mcp";
    private const string OtherPath = "/other/mcp";
    private const string Policy = "mcp-test";
    private const string Key = "test-key";

    // Bug: a tool is missing or renamed, its description differs from the function's, it is not marked read-only, or the application's
    // own MCP tools, prompts or handlers are served beside the Suite's.
    [Fact]
    public async Task SuiteEndpoint_ListsTheFunctionsAsReadOnlyTools_AndNothingElse()
    {
        await using var app = await Start();
        await using var client = await Connect(app, SuitePath, Key);

        var tools = await client.ListToolsAsync();

        var functions = SuiteAiFunctionsTests.Functions().Functions;
        Assert.Equal(functions.Select(function => (function.Name, function.Description)).Order(), tools.Select(tool => (tool.Name, tool.Description)).Order());
        Assert.All(tools, tool => Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint));
        Assert.Equal("Lucene Suite", client.ServerInfo?.Name);
        Assert.Null(client.ServerCapabilities?.Prompts);
        Assert.Null(client.ServerCapabilities?.Resources);
        Assert.Null(client.ServerInstructions);
    }

    // Bug: a call does not reach the function, or its error result is lost or turned into a protocol error.
    [Fact]
    public async Task CallTool_ReturnsTheFunctionsErrorResult()
    {
        await using var app = await Start();
        await using var client = await Connect(app, SuitePath, Key);

        var result = await client.CallToolAsync("list_synonyms", new Dictionary<string, object?> { ["index"] = "typo" });

        var expected = Assert.IsType<JsonElement>(await SuiteAiFunctionsTests.Functions().Functions.Single(function => function.Name == "list_synonyms")
            .InvokeAsync(new AIFunctionArguments(new Dictionary<string, object?> { ["index"] = "typo" })));
        var content = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text).RootElement;
        Assert.Equal(expected.GetProperty("error").GetString(), content.GetProperty("error").GetString());
        Assert.Contains("'typo'", content.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    // Bug: the Suite's tools leak to another MCP endpoint of the application, one that does not require the Suite's policy, or the Suite's
    // registration drops the application's own session callback.
    [Fact]
    public async Task OtherMcpEndpoint_DoesNotListTheSuitesTools_AndKeepsTheApplicationsSessionCallback()
    {
        await using var app = await Start();
        await using var client = await Connect(app, OtherPath, key: null);

        var tools = await client.ListToolsAsync();

        Assert.Equal("other", Assert.Single(tools).Name);
        Assert.Equal("application", client.ServerInstructions);
    }

    // Bug: the endpoint answers a request that does not meet the policy.
    [Theory]
    [InlineData(null)]
    [InlineData("Bearer wrong")]
    public async Task SuiteEndpoint_WithoutThePolicy_Is401(string? authorization)
    {
        await using var app = await Start();

        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsStatus(app, SuitePath, authorization));
    }

    /// <summary>Sends a raw MCP <c>tools/list</c> request to <paramref name="path"/> with an optional Authorization header.</summary>
    /// <returns>The response's status code.</returns>
    internal static async Task<HttpStatusCode> ListToolsStatus(WebApplication app, string path, string? authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await app.GetTestClient().SendAsync(request);
        return response.StatusCode;
    }

    // Bug: a missing policy name maps an endpoint anyone can call, or a misspelled one fails only on the first call.
    [Theory]
    [InlineData("", typeof(ArgumentException))]
    [InlineData(" ", typeof(ArgumentException))]
    [InlineData("missing", typeof(InvalidOperationException))]
    public async Task Map_WithoutARegisteredPolicy_Throws(string policy, Type expected)
    {
        await using var app = Build(services => services.AddLuceneSuiteMcp());

        Assert.IsAssignableFrom(expected, Record.Exception(() => app.MapLuceneSuiteMcp(SuitePath, policy)));
    }

    // Bug: the endpoint maps with no Suite tools and the application's tools behind the policy, or a session started there can be continued at
    // an endpoint without the policy.
    [Fact]
    public async Task Map_WithoutAddLuceneSuiteMcp_OrWithStatefulSessions_Throws()
    {
        await using var withoutAdd = Build(services => services.AddMcpServer().WithHttpTransport());
        await using var stateful = Build(services => services.AddLuceneSuiteMcp().Configure<HttpServerTransportOptions>(o => o.Stateless = false));

        Assert.Throws<InvalidOperationException>(() => withoutAdd.MapLuceneSuiteMcp(SuitePath, Policy));
        Assert.Throws<InvalidOperationException>(() => stateful.MapLuceneSuiteMcp(SuitePath, Policy));
    }

    /// <summary>
    /// Starts a test server with the Suite's endpoint behind <see cref="Policy"/>, and another MCP endpoint with the application's own tool,
    /// prompt, resource handler and session callback.
    /// </summary>
    private static async Task<WebApplication> Start()
    {
        var app = Build(services =>
        {
            services.AddLuceneSuiteMcp();
            services.AddMcpServer()
                .WithTools([McpServerTool.Create(() => "other", new McpServerToolCreateOptions { Name = "other" })])
                .WithPrompts([McpServerPrompt.Create(() => "other", new McpServerPromptCreateOptions { Name = "other" })])
                .WithListResourcesHandler((_, _) => ValueTask.FromResult(new ListResourcesResult()));
            services.Configure<HttpServerTransportOptions>(o => o.ConfigureSessionOptions = (_, server, _) =>
            {
                server.ServerInstructions = "application";
                return Task.CompletedTask;
            });
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapLuceneSuiteMcp(SuitePath, Policy);
        app.MapMcp(OtherPath);
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return app;
    }

    /// <summary>Builds an application with the Suite's functions, a test key scheme and <see cref="Policy"/>, plus <paramref name="configure"/>.</summary>
    private static WebApplication Build(Action<IServiceCollection> configure)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(SuiteAiFunctionsTests.Functions());
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, KeyHandler>(KeyHandler.SchemeName, null);
        builder.Services.AddAuthorization(o => o.AddPolicy(Policy, policy => policy.AddAuthenticationSchemes(KeyHandler.SchemeName).RequireAuthenticatedUser()));
        configure(builder.Services);
        return builder.Build();
    }

    /// <summary>Connects the SDK's own HTTP client to <paramref name="path"/>, sending <paramref name="key"/> as a bearer token when given.</summary>
    internal static async Task<McpClient> Connect(WebApplication app, string path, string? key)
    {
        var http = app.GetTestClient();
        var options = new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, path),
            AdditionalHeaders = key is null ? null : new Dictionary<string, string> { ["Authorization"] = $"Bearer {key}" },
        };
        return await McpClient.CreateAsync(new HttpClientTransport(options, http, NullLoggerFactory.Instance, ownsHttpClient: true));
    }

    /// <summary>Signs in requests that carry <see cref="Key"/> as a bearer token.</summary>
    private sealed class KeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestKey";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.Authorization == $"Bearer {Key}"
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(SchemeName)), SchemeName))
                : AuthenticateResult.NoResult());
    }
}
