using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>The part of a rule one editor field owns.</summary>
public enum RuleJsonSection
{
    /// <summary>The conditions, grouped.</summary>
    Conditions,

    /// <summary>The actions list of typed entries.</summary>
    Actions,
}

/// <summary>Validates one field's JSON with <see cref="RuleSerializer"/>, so the editor and the engine share one set of rules.</summary>
internal static class RuleSectionValidator
{
    private static readonly RuleMetadata Placeholder = new(0, "validation", 1, true, null, null);

    /// <summary>Errors under the section's own path; paths are as <see cref="RuleSerializer"/> reports them.</summary>
    /// <param name="section">The section the JSON holds.</param>
    /// <param name="json">The section's JSON.</param>
    /// <param name="missingContactGroups">Returns the contact group names that name no contact group; null skips that check.</param>
    /// <returns>The errors; empty when the JSON passes.</returns>
    public static IReadOnlyList<RuleError> Validate(RuleJsonSection section, string? json, Func<IReadOnlyCollection<string>, IReadOnlySet<string>>? missingContactGroups = null)
    {
        switch (section)
        {
            case RuleJsonSection.Conditions:
                // A placeholder action keeps the "no actions" rule from firing for a conditions-only check; grouped conditions report at their
                // own root paths (match, groups), so everything not under actions is the conditions'.
                return [.. RuleSerializer.Parse(Placeholder, json, """{"userData":{}}""", missingContactGroups).Errors.Where(error => !Under(error.Path, "actions"))];

            case RuleJsonSection.Actions:
                // Without conditions a rule is valid, so every error is the actions'.
                return [.. RuleSerializer.Parse(Placeholder, "[]", json).Errors.Where(error => Under(error.Path, "actions"))];

            default:
                throw new ArgumentOutOfRangeException(nameof(section), section, null);
        }
    }

    /// <summary>
    /// The section's errors as a save finds them: the checks of <see cref="Validate"/> including that the contact groups the conditions name
    /// exist, and for a section that passes them, each developer's condition's or action's settings checked with its type's form rules.
    /// </summary>
    /// <param name="section">The section the JSON holds.</param>
    /// <param name="json">The section's JSON.</param>
    /// <param name="services">Resolves the registered rule types, the contact group check and Kentico's form engine.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The errors, each at its path; empty when the JSON passes.</returns>
    public static async Task<IReadOnlyList<RuleError>> ValidateWithSettings(RuleJsonSection section, string? json, IServiceProvider services, CancellationToken cancellationToken)
    {
        var errors = Validate(section, json, names => services.GetRequiredService<ContactGroupNames>().Missing(names));
        if (errors.Count > 0 || string.IsNullOrWhiteSpace(json))
        {
            return errors;
        }

        // The other section's JSON is empty, so only this section's entries are checked.
        var (conditions, actions) = section == RuleJsonSection.Conditions ? (json, "[]") : ("[]", json);
        return await RuleEditMapping.CheckSettings(
            conditions, actions, services.GetRequiredService<RuleTypeRegistry>(), ActivatorUtilities.CreateInstance<RulePropertiesForm>(services), cancellationToken);
    }

    /// <summary>Whether an error path is <paramref name="root"/> or below it.</summary>
    private static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "[", StringComparison.Ordinal) || path.StartsWith(root + ".", StringComparison.Ordinal);
}
