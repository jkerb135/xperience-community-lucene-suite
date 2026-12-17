using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>One registered condition or action type, as the rule editor offers it.</summary>
/// <param name="Identifier">The identifier stored in rules.</param>
/// <param name="Kind"><c>condition</c> or <c>action</c>.</param>
/// <param name="DisplayName">Name in the editor's admin language.</param>
/// <param name="Description">Explanation in the editor's admin language, or null.</param>
/// <param name="IconName">Admin icon name; a puzzle piece for a type registered without one.</param>
/// <param name="HasProperties">Whether the type has settings to edit.</param>
/// <param name="IsPreset">Whether the type is built in, with its own controls in the editor.</param>
public sealed record RuleTypeItem(string Identifier, string Kind, string DisplayName, string? Description, string IconName, bool HasProperties, bool IsPreset);

/// <summary>Result of the rule edit pages' RuleTypes command.</summary>
/// <param name="Types">Built-in types first, conditions then actions, then developers' types by kind and display name.</param>
public sealed record RuleTypeListResult(IReadOnlyList<RuleTypeItem> Types);

/// <summary>The registered rule types for the rule editor.</summary>
internal static class RuleTypes
{
    /// <summary>The kind name of conditions in commands.</summary>
    internal const string ConditionKind = "condition";

    /// <summary>The kind name of actions in commands.</summary>
    internal const string ActionKind = "action";

    /// <summary>The icon of a type registered without one.</summary>
    internal const string DefaultIcon = "xp-puzzle";

    /// <summary>Every registered type with its texts localized.</summary>
    /// <param name="registry">The registered types.</param>
    /// <returns>Built-in types in their fixed order, then developers' conditions and actions, each sorted by display name.</returns>
    public static RuleTypeListResult List(RuleTypeRegistry registry)
    {
        var items = registry.Registrations.Select(registration => (Registration: registration, Item: Item(registration))).ToList();
        var presets = items.Where(entry => entry.Registration.IsPreset).OrderBy(entry => RulePresets.All.ToList().IndexOf(entry.Registration.Identifier));
        var developers = items.Where(entry => !entry.Registration.IsPreset)
            .OrderBy(entry => entry.Registration.Kind)
            .ThenBy(entry => entry.Item.DisplayName, StringComparer.CurrentCultureIgnoreCase);
        return new RuleTypeListResult([.. presets.Concat(developers).Select(entry => entry.Item)]);
    }

    /// <summary>Finds a registered type by its kind name and identifier.</summary>
    /// <param name="registry">The registered types.</param>
    /// <param name="kind"><c>condition</c> or <c>action</c>, ignoring case.</param>
    /// <param name="identifier">The stored identifier, ignoring case.</param>
    /// <returns>The registration, or null for an unknown kind or identifier.</returns>
    public static RuleTypeRegistration? Find(RuleTypeRegistry registry, string? kind, string? identifier) =>
        string.IsNullOrEmpty(identifier) ? null
        : string.Equals(kind, ConditionKind, StringComparison.OrdinalIgnoreCase) ? registry.Find(RuleTypeKind.Condition, identifier)
        : string.Equals(kind, ActionKind, StringComparison.OrdinalIgnoreCase) ? registry.Find(RuleTypeKind.Action, identifier)
        : null;

    /// <summary>A registered type's name in the editor's admin language.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The localized display name.</returns>
    public static string Name(RuleTypeRegistration registration) => LuceneSuiteAdminResources.Localize(registration.DisplayName);

    /// <summary>A registration as the editor lists it.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The item with localized texts.</returns>
    private static RuleTypeItem Item(RuleTypeRegistration registration) => new(
        registration.Identifier,
        registration.Kind == RuleTypeKind.Condition ? ConditionKind : ActionKind,
        Name(registration),
        registration.Description is { } description ? LuceneSuiteAdminResources.Localize(description) : null,
        string.IsNullOrWhiteSpace(registration.IconName) ? DefaultIcon : registration.IconName,
        registration.PropertiesType is not null,
        registration.IsPreset);
}

