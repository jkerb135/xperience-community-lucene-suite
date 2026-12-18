using System.Globalization;
using System.Text.Json;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>The rule editor form: native fields for the metadata, custom components for conditions and actions.</summary>
[FormCategory(Label = "{$lucenesuite.admin.rules.category.general$}", Order = 1)]
[FormCategory(Label = "{$lucenesuite.admin.rules.field.conditions$}", Order = 10)]
[FormCategory(Label = "{$lucenesuite.admin.rules.category.actions$}", Tooltip = "{$lucenesuite.admin.rules.category.actions.tooltip$}", Order = 20)]
public sealed class RuleEditModel
{
    /// <summary>Display only: the live status shown above the form. Never mapped to or from the stored rule.</summary>
    [RuleStatusComponent(Label = "{$lucenesuite.admin.rules.field.status$}", Order = 0)]
    public string? Status { get; set; }

    /// <summary>Name shown to marketers.</summary>
    [RequiredValidationRule(ErrorMessage = "{$lucenesuite.admin.rules.field.name.required$}")]
    [MaxLengthValidationRule(RuleInfo.DisplayNameMaxLength)]
    [TextInputComponent(Label = "{$lucenesuite.admin.rules.field.name$}", Order = 2)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Optional notes.</summary>
    [TextAreaComponent(Label = "{$lucenesuite.admin.rules.field.description$}", Order = 3)]
    public string? Description { get; set; }

    /// <summary>Whether the rule can fire.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.rules.field.enabled$}", Order = 4)]
    public bool Enabled { get; set; } = true;

    /// <summary>1 runs first.</summary>
    [RequiredValidationRule]
    [MinimumIntegerValueValidationRule(1)]
    [NumberInputComponent(Label = "{$lucenesuite.admin.rules.field.priority$}", ExplanationText = "{$lucenesuite.admin.rules.field.priority.explanation$}", Order = 5)]
    public int Priority { get; set; } = 10;

    /// <summary>Inclusive start; empty is unbounded. In the server's local time, which Kentico's input converts to and from the editor's.</summary>
    [DateTimeInputComponent(Label = "{$lucenesuite.admin.rules.field.validfrom$}", ExplanationText = "{$lucenesuite.admin.rules.field.validfrom.explanation$}", Order = 6)]
    public DateTime? ValidFrom { get; set; }

    /// <summary>Exclusive end; empty is unbounded. In the server's local time, which Kentico's input converts to and from the editor's.</summary>
    [RuleValidityValidationRule]
    [DateTimeInputComponent(Label = "{$lucenesuite.admin.rules.field.validuntil$}", ExplanationText = "{$lucenesuite.admin.rules.field.validuntil.explanation$}", Order = 7)]
    public DateTime? ValidUntil { get; set; }

    /// <summary>
    /// Conditions JSON in the grouped shape (<c>{ "match", "groups": [ { "match", "conditions": [ { "type", "properties" } ] } ] }</c>); the
    /// shape without groups (an array) is read too.
    /// </summary>
    [RuleJsonValidationRule(RuleJsonSection.Conditions)]
    [RuleConditionsComponent(Label = "{$lucenesuite.admin.rules.field.conditions$}", Order = 11)]
    public string Conditions { get; set; } = """{"match":"any","groups":[]}""";

    /// <summary>Actions JSON in the grouped shape (<c>[ { "type", "properties" } ]</c>); the shape without groups (an object) is read too.</summary>
    [RuleJsonValidationRule(RuleJsonSection.Actions)]
    [RuleActionsComponent(Label = "{$lucenesuite.admin.rules.category.actions$}", Order = 21)]
    public string Actions { get; set; } = "[]";

    /// <summary>The stored row's LastModified when the form was loaded; a mismatch at save means someone else changed the rule.</summary>
    [RuleHiddenComponent(Order = 32)]
    public string? LoadedVersion { get; set; }
}

/// <summary>The stored fields of a rule, decoupled from <see cref="RuleInfo"/> (which needs a running Kentico instance).</summary>
internal sealed record StoredRule(
    int RuleId,
    string DisplayName,
    string? Description,
    bool Enabled,
    int Priority,
    DateTime? ValidFromUtc,
    DateTime? ValidUntilUtc,
    string Conditions,
    string Actions,
    DateTime LastModified)
{
    /// <summary>An unsaved rule.</summary>
    public static StoredRule New { get; } = new(0, string.Empty, null, true, 10, null, null, "[]", "{}", default);

    public static StoredRule From(RuleInfo rule) => new(
        rule.RuleID, rule.DisplayName, rule.Description, rule.Enabled, rule.Priority,
        rule.ValidFromUtc, rule.ValidUntilUtc, rule.Conditions, rule.Actions, rule.LastModified);

    public void CopyTo(RuleInfo rule)
    {
        rule.DisplayName = DisplayName;
        rule.Description = Description;
        rule.Enabled = Enabled;
        rule.Priority = Priority;
        rule.ValidFromUtc = ValidFromUtc;
        rule.ValidUntilUtc = ValidUntilUtc;
        rule.Conditions = Conditions;
        rule.Actions = Actions;
    }
}

/// <summary>Maps between <see cref="StoredRule"/> and <see cref="RuleEditModel"/>.</summary>
internal static class RuleEditMapping
{
    // Stored rules are read without their real metadata, so only the JSON decides whether they read.
    private static readonly RuleMetadata Placeholder = new(0, "editor", 1, true, null, null);

    /// <summary>Version token compared at save (round-trip format of LastModified).</summary>
    public static string VersionOf(StoredRule rule) => VersionOf(rule.LastModified);

