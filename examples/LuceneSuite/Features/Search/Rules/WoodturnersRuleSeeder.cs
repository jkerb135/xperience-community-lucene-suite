using CMS.DataEngine;
using CMS.Membership;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

/// <summary>
/// Creates the member role <c>Woodturners</c> and the rule "Members who turn wood see the turning tools banner" on startup, so the query tester's
/// Assume visitor has a member rule to fire: Heartwood has no member sign-in, so no visitor's search ever matches it. Runs only in the
/// Development environment and while <c>Heartwood:SeedDemoSegments</c> is not false. Writes only what is missing: an existing role or rule is
/// never changed. Never stops the site from starting: failures are logged.
/// </summary>
/// <param name="roles">Reads and creates the member role.</param>
/// <param name="rules">Reads and creates the rule.</param>
/// <param name="environment">Tells whether the site runs in Development.</param>
/// <param name="configuration">Holds the <c>Heartwood:SeedDemoSegments</c> switch.</param>
/// <param name="logger">Logs the creation and failures.</param>
internal sealed class WoodturnersRuleSeeder(
    IInfoProvider<MemberRoleInfo> roles,
    ISuiteRuleService rules,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<WoodturnersRuleSeeder> logger) : IHostedService
{
    /// <summary>The member role's code name.</summary>
    public const string RoleName = "Woodturners";

    /// <summary>The rule's fixed GUID, which makes the creation run once.</summary>
    public static readonly Guid RuleGuid = new("c4e8a2f6-1b5d-4a97-8e3c-7f2d9b6a0e15");

    /// <summary>The rule: every search of a member in the Woodturners role shows the turning tools banner.</summary>
    public static SuiteRule Rule { get; } = new()
    {
        Guid = RuleGuid,
        IndexName = "Heartwood",
        Name = "Members who turn wood see the turning tools banner",
        Description = "Created in code by the example on startup. Try it in the query tester with Assume visitor: Member is in role, Woodturners.",
        Groups = [new SuiteRuleGroup { Match = RuleMatch.All, Conditions = [SuiteRuleCondition.MemberRole(RoleName)] }],
        Actions = [SuiteRuleAction.CustomData(new { Banner = "For woodturners: bowl gouges and spindle tools in the turning shop." })],
    };

    /// <summary>Creates the role and the rule where missing; does nothing outside Development or when switched off.</summary>
    /// <param name="cancellationToken">Cancels the rule's read and save.</param>
    /// <returns>A task that completes when both exist or the attempt is logged.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Heartwood:SeedDemoSegments", true))
        {
            return;
        }

        try
        {
            // The rule's save checks that the role exists, so the role comes first.
            if (roles.Get().WhereEquals(nameof(MemberRoleInfo.MemberRoleName), RoleName).TopN(1).Count == 0)
            {
                roles.Set(new MemberRoleInfo { MemberRoleName = RoleName, MemberRoleDisplayName = "Woodturners", MemberRoleDescription = "Created by the example on startup." });
                logger.LogInformation("Created the member role {RoleName}.", RoleName);
            }

            if (await rules.GetAsync(RuleGuid, cancellationToken) is not null)
            {
                return;
            }

            var result = await rules.CreateAsync(Rule, cancellationToken);
            if (result.Succeeded)
            {
                logger.LogInformation("Created the rule {RuleName}.", Rule.Name);
            }
            else
            {
                logger.LogWarning("Could not create the rule {RuleName}: {Errors}", Rule.Name,
                    string.Join("; ", result.Errors.Select(error => $"{error.Path}: {error.Message}")));
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the rule {RuleName}.", Rule.Name);
        }
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
