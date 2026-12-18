using System.Net;

using Heartwood.Development;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class HeartwoodMcpTests
{
    private const string Key = "heartwood-test-key";

    // Bug: the configured key does not open the endpoint.
    [Fact]
    public async Task Development_WithTheKey_ListsTheSuitesTools()
    {
        await using var app = await Start(Environments.Development, Key);
        await using var client = await LuceneSuiteMcpTests.Connect(app, SuiteMcpRegistration.Path, Key);

        var tools = await client.ListToolsAsync();

        Assert.Equal(SuiteAiFunctionsTests.Functions().Functions.Count, tools.Count);
    }

    // Bug: a client that writes the scheme in lower case is locked out.
    [Fact]
    public async Task Development_WithTheKey_AcceptsTheSchemeInAnyCase()
    {
        await using var app = await Start(Environments.Development, Key);

        Assert.Equal(HttpStatusCode.OK, await LuceneSuiteMcpTests.ListToolsStatus(app, SuiteMcpRegistration.Path, $"bearer {Key}"));
    }

    // Bug: a missing, wrong, longer, shorter or non-bearer key opens the endpoint, or a length mismatch throws instead of failing.
    [Theory]
    [InlineData(null)]
    [InlineData("Bearer heartwood-test-kez")]
    [InlineData("Bearer heartwood-test-key-and-more")]
    [InlineData("Bearer heartwood")]
    [InlineData("Bearer ")]
    [InlineData("Basic heartwood-test-key")]
    [InlineData("Bearer:heartwood-test-key")]
    [InlineData("heartwood-test-key")]
    public async Task Development_WithoutTheKey_Is401(string? authorization)
    {
        await using var app = await Start(Environments.Development, Key);

        Assert.Equal(HttpStatusCode.Unauthorized, await LuceneSuiteMcpTests.ListToolsStatus(app, SuiteMcpRegistration.Path, authorization));
    }

    // Bug: the endpoint is mapped outside Development, or in Development without a key, where nothing could open it.
    [Theory]
    [InlineData("Production", Key)]
    [InlineData("Development", null)]
    [InlineData("Development", "")]
    public async Task OutsideDevelopment_OrWithoutAKey_IsNotMapped(string environment, string? key)
    {
        await using var app = await Start(environment, key);

        Assert.Equal(HttpStatusCode.NotFound, await LuceneSuiteMcpTests.ListToolsStatus(app, SuiteMcpRegistration.Path, $"Bearer {Key}"));
    }

    /// <summary>Starts a test server set up as Heartwood's Program sets up the endpoint, in <paramref name="environment"/> with <paramref name="key"/>.</summary>
    private static async Task<WebApplication> Start(string environment, string? key)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration[SuiteMcpRegistration.KeySetting] = key;
        builder.Services.AddSingleton(SuiteAiFunctionsTests.Functions());
        // The site signs members in with a cookie, so the key scheme is not the only one.
        builder.Services.AddAuthentication().AddCookie();
        builder.Services.AddAuthorization();
        builder.AddHeartwoodSuiteMcp();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHeartwoodSuiteMcp();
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
}
