using System.Text.Json;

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

    /// <summary>The conditions of a report segment: rule conditions without the ones that need the searched index.</summary>
    SegmentConditions,
}

/// <summary>Validates one field's JSON with <see cref="RuleSerializer"/>, so the editor and the engine share one set of rules.</summary>
internal static class RuleSectionValidator
{
    private static readonly RuleMetadata Placeholder = new(0, "validation", 1, Publication.Draft);

    /// <summary>Errors under the section's own path; paths are as <see cref="RuleSerializer"/> reports them.</summary>
    /// <param name="section">The section the JSON holds.</param>
    /// <param name="json">The section's JSON.</param>
    /// <param name="names">Returns the check that the contact groups and member roles the conditions name exist; null skips that check.</param>
    /// <returns>The errors; empty when the JSON passes.</returns>
    public static IReadOnlyList<RuleError> Validate(RuleJsonSection section, string? json, Func<RuleNames>? names = null)
    {
        switch (section)
        {
            case RuleJsonSection.Conditions:
                // A placeholder action keeps the "no actions" rule from firing for a conditions-only check; grouped conditions report at their
                // own root paths (match, groups), so everything not under actions is the conditions'.
                return [.. RuleSerializer.Parse(Placeholder, json, """{"userData":{}}""", names).Errors.Where(error => !Under(error.Path, "actions"))];

            case RuleJsonSection.SegmentConditions:
                // Readable conditions only: the index check reads the JSON the rule checks accepted.
                var errors = Validate(RuleJsonSection.Conditions, json, names);
                return errors.Count > 0 ? errors : [.. IndexConditions(json)];

            case RuleJsonSection.Actions:
                // Without conditions a rule is valid, so every error is the actions'.
                return [.. RuleSerializer.Parse(Placeholder, "[]", json).Errors.Where(error => Under(error.Path, "actions"))];

            default:
                throw new ArgumentOutOfRangeException(nameof(section), section, null);
        }
    }

    /// <summary>
    /// The section's errors as a save finds them: the checks of <see cref="Validate"/> including that the contact groups and member roles the conditions name
    /// exist, and for a section that passes them, each developer's condition's or action's settings checked with its type's form rules.
    /// </summary>
    /// <param name="section">The section the JSON holds.</param>
    /// <param name="json">The section's JSON.</param>
    /// <param name="services">Resolves the registered rule types, the name check and Kentico's form engine.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The errors, each at its path; empty when the JSON passes.</returns>
    public static async Task<IReadOnlyList<RuleError>> ValidateWithSettings(RuleJsonSection section, string? json, IServiceProvider services, CancellationToken cancellationToken)
    {
        var errors = Validate(section, json, () => services.GetRequiredService<RuleNames>());
        if (errors.Count > 0 || string.IsNullOrWhiteSpace(json))
        {
            return errors;
        }

        // The other section's JSON is empty, so only this section's entries are checked.
        var (conditions, actions) = section == RuleJsonSection.Actions ? ("[]", json) : (json, "[]");
        return await RuleEditMapping.CheckSettings(
            conditions, actions, services.GetRequiredService<RuleTypeRegistry>(), ActivatorUtilities.CreateInstance<RulePropertiesForm>(services), cancellationToken);
    }

    /// <summary>An error at the type of every condition that needs the searched index (query matches a field value), which segments do not have.</summary>
    /// <param name="json">Conditions that passed the rule checks; only the grouped shape can hold such a condition.</param>
    /// <returns>The errors, such as at <c>groups[0].conditions[1].type</c>.</returns>
    private static IEnumerable<RuleError> IndexConditions(string? json) =>
        json?.TrimStart().StartsWith('{') != true
            ? []
            : (JsonSerializer.Deserialize<RuleSerializer.StoredConditions>(json, RuleSerializer.Options)?.Groups ?? [])
                .SelectMany((group, g) => (group?.Conditions ?? []).Select((entry, c) => (Entry: entry, Path: $"groups[{g}].conditions[{c}].type")))
                .Where(item => string.Equals(item.Entry?.Type, RulePresets.QueryMatchesField, StringComparison.OrdinalIgnoreCase))
                .Select(item => ValidationTexts.NotInSegments.At(item.Path));

    /// <summary>Whether an error path is <paramref name="root"/> or below it.</summary>
    private static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "[", StringComparison.Ordinal) || path.StartsWith(root + ".", StringComparison.Ordinal);
}