    /// <inheritdoc cref="VersionOf(StoredRule)"/>
    public static string VersionOf(DateTime lastModified) => lastModified.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>True when the row changed after the form loaded it (or the form carries no version).</summary>
    public static bool IsStale(string? loadedVersion, StoredRule stored) => loadedVersion != VersionOf(stored);

    /// <summary>The form's values for a stored rule: a readable rule in the grouped shape whatever shape it is stored in, an unreadable one as stored.</summary>
    /// <param name="rule">The stored rule.</param>
    /// <param name="serverZone">Time zone of the form's dates; null is this machine's.</param>
    public static RuleEditModel FromRule(StoredRule rule, TimeZoneInfo? serverZone = null)
    {
        var model = new RuleEditModel
        {
            DisplayName = rule.DisplayName,
            Description = rule.Description,
            Enabled = rule.Enabled,
            Priority = rule.Priority,
            ValidFrom = ServerTime.FromUtc(rule.ValidFromUtc, serverZone),
            ValidUntil = ServerTime.FromUtc(rule.ValidUntilUtc, serverZone),
            LoadedVersion = VersionOf(rule),
        };

        if (RuleSerializer.Parse(Placeholder, rule.Conditions, rule.Actions).Definition is not { } definition)
        {
            // Opened as stored, so the editor shows the errors and a save without changes loses nothing.
            model.Conditions = string.IsNullOrWhiteSpace(rule.Conditions) ? "[]" : rule.Conditions;
            model.Actions = string.IsNullOrWhiteSpace(rule.Actions) ? "[]" : rule.Actions;
            return model;
        }

        (model.Conditions, model.Actions) = RuleSerializer.Write(definition);
        return model;
    }

    /// <summary>Validates the whole edited rule against the freshly stored row with the save checks rules saved from code get too.</summary>
    /// <param name="model">The form's values.</param>
    /// <param name="stored">The stored row.</param>
    /// <param name="indexName">The index the rule belongs to.</param>
    /// <param name="contactGroups">Checks that the contact groups the conditions name exist.</param>
    /// <param name="serverZone">Time zone of the form's dates; null is this machine's.</param>
    /// <returns>The definition with its dates in UTC, or every error found.</returns>
    public static RuleParseResult Validate(RuleEditModel model, StoredRule stored, string indexName, ContactGroupNames contactGroups, TimeZoneInfo? serverZone = null)
    {
        var metadata = new RuleMetadata(
            stored.RuleId, indexName, model.Priority, model.Enabled,
            ServerTime.ToUtc(model.ValidFrom, serverZone), ServerTime.ToUtc(model.ValidUntil, serverZone));
        return SuiteRuleService.Check(model.DisplayName, metadata, model.Conditions, model.Actions, contactGroups);
    }

    /// <summary>
    /// Checks the settings of every developer's condition and action of a rule that passed <see cref="Validate"/> with its type's form rules, as
    /// the editor does while editing, so a save cannot store settings the editor refuses. Built-in and unregistered types are not checked.
    /// </summary>
    /// <param name="conditions">The checked conditions JSON; the shape without groups holds no developer's conditions.</param>
    /// <param name="actions">The checked actions JSON; the shape without groups holds no developer's actions.</param>
    /// <param name="registry">The registered types.</param>
    /// <param name="form">Kentico's form engine over a settings class.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>Each failing field's error at its path in the given JSON, such as <c>groups[0].conditions[1].properties.minimumResults</c>; empty when all pass.</returns>
    public static async Task<IReadOnlyList<RuleError>> CheckSettings(string conditions, string actions, RuleTypeRegistry registry, RulePropertiesForm form, CancellationToken cancellationToken)
    {
        var groups = conditions.TrimStart().StartsWith('{') ? JsonSerializer.Deserialize<RuleSerializer.StoredConditions>(conditions, RuleSerializer.Options)?.Groups ?? [] : [];
        var actionList = actions.TrimStart().StartsWith('[') ? JsonSerializer.Deserialize<List<RuleSerializer.StoredEntry?>>(actions, RuleSerializer.Options) ?? [] : [];
        var entries = groups
            .SelectMany((group, g) => (group?.Conditions ?? []).Select((entry, c) => (Kind: RuleTypeKind.Condition, Entry: entry, Path: $"groups[{g}].conditions[{c}]")))
            .Concat(actionList.Select((entry, a) => (Kind: RuleTypeKind.Action, Entry: entry, Path: $"actions[{a}]")));

        var errors = new List<RuleError>();
        foreach (var (kind, entry, path) in entries)
        {
            if (entry?.Type is not { } identifier || registry.Find(kind, identifier) is not { IsPreset: false, PropertiesType: { } type })
            {
                continue;
            }

            try
            {
                foreach (var (field, message) in await form.Check(type, entry.Properties, cancellationToken))
                {
                    errors.Add(new RuleError($"{path}.properties.{JsonNamingPolicy.CamelCase.ConvertName(field)}", message));
                }
            }
            catch (JsonException)
            {
                errors.Add(ValidationTexts.WrongType.At($"{path}.properties"));
            }
        }

        return errors;
    }

    /// <summary>The row's new values: the edited fields, with the validated definition's JSON in the grouped shape.</summary>
    public static StoredRule Apply(RuleEditModel model, RuleDefinition definition, StoredRule stored)
    {
        var (conditions, actions) = RuleSerializer.Write(definition);
        return stored with
        {
            DisplayName = model.DisplayName.Trim(),
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description,
            Enabled = definition.Enabled,
            Priority = definition.Priority,
            ValidFromUtc = definition.ValidFromUtc,
            ValidUntilUtc = definition.ValidUntilUtc,
            Conditions = conditions,
            Actions = actions,
        };
    }
}
