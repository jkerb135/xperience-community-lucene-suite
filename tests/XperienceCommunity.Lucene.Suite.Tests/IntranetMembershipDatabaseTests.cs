using System.Security.Claims;

using CMS.DataEngine;
using CMS.Membership;

using Heartwood.Intranet.Membership;

using Kentico.Membership;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The intranet example's demo members on the disposable database, created by its seeder and signed in through its Identity registration.
/// The demo members are deleted before and after each test (the site's seeder creates them again on its next start); the demo roles are
/// deleted afterwards only when the test created them, because pages may require them.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class IntranetMembershipDatabaseTests
{
    // Bug: a second start duplicates members or fails on existing ones, a member cannot sign in with the configured password, or the signed-in
    // principal's roles differ from the Kentico role code names that Kentico's page check and the Suite's access filter compare.
    [DatabaseFact]
    public async Task Seeder_CreatesTheRolesAndMembersOnce_AndASignedInMemberCarriesItsKenticoRoles()
    {
        await LeaveTestContext();
        string password = $"Aa1!{Guid.NewGuid():N}";
        await using var services = Services();
        var created = MissingRoles();
        DeleteMembers();
        try
        {
            var logger = new RecordingLogger<IntranetMemberSeeder>();
            await Seeder(services, password, logger).StartAsync(default);
            await Seeder(services, password, logger).StartAsync(default);

            Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
            Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains(password));
            Assert.Equal(IntranetMemberSeeder.Members.Count, MemberCount());

            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
            foreach (var (userName, role) in IntranetMemberSeeder.Members)
            {
                var user = await users.FindByNameAsync(userName);
                Assert.NotNull(user);
                Assert.True((await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: false)).Succeeded, userName);

                var principal = await signIn.CreateUserPrincipalAsync(user);
                Assert.Equal(userName, principal.Identity?.Name);
                Assert.Equal(role is null ? [] : [role], principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value));
            }
        }
        finally
        {
            DeleteMembers();
            DeleteRoles(created);
        }
    }

    // Bug: a password Identity rejects leaves a member nobody can sign in as, or the failure is logged with the password in it.
    [DatabaseFact]
    public async Task Seeder_WithAPasswordIdentityRejects_CreatesNoMember_AndNeverLogsThePassword()
    {
        await LeaveTestContext();
        // Four lowercase letters and digits: too short, no capital, no symbol.
        string password = Guid.NewGuid().ToString("N")[..4];
        await using var services = Services();
        var created = MissingRoles();
        DeleteMembers();
        try
        {
            var logger = new RecordingLogger<IntranetMemberSeeder>();
            await Seeder(services, password, logger).StartAsync(default);

            Assert.Equal(0, MemberCount());
            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("PasswordTooShort"));
            Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains(password));
        }
        finally
        {
            DeleteMembers();
            DeleteRoles(created);
        }
    }

    /// <summary>The intranet's Identity registration over the Kentico services of the test host.</summary>
    private static ServiceProvider Services()
    {
        var kentico = KenticoServices.Value;
        var services = new ServiceCollection().AddLogging().AddHttpContextAccessor();
        services.AddSingleton(kentico.GetRequiredService<IMemberInfoProvider>());
        services.AddSingleton(kentico.GetRequiredService<IMemberExternalLoginInfoProvider>());
        services.AddSingleton(kentico.GetRequiredService<IInfoProvider<MemberRoleInfo>>());
        return services.AddIntranetMembership().BuildServiceProvider();
    }

    /// <summary>A seeder running in Development with <paramref name="password"/> as the demo password.</summary>
    private static IntranetMemberSeeder Seeder(ServiceProvider services, string password, ILogger<IntranetMemberSeeder> logger) => new(
        services.GetRequiredService<IServiceScopeFactory>(),
        new HostingEnvironment { EnvironmentName = "Development" },
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [IntranetMemberSeeder.PasswordKey] = password }).Build(),
        logger);

    /// <summary>The demo members' user names.</summary>
    private static string[] UserNames => [.. IntranetMemberSeeder.Members.Select(member => member.UserName)];

    /// <summary>How many of the demo members the database holds.</summary>
    private static int MemberCount() =>
        KenticoServices.Value.GetRequiredService<IInfoProvider<MemberInfo>>().Get().WhereIn(nameof(MemberInfo.MemberName), UserNames).Count;

    /// <summary>Deletes the demo members through Kentico, which removes their role assignments and clears its caches.</summary>
    private static void DeleteMembers()
    {
        var members = KenticoServices.Value.GetRequiredService<IInfoProvider<MemberInfo>>();
        foreach (var member in members.Get().WhereIn(nameof(MemberInfo.MemberName), UserNames).ToList())
        {
            members.Delete(member);
        }
    }

    /// <summary>The demo roles the database does not have yet, which the test may delete afterwards.</summary>
    private static string[] MissingRoles()
    {
        var roles = KenticoServices.Value.GetRequiredService<IInfoProvider<MemberRoleInfo>>();
        return [.. new[] { IntranetMemberSeeder.HRAdmin, IntranetMemberSeeder.BillingAdmin }
            .Where(name => roles.Get().WhereEquals(nameof(MemberRoleInfo.MemberRoleName), name).Count == 0)];
    }

    /// <summary>Deletes the named member roles through Kentico.</summary>
    private static void DeleteRoles(IEnumerable<string> names)
    {
        var roles = KenticoServices.Value.GetRequiredService<IInfoProvider<MemberRoleInfo>>();
        foreach (var role in roles.Get().WhereIn(nameof(MemberRoleInfo.MemberRoleName), names.ToArray()).ToList())
        {
            roles.Delete(role);
        }
    }
}
