using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>The part of a rule one editor field owns.</summary>
public enum RuleJsonSection
{
    /// <summary>The conditions array.</summary>
    Conditions,

    /// <summary>The actions list of typed entries.</summary>
    Actions,

    /// <summary>The boosts array inside actions.</summary>
    Boosts,

    /// <summary>The userData object inside actions.</summary>
    UserData,

    /// <summary>The pins array inside actions.</summary>
    Pins,

    /// <summary>The hides array inside actions.</summary>
    Hides,
}

/// <summary>Validates one field's JSON with <see cref="RuleSerializer"/>, so the editor and the engine share one set of rules.</summary>
internal static class RuleSectionValidator
{
    private static readonly RuleMetadata Placeholder = new(0, "validation", 1, true, null, null);

    /// <summary>Errors under the section's own path; paths are as <see cref="RuleSerializer"/> reports them.</summary>
    public static IReadOnlyList<RuleError> Validate(RuleJsonSection section, string? json)
    {
        switch (section)
        {
            case RuleJsonSection.Conditions:
                // A placeholder action keeps the "no actions" rule from firing for a conditions-only check; grouped conditions report at their
                // own root paths (match, groups), so everything not under actions is the conditions'.
                return [.. RuleSerializer.Parse(Placeholder, json, """{"userData":{}}""").Errors.Where(error => !Under(error.Path, "actions"))];

            case RuleJsonSection.Actions:
                // Without conditions a rule is valid, so every error is the actions'.
                return [.. RuleSerializer.Parse(Placeholder, "[]", json).Errors.Where(error => Under(error.Path, "actions"))];

            case RuleJsonSection.Boosts:
                return ActionArray(json, "boosts", LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.json.boosts"));

            case RuleJsonSection.Pins:
                return ActionArray(json, "pins", LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.json.pins"));

            case RuleJsonSection.Hides:
                return ActionArray(json, "hides", LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.json.hides"));

            case RuleJsonSection.UserData:
                if (string.IsNullOrWhiteSpace(json))
                {
                    return [];
                }

                if (!TryParse(json, out var data))
                {
                    return [new RuleError("actions.userData", LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.json.userdata"))];
                }

                var withData = new JsonObject { ["userData"] = data };
                return Only(RuleSerializer.Parse(Placeholder, "[]", withData.ToJsonString()), "actions.userData");

            default:
                throw new ArgumentOutOfRangeException(nameof(section), section, null);
        }
    }

    /// <summary>
    /// The section's errors as a save finds them: the checks of <see cref="Validate(RuleJsonSection, string?)"/>, and for conditions that pass
    /// them, each developer's condition's or action's settings checked with its type's form rules.
    /// </summary>
    /// <param name="section">The section the JSON holds.</param>
    /// <param name="json">The section's JSON.</param>
    /// <param name="services">Resolves the registered rule types and Kentico's form engine.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The errors, each at its path; empty when the JSON passes.</returns>
    public static async Task<IReadOnlyList<RuleError>> ValidateWithSettings(RuleJsonSection section, string? json, IServiceProvider services, CancellationToken cancellationToken)
    {
        var errors = Validate(section, json);
        if (section is not (RuleJsonSection.Conditions or RuleJsonSection.Actions) || errors.Count > 0 || string.IsNullOrWhiteSpace(json))
        {
            return errors;
        }

        // The other section's JSON is empty, so only this section's entries are checked.
        var (conditions, actions) = section == RuleJsonSection.Conditions ? (json, "[]") : ("[]", json);
        return await RuleEditMapping.CheckSettings(
            conditions, actions, services.GetRequiredService<RuleTypeRegistry>(), ActivatorUtilities.CreateInstance<RulePropertiesForm>(services), cancellationToken);
    }

    /// <summary>Errors of one action list.</summary>
    /// <param name="json">The list's JSON; empty is an empty list.</param>
    /// <param name="name">The list's member under actions, for example <c>boosts</c>.</param>
    /// <param name="invalidMessage">The error when the JSON is not readable.</param>
    /// <returns>Errors under <c>actions.</c> plus the member.</returns>
    private static IReadOnlyList<RuleError> ActionArray(string? json, string name, string invalidMessage)
    {
        if (!TryParse(string.IsNullOrWhiteSpace(json) ? "[]" : json, out var array))
        {
            return [new RuleError("actions." + name, invalidMessage)];
        }

        // Placeholder custom data keeps the "no actions" rule from firing for an empty list.
        var actions = new JsonObject { [name] = array, ["userData"] = new JsonObject() };
        return Only(RuleSerializer.Parse(Placeholder, "[]", actions.ToJsonString()), "actions." + name);
    }

    private static IReadOnlyList<RuleError> Only(RuleParseResult result, string root) => [.. result.Errors.Where(error => Under(error.Path, root))];

    /// <summary>Whether an error path is <paramref name="root"/> or below it.</summary>
    private static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "[", StringComparison.Ordinal) || path.StartsWith(root + ".", StringComparison.Ordinal);

    private static bool TryParse(string json, out JsonNode? node)
    {
        try
        {
            node = JsonNode.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            node = null;
            return false;
        }
    }
}
