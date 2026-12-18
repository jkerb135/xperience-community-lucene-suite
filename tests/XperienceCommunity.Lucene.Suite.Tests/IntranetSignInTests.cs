using System.Net;

using Heartwood.Intranet.Membership;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The intranet example's sign-in post, behind its rate limit.</summary>
public sealed class IntranetSignInTests
{
    // Bug: the sign-in post has no limit, so a client can guess member passwords without end (Kentico's member store has no lockout).
    [Fact]
    public async Task SixthSignInPostInAMinute_GetsTooManyRequests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        // Kentico's member store is not registered: no post here reaches the controller, which is the only place that needs it.
        builder.Host.UseDefaultServiceProvider(options => options.ValidateOnBuild = false);
        builder.Services.AddIntranetMembership();
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(AccountController).Assembly);
        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        var client = app.GetTestClient();

        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 6; i++)
        {
            using var response = await client.PostAsync(IntranetMembership.SignInPath, new FormUrlEncodedContent([new("UserName", "staff"), new("Password", "wrong")]));
            statuses.Add(response.StatusCode);
            if (i == 5)
            {
                Assert.Equal(IntranetMembership.TooManyAttempts, await response.Content.ReadAsStringAsync());
            }
        }

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses[..5]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[5]);
    }
}
