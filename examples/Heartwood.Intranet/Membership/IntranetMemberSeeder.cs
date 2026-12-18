using Kentico.Membership;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Heartwood.Intranet.Membership;

/// <summary>
/// Creates the demo member roles <see cref="HRAdmin"/> and <see cref="BillingAdmin"/> and the members <c>hr.admin</c>, <c>billing.admin</c> and
/// <c>staff</c> on startup, so secured intranet pages have members to sign in with. Runs only in the Development environment while
/// <c>Heartwood:SeedIntranetMembers</c> is not false, and only when <c>Heartwood:DemoMemberPassword</c> is set; without the password it logs
/// how to set it and creates nothing. Writes only what is missing: an existing member keeps its password. Never stops the site from starting:
/// failures are logged. Logs never contain the password.
/// </summary>
/// <param name="scopes">Creates the scope the Identity managers live in.</param>
/// <param name="environment">Tells whether the site runs in Development.</param>
/// <param name="configuration">Holds the switch and the demo password.</param>
/// <param name="logger">Logs what was created, a missing password and failures.</param>
public sealed class IntranetMemberSeeder(
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<IntranetMemberSeeder> logger) : IHostedService
{
    /// <summary>Code name of the member role that opens HR pages.</summary>
    public const string HRAdmin = "HRAdmin";

    /// <summary>Code name of the member role that opens billing pages.</summary>
    public const string BillingAdmin = "BillingAdmin";

    /// <summary>Configuration key of the password every demo member gets.</summary>
    public const string PasswordKey = "Heartwood:DemoMemberPassword";

    /// <summary>The demo members by user name, each with its role or none.</summary>
    public static readonly IReadOnlyList<(string UserName, string? Role)> Members =
        [("hr.admin", HRAdmin), ("billing.admin", BillingAdmin), ("staff", null)];

    /// <summary>Creates the missing roles and members and adds each member to its role; does nothing outside Development, when switched off or without a password.</summary>
    /// <param name="cancellationToken">Not used: Identity's managers take none.</param>
    /// <returns>A task that completes when the members exist or the attempt is logged.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Heartwood:SeedIntranetMembers", true))
        {
            return;
        }

        string? password = configuration[PasswordKey];
        if (string.IsNullOrEmpty(password))
        {
            logger.LogWarning("The demo intranet members were not created: {Key} is not set. Set it with dotnet user-secrets set \"{Key}\" <password> " +
                "in examples/Heartwood.Intranet, or the environment variable Heartwood__DemoMemberPassword, and restart.", PasswordKey, PasswordKey);
            return;
        }

        try
        {
            using var scope = scopes.CreateScope();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            foreach (string role in new[] { HRAdmin, BillingAdmin })
            {
                if (await roles.FindByNameAsync(role) is null && Succeeded(await roles.CreateAsync(new ApplicationRole { Name = role, DisplayName = role }), role))
                {
                    logger.LogInformation("Created the member role {Role}.", role);
                }
            }

            foreach (var (userName, role) in Members)
            {
                var user = await users.FindByNameAsync(userName);
                if (user is null)
                {
                    // Enabled is Kentico's confirmed account: the member can sign in at once. The .invalid domain never receives mail.
                    user = new ApplicationUser { UserName = userName, Email = $"{userName}@intranet.invalid", Enabled = true };
                    if (!Succeeded(await users.CreateAsync(user, password), userName))
                    {
                        continue;
                    }

                    logger.LogInformation("Created the member {UserName}.", userName);
                }

                if (role is not null && !await users.IsInRoleAsync(user, role))
                {
                    Succeeded(await users.AddToRoleAsync(user, role), userName);
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the demo intranet members.");
        }
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Returns whether <paramref name="result"/> succeeded; otherwise logs its error codes, which never hold the password, as a warning.</summary>
    /// <param name="result">The Identity operation's result.</param>
    /// <param name="name">The role or member the operation was for.</param>
    private bool Succeeded(IdentityResult result, string name)
    {
        if (!result.Succeeded)
        {
            logger.LogWarning("Could not create or update {Name}: {Errors}", name, string.Join(", ", result.Errors.Select(error => error.Code)));
        }

        return result.Succeeded;
    }
}
