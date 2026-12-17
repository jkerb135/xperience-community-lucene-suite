using System.Text.Json;

using Kentico.Xperience.Admin.Base.Forms;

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

    /// <summary>The settings form of one condition or action holding its stored values.</summary>
    /// <param name="registry">The registered types.</param>
    /// <param name="form">Kentico's form engine over the type's settings class.</param>
    /// <param name="arguments">The entry's kind, type and stored settings.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The items, none for a type without settings, or an error for an unknown type or settings that do not fit it.</returns>
    public static async Task<RuleEntryFormResult> Form(RuleTypeRegistry registry, RulePropertiesForm form, RuleEntryFormArguments arguments, CancellationToken cancellationToken)
    {
        if (Find(registry, arguments.Kind, arguments.Type) is not { } registration)
        {
            return new RuleEntryFormResult { Error = UnknownType(arguments.Type) };
        }

        try
        {
            return registration.PropertiesType is { } type ? new RuleEntryFormResult { Items = await form.Items(type, arguments.Stored, cancellationToken) } : new RuleEntryFormResult();
        }
        catch (JsonException)
        {
            return new RuleEntryFormResult { Error = LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.entry.unreadable") };
        }
    }

    /// <summary>Checks edited settings of one condition or action with its type's rules; changes nothing.</summary>
    /// <param name="registry">The registered types.</param>
    /// <param name="form">Kentico's form engine over the type's settings class.</param>
    /// <param name="arguments">The entry's kind, type and field values.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The settings as stored, each failing field's message, or an error for an unknown type; nothing for a type without settings.</returns>
    public static async Task<RuleEntryValidationResult> Validate(RuleTypeRegistry registry, RulePropertiesForm form, RuleEntryValidateArguments arguments, CancellationToken cancellationToken)
    {
        if (Find(registry, arguments.Kind, arguments.Type) is not { } registration)
        {
            return new RuleEntryValidationResult { Error = UnknownType(arguments.Type) };
        }

        if (registration.PropertiesType is not { } type)
        {
            return new RuleEntryValidationResult();
        }

        var bound = await form.Bind(type, arguments.Values ?? [], cancellationToken);
        return new RuleEntryValidationResult { Values = bound.Values, Errors = bound.Errors };
    }

    /// <summary>The error of a type that is not registered.</summary>
    /// <param name="identifier">The stored identifier.</param>
    /// <returns>The message in the editor's admin language.</returns>
    private static string UnknownType(string? identifier) => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.entry.unknowntype", identifier ?? string.Empty);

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

/// <summary>Arguments of the rule edit pages' RuleEntryForm command.</summary>
public sealed class RuleEntryFormArguments
{
    /// <summary><c>condition</c> or <c>action</c>.</summary>
    public string? Kind { get; set; }

    /// <summary>The entry's stored type identifier.</summary>
    public string? Type { get; set; }

    /// <summary>The entry's stored settings; null for the type's defaults.</summary>
    public JsonElement? Stored { get; set; }
}

/// <summary>Result of the RuleEntryForm command: the settings form of one condition or action, or why there is none.</summary>
public sealed class RuleEntryFormResult
{
    /// <summary>The form items holding the stored values, each with any error its stored value has; empty for a type without settings.</summary>
    public ICollection<IFormItemClientProperties> Items { get; init; } = [];

    /// <summary>Why the form could not be loaded, or null; the stored settings are left as they are.</summary>
    public string? Error { get; init; }
}

/// <summary>Arguments of the rule edit pages' RuleEntryValidate command.</summary>
public sealed class RuleEntryValidateArguments
{
    /// <summary><c>condition</c> or <c>action</c>.</summary>
    public string? Kind { get; set; }

    /// <summary>The entry's type identifier.</summary>
    public string? Type { get; set; }

    /// <summary>The edited field values by field name, as the form items name them; a field left out keeps the type's default.</summary>
    public Dictionary<string, JsonElement>? Values { get; set; }
}

/// <summary>Result of the RuleEntryValidate command.</summary>
public sealed class RuleEntryValidationResult
{
    /// <summary>The settings as they are stored when the values pass; null otherwise.</summary>
    public JsonElement? Values { get; init; }

    /// <summary>Each failing field's message by field name; empty when the values pass.</summary>
    public IReadOnlyDictionary<string, string> Errors { get; init; } = new Dictionary<string, string>();

    /// <summary>Why the values could not be checked at all, or null.</summary>
    public string? Error { get; init; }
}
