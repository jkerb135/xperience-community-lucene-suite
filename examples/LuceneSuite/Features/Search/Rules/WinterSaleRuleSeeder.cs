using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

/// <summary>
/// Creates the rule "Winter workshop sale: feature Ironbark" through <see cref="ISuiteRuleService"/> on startup when no rule has its GUID, so
/// the store shows a rule made in code with its own condition and action. An existing rule is never changed, so an editor's later edits stay;
/// a deleted one is created again on the next start. Never stops the site from starting: failures are logged.
/// </summary>
/// <param name="rules">Reads and creates the rule.</param>
/// <param name="logger">Logs the creation and failures.</param>
internal sealed class WinterSaleRuleSeeder(ISuiteRuleService rules, ILogger<WinterSaleRuleSeeder> logger) : IHostedService
{
    /// <summary>The rule's fixed GUID, which makes the creation run once.</summary>
    public static readonly Guid RuleGuid = new("5c1d2e4a-7b3f-4e8a-9d06-2f4b8c1a7e53");

    /// <summary>
    /// The rule: during the December-to-February sale, searches containing "chisel" raise Ironbark Tool Co. products. Both conditions sit
    /// in one group that needs all of them.
    /// </summary>
    public static SuiteRule Rule { get; } = new()
    {
        Guid = RuleGuid,
        IndexName = "Heartwood",
        Name = "Winter workshop sale: feature Ironbark",
        Description = "Created in code by the example on startup.",
        Groups =
        [
            new SuiteRuleGroup
            {
                Match = RuleMatch.All,
                Conditions =
                [
                    SuiteRuleCondition.Of<SeasonalSaleCondition, SeasonalSaleProperties>(new() { FromMonth = 12, ToMonth = 2, Label = "Winter workshop sale" }),
                    SuiteRuleCondition.QueryText(RuleAnchoring.Contains, "chisel"),
                ],
            },
        ],
        Actions = [SuiteRuleAction.Of<FeatureBrandAction, FeatureBrandProperties>(new() { Brand = "Ironbark Tool Co.", Strength = 40 })],
    };

    /// <summary>Creates the rule when no rule has its GUID; logs the reasons when it cannot be saved.</summary>
    /// <param name="cancellationToken">Cancels the read and the save.</param>
    /// <returns>A task that completes when the rule exists or the attempt is logged.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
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
