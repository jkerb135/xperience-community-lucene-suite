using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>The rule editor form: native fields for the metadata, custom components for conditions and actions.</summary>
[FormCategory(Label = "{$lucenesuite.admin.rules.category.general$}", Order = 1)]
[FormCategory(Label = "{$lucenesuite.admin.rules.field.conditions$}", Order = 10)]
[FormCategory(Label = "{$lucenesuite.admin.rules.category.actions$}", Tooltip = "{$lucenesuite.admin.rules.category.actions.tooltip$}", Order = 20)]
[FormCategory(Label = "{$lucenesuite.admin.rules.field.userdata$}", Order = 30)]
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

    /// <summary>
    /// Actions JSON in the grouped shape (<c>[ { "type", "properties" } ]</c>). While the current client editor posts the built-in actions in
    /// the fields below, a save takes those from the fields and every other entry from here.
    /// </summary>
    [RuleHiddenComponent(Order = 20)]
    public string Actions { get; set; } = "[]";

    /// <summary>Compatibility field of the current client editor, removed with it: boosts JSON (array).</summary>
    [RuleJsonValidationRule(RuleJsonSection.Boosts)]
    [RuleBoostsComponent(Label = "{$lucenesuite.admin.rules.field.boosts$}", Order = 21)]
    public string Boosts { get; set; } = "[]";

    /// <summary>Compatibility field of the current client editor, removed with it: pins JSON (array of itemGuid and position).</summary>
    [RuleJsonValidationRule(RuleJsonSection.Pins)]
    [RulePinsComponent(Label = "{$lucenesuite.admin.rules.field.pins$}", Order = 22)]
    public string Pins { get; set; } = "[]";

    /// <summary>Compatibility field of the current client editor, removed with it: whether pinned items must still match the applied facets.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.rules.field.pinsrespectfilters$}", Order = 23)]
    public bool PinsRespectFilters { get; set; } = true;

    /// <summary>Compatibility field of the current client editor, removed with it: hides JSON (array of item GUIDs).</summary>
    [RuleJsonValidationRule(RuleJsonSection.Hides)]
    [RuleHidesConflictValidationRule]
    [RuleHidesComponent(Label = "{$lucenesuite.admin.rules.field.hides$}", Order = 24)]
    public string Hides { get; set; } = "[]";

    /// <summary>Compatibility field of the current client editor, removed with it: custom data returned with fired results (JSON object).</summary>
    [RuleJsonValidationRule(RuleJsonSection.UserData)]
    [TextAreaComponent(
        Label = "{$lucenesuite.admin.rules.field.userdata$}",
        ExplanationText = "{$lucenesuite.admin.rules.field.userdata.explanation$}",
        WatermarkText = """{ "banner": "autumn-sale" }""",
        MinRowsNumber = 4,
        Order = 31)]
    public string? UserData { get; set; }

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
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // Stored rules are read without their real metadata, and conditions alone with an action, so only the JSON decides whether they read.
    private static readonly RuleMetadata Placeholder = new(0, "editor", 1, true, null, null);
    private const string PlaceholderActions = """{"userData":{}}""";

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
            FillCompatibilityFields(model, ParseObject(rule.Actions));
            return model;
        }

        (model.Conditions, model.Actions) = RuleSerializer.Write(definition);
        FillCompatibilityFields(model, BuiltInActions(definition.Actions));
        return model;
    }

    /// <summary>
    /// The conditions for the current client editor, which reads only the shape without groups: that shape when it can express them, else
    /// null. Removed with that editor.
    /// </summary>
    /// <param name="conditions">Conditions JSON in either shape.</param>
    /// <returns>The conditions array, or null for conditions that are unreadable or need groups or typed entries.</returns>
    public static string? LegacyConditions(string? conditions) =>
        RuleSerializer.Parse(Placeholder, conditions, PlaceholderActions).Definition is { } definition ? RuleSerializer.WriteLegacy(definition)?.Conditions : null;

    /// <summary>Builds the built-in actions JSON (the shape without groups) from the current client editor's fields; empty lists are omitted.</summary>
    /// <exception cref="JsonException">A field is not valid JSON (the field validation rules reject this first).</exception>
    public static string ActionsJson(RuleEditModel model)
    {
        var actions = new JsonObject();
        AddArray(actions, "pins", model.Pins);
        AddArray(actions, "hides", model.Hides);
        AddArray(actions, "boosts", model.Boosts);
        if (!string.IsNullOrWhiteSpace(model.UserData))
        {
            actions["userData"] = JsonNode.Parse(model.UserData);
        }

        actions["pinsRespectFilters"] = model.PinsRespectFilters;
        return actions.ToJsonString();
    }

    /// <summary>
    /// The actions a save checks and stores, in the grouped shape: the built-in actions of the current client editor's fields, then every entry of
    /// <see cref="RuleEditModel.Actions"/> that is not built in. Each field's JSON was checked by its own validation rule before.
    /// </summary>
    /// <exception cref="JsonException">A field is not valid JSON.</exception>
    public static string MergedActions(RuleEditModel model)
    {
        var built = JsonNode.Parse(ActionsJson(model))!.AsObject();
        var actions = new JsonArray();
        foreach (var pin in Items(built, "pins"))
        {
            // Pins posted without their own setting take the checkbox's.
            if (pin is JsonObject properties && !properties.ContainsKey("respectFilters"))
            {
                properties["respectFilters"] = model.PinsRespectFilters;
            }

            actions.Add(Entry(RulePresets.Pin, pin));
        }

        foreach (var hide in Items(built, "hides"))
        {
            actions.Add(Entry(RulePresets.Hide, new JsonObject { ["itemGuid"] = hide }));
        }

        foreach (var boost in Items(built, "boosts"))
        {
            actions.Add(Entry(RulePresets.Boost, boost));
        }

        if (built["userData"] is { } data)
        {
            actions.Add(Entry(RulePresets.CustomData, new JsonObject { ["data"] = data.DeepClone() }));
        }

        if (!string.IsNullOrWhiteSpace(model.Actions) && JsonNode.Parse(model.Actions) is JsonArray posted)
        {
            foreach (var entry in posted.Where(entry => !(entry?["type"] is JsonValue value && value.TryGetValue<string>(out var type) && IsBuiltInAction(type))))
            {
                actions.Add(entry?.DeepClone());
            }
        }

        return actions.ToJsonString();

        static IEnumerable<JsonNode?> Items(JsonObject actions, string name) => (actions[name] as JsonArray ?? []).Select(item => item?.DeepClone());

        static JsonObject Entry(string type, JsonNode? properties) => new() { ["type"] = type, ["properties"] = properties };

        static bool IsBuiltInAction(string type) =>
            new[] { RulePresets.Pin, RulePresets.Hide, RulePresets.Boost, RulePresets.CustomData }.Contains(type, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Validates the whole edited rule against the freshly stored row with the save checks rules saved from code get too.</summary>
    /// <param name="model">The form's values.</param>
    /// <param name="stored">The stored row.</param>
    /// <param name="indexName">The index the rule belongs to.</param>
    /// <param name="serverZone">Time zone of the form's dates; null is this machine's.</param>
    /// <returns>The definition with its dates in UTC, or every error found.</returns>
    public static RuleParseResult Validate(RuleEditModel model, StoredRule stored, string indexName, TimeZoneInfo? serverZone = null)
    {
        string actions;
        try
        {
            actions = MergedActions(model);
        }
        catch (JsonException exception)
        {
            return new RuleParseResult(null, [new RuleError("actions", exception.Message)]);
        }

        var metadata = new RuleMetadata(
            stored.RuleId, indexName, model.Priority, model.Enabled,
            ServerTime.ToUtc(model.ValidFrom, serverZone), ServerTime.ToUtc(model.ValidUntil, serverZone));
        return SuiteRuleService.Check(model.DisplayName, metadata, model.Conditions, actions);
    }

    /// <summary>
    /// Checks the settings of every developer's condition and action of a rule that passed <see cref="Validate"/> with its type's form rules, as
    /// the editor does while editing, so a save cannot store settings the editor refuses. Built-in and unregistered types are not checked.
    /// </summary>
    /// <param name="conditions">The checked conditions JSON; the shape without groups holds no developer's conditions.</param>
    /// <param name="actions">The checked actions JSON, as <see cref="MergedActions"/> builds it.</param>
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

    /// <summary>
    /// The built-in actions as the current client editor's fields hold them: pins without their own filter setting when all pins agree, so the
    /// checkbox shows and changes it.
    /// </summary>
    /// <param name="actions">The rule's built-in actions.</param>
    /// <returns>The actions object.</returns>
    private static JsonObject BuiltInActions(RuleActions actions)
    {
        var respect = actions.Pins.Select(pin => pin.RespectFilters ?? actions.PinsRespectFilters).Distinct().ToList();
        var shown = respect.Count == 1
            ? actions with { Pins = [.. actions.Pins.Select(pin => pin with { RespectFilters = null })], PinsRespectFilters = respect[0] }
            : actions;
        return JsonSerializer.SerializeToNode(shown, RuleSerializer.Options)!.AsObject();
    }

    /// <summary>Fills the current client editor's action fields from a built-in actions object.</summary>
    /// <param name="model">The form's values.</param>
    /// <param name="actions">The actions object, or null when the stored actions are not one.</param>
    private static void FillCompatibilityFields(RuleEditModel model, JsonObject? actions)
    {
        model.Boosts = actions?["boosts"]?.ToJsonString() ?? "[]";
        model.Pins = actions?["pins"]?.ToJsonString() ?? "[]";
        model.PinsRespectFilters = actions?["pinsRespectFilters"]?.GetValue<bool>() ?? true;
        model.Hides = actions?["hides"]?.ToJsonString() ?? "[]";
        model.UserData = actions?["userData"]?.ToJsonString(Indented);
    }

    private static void AddArray(JsonObject actions, string name, string? json)
    {
        if (!string.IsNullOrWhiteSpace(json) && JsonNode.Parse(json) is var node && node is not JsonArray { Count: 0 })
        {
            actions[name] = node;
        }
    }

    private static JsonObject? ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
