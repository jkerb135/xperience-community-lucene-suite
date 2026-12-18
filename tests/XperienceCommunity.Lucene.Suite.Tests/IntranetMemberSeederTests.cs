using Heartwood.Intranet.Membership;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>When the intranet example's demo member seeder stays out of the member store.</summary>
public sealed class IntranetMemberSeederTests
{
    // Bug: demo members with a known password are created on a production site, after the switch turned seeding off, or with an empty password.
    [Theory]
    [InlineData("Production", true, null)]
    [InlineData("Development", true, "false")]
    [InlineData("Development", false, null)]
    public async Task OutsideDevelopment_SwitchedOff_OrWithoutAPassword_CreatesNothing(string environment, bool withPassword, string? seed)
    {
        var logger = new RecordingLogger<IntranetMemberSeeder>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntranetMemberSeeder.PasswordKey] = withPassword ? $"Aa1!{Guid.NewGuid():N}" : null,
            ["Heartwood:SeedIntranetMembers"] = seed,
        }).Build();
        // No Identity services: any attempt to read or create a role or member fails and is logged as an error.
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

        await new IntranetMemberSeeder(scopes, new HostingEnvironment { EnvironmentName = environment }, configuration, logger).StartAsync(default);

        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Error);
        Assert.Equal(environment == "Development" && seed is null && !withPassword,
            logger.Entries.Any(entry => entry.Level == LogLevel.Warning && entry.Message.Contains(IntranetMemberSeeder.PasswordKey)));
    }
}
