using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>A validation error at a JSON path such as <c>conditions[2].pattern</c>; two errors are equal when their path and message are.</summary>
/// <param name="Path">Path of the offending value.</param>
/// <param name="Message">What is wrong, in English.</param>
public sealed record RuleError(string Path, string Message)
{
    /// <summary>The code of the failure reason, which the admin words in the editor's language; null for a message that is not one of the known reasons.</summary>
    internal string? Code { get; init; }

    /// <summary>The values <see cref="Message"/> names, in the order the reason's text takes them; empty without values.</summary>
    internal IReadOnlyList<object> Arguments { get; init; } = [];

    /// <summary>Whether another error has the same path and message.</summary>
    /// <param name="other">The other error.</param>
    /// <returns>True when both the path and the message are equal (ordinal).</returns>
    public bool Equals(RuleError? other) => other is not null && Path == other.Path && Message == other.Message;

    /// <summary>A hash of the path and the message.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(Path, Message);
}

/// <summary>Either a definition (no errors) or every error found (no definition).</summary>
/// <param name="Definition">The validated rule, or null when invalid.</param>
/// <param name="Errors">All errors; empty when valid.</param>
internal sealed record RuleParseResult(RuleDefinition? Definition, IReadOnlyList<RuleError> Errors);

/// <summary>Strict parsing, validation and serialization of rule conditions and actions JSON; never throws on bad input.</summary>
internal static partial class RuleSerializer
{
    /// <summary>The JSON options rules are stored with: camel case, unknown members refused; custom settings are read with them too.</summary>
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Settings as one canonical JSON text: object members sorted by name (ordinal), no whitespace; arrays keep their order.</summary>
    /// <param name="properties">The settings; null and JSON null are an empty object, as a type without settings stores either.</param>
    /// <returns>The canonical text, equal for two settings that differ only in member order or whitespace.</returns>
    internal static string Canonical(JsonElement? properties)
    {
        if (properties is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } element)
        {
            return "{}";
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(element, writer);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Writes <paramref name="element"/> with its object members sorted by name, recursively.</summary>
    /// <param name="element">The value to write.</param>
    /// <param name="writer">Receives the value.</param>
    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var member in element.EnumerateObject().OrderBy(member => member.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(member.Name);
                    WriteCanonical(member.Value, writer);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(item, writer);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>
    /// Parses and validates a stored or edited rule. Conditions are either an object with groups or an array of which any must match; actions are
    /// either an array of typed entries or an object of pins, hides, boosts and user data. Null or blank JSON is no conditions / no actions.
    /// </summary>
    /// <param name="metadata">The stored fields outside the JSON.</param>
    /// <param name="conditionsJson">The conditions JSON.</param>
    /// <param name="actionsJson">The actions JSON.</param>
    /// <param name="names">
    /// Returns the check of the contact group and member role names the conditions use, called only when they name any; null skips the check.
    /// Saves pass it; reading a stored rule does not, so a contact group or member role deleted later leaves the rule readable (it never
    /// matches that name).
    /// </param>
    /// <returns>The definition, or every error found; never throws on bad input.</returns>
    public static RuleParseResult Parse(RuleMetadata metadata, string? conditionsJson, string? actionsJson, Func<RuleNames>? names = null)
    {
        var errors = new List<RuleError>();
        var (validFrom, validUntil) = ValidateMetadata(metadata, errors);
        var named = new List<NamedList>();
        var (match, groups) = StartsWith(conditionsJson, '{') ? ParseGroups(conditionsJson!, errors, named) : ParseConditionList(conditionsJson, errors, named);
        if (names is not null && named.Count > 0)
        {
            var check = names();
            foreach (var kind in named.Select(list => list.Kind).Distinct())
            {
                var lists = named.Where(list => list.Kind == kind).ToList();
                IReadOnlyCollection<string> distinct = [.. lists.SelectMany(list => list.Names).Distinct(StringComparer.Ordinal)];
                var missing = kind == NameKind.MemberRole ? check.MissingMemberRoles(distinct) : check.MissingContactGroups(distinct);
                var unknown = kind == NameKind.MemberRole ? ValidationTexts.UnknownMemberRole : ValidationTexts.UnknownContactGroup;
                foreach (var list in lists)
                {
                    errors.AddRange(list.Names.Select((name, j) => (name, j)).Where(entry => missing.Contains(entry.name))
                        .Select(entry => unknown.At($"{list.Path}[{entry.j}]", entry.name)));
                }
            }
        }

        var (actions, typedActions) = StartsWith(actionsJson, '[') ? ParseActionList(actionsJson!, errors) : ParseActionObject(actionsJson, errors);

        if (errors.Count > 0 || groups is null || actions is null)
        {
            return new RuleParseResult(null, errors);
        }

        var definition = new RuleDefinition(
            metadata.Id,
            metadata.IndexName,
            metadata.Priority,
            metadata.Enabled,
            validFrom,
            validUntil,
            match,
            groups,
            actions,
            typedActions);
        return new RuleParseResult(definition, []);
    }

    /// <summary>
    /// Writes a rule in the grouped shape: conditions as <c>{ "match", "groups": [ { "match", "conditions": [ { "type", "properties" } ] } ] }</c>
    /// and actions as <c>[ { "type", "properties" } ]</c>. Built-in conditions and actions are written as their preset types; typed entries
    /// are written as stored.
    /// </summary>
    /// <param name="definition">The rule.</param>
    /// <returns>The conditions and actions JSON, which <see cref="Parse"/> reads back to the same rule.</returns>
    /// <exception cref="ArgumentException">When a group matched with Any holds a built-in condition of more than one part, which the shape cannot express.</exception>
    public static (string Conditions, string Actions) Write(RuleDefinition definition)
    {
        var actions = definition.Actions;
        List<StoredEntry?> entries =
        [
            .. actions.Pins.Select(pin => Entry(RulePresets.Pin,
                new PinActionProperties { ItemGuid = pin.ItemGuid, Position = pin.Position, RespectFilters = pin.RespectFilters ?? actions.PinsRespectFilters })),
            .. actions.Hides.Select(item => Entry(RulePresets.Hide, new HideActionProperties { ItemGuid = item })),
            .. actions.Boosts.Select(boost => Entry(RulePresets.Boost, new BoostActionProperties { Field = boost.Field, Value = boost.Value, Strength = boost.Strength })),
            .. actions.UserData is { } data ? [Entry(RulePresets.CustomData, new CustomDataActionProperties { Data = data })] : Array.Empty<StoredEntry>(),
            .. definition.TypedActions.Select(Entry),
        ];

        var groups = definition.Groups.Select(group =>
            new StoredGroup(group.Match, [.. group.Conditions.SelectMany(condition => Entries(condition, group.Match)), .. group.Typed.Select(Entry)]));
        return (JsonSerializer.Serialize(new StoredConditions(definition.Match, [.. groups]), Options), JsonSerializer.Serialize(entries, Options));
    }

    /// <summary>Trims, collapses whitespace and lower-cases invariantly; no PII placeholders, unlike the analytics scrubber.</summary>
    internal static string NormalizeText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? string.Empty : Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    /// <summary>The preset entries of a built-in condition: one per part, all of which must match.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="match">How its group combines conditions.</param>
    /// <exception cref="ArgumentException">When the condition has more than one part and <paramref name="match"/> is Any.</exception>
    private static List<StoredEntry> Entries(RuleQueryCondition condition, RuleMatch match)
    {
        var entries = new List<StoredEntry>();
        if (condition.Anchoring is not null || condition.Pattern is not null)
        {
            entries.Add(Entry(RulePresets.QueryText, new QueryTextConditionProperties { Anchoring = condition.Anchoring, Pattern = condition.Pattern }));
        }

        entries.AddRange(condition.Facets.Select(facet => Entry(RulePresets.Facet, new FacetConditionProperties { Dimension = facet.Dimension, Value = facet.Value })));
        if (condition.ContactGroups is { } contactGroups)
        {
            entries.Add(Entry(RulePresets.ContactGroup, new ContactGroupConditionProperties { ContactGroups = contactGroups }));
        }

        if (condition.Member is { Roles: { } roles })
        {
            entries.Add(Entry(RulePresets.MemberRole, new MemberRoleConditionProperties { MemberRoles = roles }));
        }
        else if (condition.Member is not null)
        {
            entries.Add(new StoredEntry(RulePresets.SignedInMember, null));
        }

        // A condition that asks for nothing matches every search, as a query text condition without a pattern does.
        if (entries.Count == 0)
        {
            entries.Add(Entry(RulePresets.QueryText, new QueryTextConditionProperties()));
        }

        if (entries.Count > 1 && match == RuleMatch.Any)
        {
            throw new ArgumentException("A group matched with Any cannot hold a condition of more than one part.", nameof(condition));
        }

        return entries;
    }

    /// <summary>A stored entry of a built-in type with its settings.</summary>
    private static StoredEntry Entry<T>(string type, T properties) => new(type, JsonSerializer.SerializeToElement(properties, Options));

    /// <summary>A stored entry of a typed condition or action, as it was stored.</summary>
    private static StoredEntry Entry(RuleTypedEntry typed) => new(typed.Type, typed.Properties);

    /// <summary>Whether the JSON's first non-whitespace character is <paramref name="first"/>.</summary>
    private static bool StartsWith(string? json, char first) => json?.TrimStart() is [var c, ..] && c == first;

    /// <summary>Deserializes a document; on failure adds an error under <paramref name="root"/> and returns null.</summary>
    /// <param name="json">The JSON; null or blank is <paramref name="empty"/>.</param>
    /// <param name="empty">The JSON of an empty document: <c>[]</c> or <c>{}</c>.</param>
    /// <param name="root">Path of the whole document.</param>
    /// <param name="errors">Receives the error.</param>
    /// <param name="memberRoot">Path members are reported under; null is <paramref name="root"/>.</param>
    private static T? Deserialize<T>(string? json, string empty, string root, List<RuleError> errors, string? memberRoot = null)
        where T : class
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(string.IsNullOrWhiteSpace(json) ? empty : json, Options);
            if (value is null)
            {
                errors.Add(empty == "[]" ? ValidationTexts.MustBeArray.At(root) : ValidationTexts.MustBeObject.At(root));
            }

            return value;
        }
        catch (JsonException exception)
        {
            // Syntax errors carry the reader's exception as inner and belong to the whole document; member errors keep their path.
            if (exception.InnerException is JsonException)
            {
                errors.Add(new RuleError(root, exception.Message));
                return null;
            }

            errors.Add(TypeError(MapPath(memberRoot ?? root, exception.Path)));
            return null;
        }
    }

    /// <summary>Deserializes a built-in type's settings; on failure adds an error under <paramref name="path"/> and returns null.</summary>
    /// <typeparam name="T">The settings class.</typeparam>
    /// <param name="properties">The stored settings; null is all defaults.</param>
    /// <param name="path">Path of the settings object.</param>
    /// <param name="errors">Receives the error.</param>
    private static T? Properties<T>(JsonElement? properties, string path, List<RuleError> errors)
        where T : class, new()
    {
        try
        {
            return properties?.Deserialize<T>(Options) ?? new T();
        }
        catch (JsonException exception)
        {
            errors.Add(TypeError(MapPath(path, exception.Path)));
            return null;
        }
    }

    // The serializer's own message names CLR types and byte offsets, so a wrongly typed member gets the field's validation message.
    private static RuleError TypeError(string path) =>
        path.EndsWith(".position", StringComparison.Ordinal) ? ValidationTexts.OneTo.At(path, RuleLimits.MaxPosition)
        : path.EndsWith(".strength", StringComparison.Ordinal) ? ValidationTexts.Strength.At(path, RuleLimits.MaxStrength)
        : path.EndsWith("match", StringComparison.Ordinal) ? ValidationTexts.Match.At(path)
        : ValidationTexts.WrongType.At(path);

    // "$[0].pattern" → "conditions[0].pattern"; "$.pins[1]" → "actions.pins[1]"; under the empty root "$.groups[0]" → "groups[0]".
    private static string MapPath(string root, string? path) =>
        string.IsNullOrEmpty(path) || path == "$" ? root : (root + path[1..]).TrimStart('.');

    private static (DateTime? From, DateTime? Until) ValidateMetadata(RuleMetadata metadata, List<RuleError> errors)
    {
        if (string.IsNullOrWhiteSpace(metadata.IndexName) || metadata.IndexName.Length > RuleLimits.IndexNameLength)
        {
            errors.Add(ValidationTexts.RequiredMaxLength.At("metadata.indexName", RuleLimits.IndexNameLength));
        }

        if (metadata.Priority < 1)
        {
            errors.Add(ValidationTexts.PriorityMin.At("metadata.priority"));
        }

        var from = AsUtc(metadata.ValidFromUtc, "metadata.validFromUtc", errors);
        var until = AsUtc(metadata.ValidUntilUtc, "metadata.validUntilUtc", errors);
        if (from >= until)
        {
            errors.Add(ValidationTexts.ValidUntilAfterFrom.At("metadata.validUntilUtc"));
        }

        return (from, until);
    }

    private static DateTime? AsUtc(DateTime? value, string path, List<RuleError> errors)
    {
        if (value is not { } date)
        {
            return null;
        }

        if (date.Kind == DateTimeKind.Local)
        {
            errors.Add(ValidationTexts.NotUtc.At(path));
            return null;
        }

        return DateTime.SpecifyKind(date, DateTimeKind.Utc);
    }

    /// <summary>Parses conditions stored as an array of which any must match: each becomes a group of its own, combined with Any.</summary>
    private static (RuleMatch Match, List<RuleGroup>? Groups) ParseConditionList(string? json, List<RuleError> errors, List<NamedList> named)
    {
        var conditions = Deserialize<List<RuleQueryCondition?>>(json, "[]", "conditions", errors);
        if (conditions is null)
        {
            return (RuleMatch.Any, null);
        }

        if (conditions.Count > RuleLimits.Conditions)
        {
            errors.Add(ValidationTexts.TooManyConditions.At("conditions", RuleLimits.Conditions));
        }

        var groups = new List<RuleGroup>(conditions.Count);
        for (int i = 0; i < conditions.Count; i++)
        {
            string path = $"conditions[{i}]";
            if (conditions[i] is not { } condition)
            {
                errors.Add(ValidationTexts.MustBeObject.At(path));
                continue;
            }

            string? pattern = CheckPattern(condition.Anchoring, condition.Pattern, path, errors);

            var facets = condition.Facets ?? [];
            if (facets.Count > RuleLimits.Facets)
            {
                errors.Add(ValidationTexts.TooManyFacets.At($"{path}.facets", RuleLimits.Facets));
            }

            for (int j = 0; j < facets.Count; j++)
            {
                CheckFacet(facets[j], $"{path}.facets[{j}]", errors);
            }

            // In this shape an absent or empty "contexts" asks nothing of the visitor; any names are contact group code names.
            var contactGroups = condition.ContactGroups is { Count: > 0 } listed ? listed : null;
            if (contactGroups is not null)
            {
                CheckNames(contactGroups, NameKind.ContactGroup, $"{path}.contexts", errors, named);
            }

            groups.Add(new RuleGroup(RuleMatch.All, [new RuleQueryCondition(condition.Anchoring, pattern, facets, contactGroups)], []));
        }

        return (RuleMatch.Any, groups);
    }

    /// <summary>Parses conditions stored as an object with groups; built-in types become conditions, any other type is kept as stored.</summary>
    private static (RuleMatch Match, List<RuleGroup>? Groups) ParseGroups(string json, List<RuleError> errors, List<NamedList> named)
    {
        var stored = Deserialize<StoredConditions>(json, "{}", "conditions", errors, memberRoot: string.Empty);
        if (stored is null)
        {
            return (RuleMatch.Any, null);
        }

        var storedGroups = stored.Groups ?? [];
        if (storedGroups.Count > RuleLimits.Groups)
        {
            errors.Add(ValidationTexts.TooManyGroups.At("groups", RuleLimits.Groups));
        }

        var groups = new List<RuleGroup>(storedGroups.Count);
        for (int g = 0; g < storedGroups.Count; g++)
        {
            if (storedGroups[g] is not { } group)
            {
                errors.Add(ValidationTexts.MustBeObject.At($"groups[{g}]"));
                continue;
            }

            var entries = group.Conditions ?? [];
            if (entries.Count > RuleLimits.Conditions)
            {
                errors.Add(ValidationTexts.TooManyConditions.At($"groups[{g}].conditions", RuleLimits.Conditions));
            }

            var conditions = new List<RuleQueryCondition>();
            var typed = new List<RuleTypedEntry>();
            for (int c = 0; c < entries.Count; c++)
            {
                string path = $"groups[{g}].conditions[{c}]";
                if (CheckEntry(entries[c], path, errors) is not { } type)
                {
                    continue;
                }

                string properties = path + ".properties";
                var element = entries[c]!.Properties;
                if (Is(type, RulePresets.QueryText))
                {
                    if (Properties<QueryTextConditionProperties>(element, properties, errors) is { } text)
                    {
                        conditions.Add(new RuleQueryCondition(text.Anchoring, CheckPattern(text.Anchoring, text.Pattern, properties, errors), [], null));
                    }
                }
                else if (Is(type, RulePresets.Facet))
                {
                    if (Properties<FacetConditionProperties>(element, properties, errors) is { } facet)
                    {
                        var pair = new RuleFacet(facet.Dimension, facet.Value);
                        CheckFacet(pair, properties, errors);
                        conditions.Add(new RuleQueryCondition(null, null, [pair], null));
                    }
                }
                else if (Is(type, RulePresets.ContactGroup))
                {
                    if (Properties<ContactGroupConditionProperties>(element, properties, errors) is { } visitor)
                    {
                        var contactGroups = visitor.ContactGroups ?? [];
                        CheckNames(contactGroups, NameKind.ContactGroup, $"{properties}.contactGroups", errors, named);
                        conditions.Add(new RuleQueryCondition(null, null, [], contactGroups));
                    }
                }
                else if (Is(type, RulePresets.SignedInMember))
                {
                    // The condition has no settings; any stored with it are dropped.
                    conditions.Add(new RuleQueryCondition(null, null, [], null) { Member = new RuleMember(null) });
                }
                else if (Is(type, RulePresets.MemberRole))
                {
                    if (Properties<MemberRoleConditionProperties>(element, properties, errors) is { } member)
                    {
                        var roles = member.MemberRoles ?? [];
                        CheckNames(roles, NameKind.MemberRole, $"{properties}.memberRoles", errors, named);
                        conditions.Add(new RuleQueryCondition(null, null, [], null) { Member = new RuleMember(roles) });
                    }
                }
                else if (Is(type, RulePresets.QueryMatchesField))
                {
                    // Kept like a typed condition with its checked settings: it needs the searched index, so the search decides it, not the engine.
                    if (Properties<QueryMatchesFieldConditionProperties>(element, properties, errors) is { } field
                        && CheckText(field.Field, RuleLimits.BoostFieldLength, $"{properties}.field", errors))
                    {
                        typed.Add(new RuleTypedEntry(RulePresets.QueryMatchesField, JsonSerializer.SerializeToElement(field, Options)));
                    }
                }
                else
                {
                    typed.Add(new RuleTypedEntry(type, element?.Clone()));
                }
            }

            groups.Add(new RuleGroup(group.Match, conditions, typed));
        }

        return (stored.Match, groups);
    }

    /// <summary>Parses actions stored as an object of pins, hides, boosts and user data.</summary>
    private static (RuleActions? Actions, List<RuleTypedEntry> Typed) ParseActionObject(string? json, List<RuleError> errors)
    {
        var actions = Deserialize<RuleActions>(json, "{}", "actions", errors);
        if (actions is null)
        {
            return (null, []);
        }

        var items = new ActionItems(
            "actions.pins",
            "actions.hides",
            "actions.boosts",
            [.. (actions.Pins ?? []).Select((pin, i) => (pin, $"actions.pins[{i}]"))],
            [.. (actions.Hides ?? []).Select((item, i) => (item, $"actions.hides[{i}]"))],
            [.. (actions.Boosts ?? []).Select((boost, i) => (boost, $"actions.boosts[{i}]"))],
            actions.UserData is { } data ? [(data, "actions.userData")] : []);
        return (CheckActions(items, actions.PinsRespectFilters, hasTyped: false, errors), []);
    }

    /// <summary>Parses actions stored as an array of typed entries; built-in types become actions, any other type is kept as stored.</summary>
    private static (RuleActions? Actions, List<RuleTypedEntry> Typed) ParseActionList(string json, List<RuleError> errors)
    {
        var entries = Deserialize<List<StoredEntry?>>(json, "[]", "actions", errors);
        if (entries is null)
        {
            return (null, []);
        }

        var items = new ActionItems("actions", "actions", "actions", [], [], [], []);
        var typed = new List<RuleTypedEntry>();
        for (int i = 0; i < entries.Count; i++)
        {
            string path = $"actions[{i}]";
            if (CheckEntry(entries[i], path, errors) is not { } type)
            {
                continue;
            }

            string properties = path + ".properties";
            var element = entries[i]!.Properties;
            if (Is(type, RulePresets.Pin))
            {
                if (Properties<PinActionProperties>(element, properties, errors) is { } pin)
                {
                    items.Pins.Add((new RulePin(pin.ItemGuid, pin.Position, pin.RespectFilters), properties));
                }
            }
            else if (Is(type, RulePresets.Hide))
            {
                if (Properties<HideActionProperties>(element, properties, errors) is { } hide)
                {
                    items.Hides.Add((hide.ItemGuid, $"{properties}.itemGuid"));
                }
            }
            else if (Is(type, RulePresets.Boost))
            {
                if (Properties<BoostActionProperties>(element, properties, errors) is { } boost)
                {
                    items.Boosts.Add((new RuleBoost(boost.Field, boost.Value, boost.Strength), properties));
                }
            }
            else if (Is(type, RulePresets.CustomData))
            {
                if (Properties<CustomDataActionProperties>(element, properties, errors) is { } data)
                {
                    items.Data.Add((data.Data, $"{properties}.data"));
                }
            }
            else
            {
                typed.Add(new RuleTypedEntry(type, element?.Clone()));
            }
        }

        if (typed.Count > RuleLimits.TypedActions)
        {
            errors.Add(ValidationTexts.TooManyTypedActions.At("actions", RuleLimits.TypedActions));
        }

        return (CheckActions(items, pinsRespectFilters: true, hasTyped: typed.Count > 0, errors), typed);
    }

    /// <summary>Checks a stored condition or action entry's type, and that its settings are an object within the size cap.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="path">Path of the entry.</param>
    /// <param name="errors">Receives the errors.</param>
    /// <returns>The type, or null when the entry is not usable.</returns>
    private static string? CheckEntry(StoredEntry? entry, string path, List<RuleError> errors)
    {
        if (entry is null)
        {
            errors.Add(ValidationTexts.MustBeObject.At(path));
            return null;
        }

        bool typeOk = CheckText(entry.Type, RuleLimits.ValueLength, $"{path}.type", errors);
        if (entry.Properties is { ValueKind: not JsonValueKind.Object })
        {
            errors.Add(ValidationTexts.MustBeObject.At($"{path}.properties"));
            return null;
        }

        // Every type's settings are capped, registered or not: an unregistered type's settings are stored as given.
        if (entry.Properties is { } properties && JsonSerializer.SerializeToUtf8Bytes(properties).Length > RuleLimits.PropertiesBytes)
        {
            errors.Add(ValidationTexts.PropertiesTooLarge.At($"{path}.properties", RuleLimits.PropertiesBytes));
            return null;
        }

        return typeOk ? entry.Type : null;
    }

    /// <summary>Whether a stored type is the built-in identifier, ignoring case as the registry does.</summary>
    private static bool Is(string type, string identifier) => string.Equals(type, identifier, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks a pattern and its anchoring under <paramref name="path"/>.</summary>
    /// <returns>The normalized pattern, or null when none is set.</returns>
    private static string? CheckPattern(RuleAnchoring? anchoring, string? rawPattern, string path, List<RuleError> errors)
    {
        string? pattern = rawPattern is null ? null : NormalizeText(rawPattern);
        if (pattern is null && anchoring is not null)
        {
            errors.Add(ValidationTexts.PatternRequired.At($"{path}.pattern"));
        }
        else if (pattern is not null && anchoring is null)
        {
            errors.Add(ValidationTexts.AnchoringRequired.At($"{path}.anchoring"));
        }
        else if (pattern == string.Empty && anchoring != RuleAnchoring.Is)
        {
            errors.Add(ValidationTexts.EmptyPattern.At($"{path}.pattern"));
        }
        else if (pattern?.Length > RuleLimits.PatternLength)
        {
            errors.Add(ValidationTexts.PatternTooLong.At($"{path}.pattern", RuleLimits.PatternLength));
        }

        return pattern;
    }

    /// <summary>Checks a facet pair whose dimension and value are under <paramref name="path"/>.</summary>
    private static void CheckFacet(RuleFacet? facet, string path, List<RuleError> errors)
    {
        if (facet is null)
        {
            errors.Add(ValidationTexts.MustBeObject.At(path));
            return;
        }

        CheckText(facet.Dimension, RuleLimits.ValueLength, $"{path}.dimension", errors);
        CheckText(facet.Value, RuleLimits.ValueLength, $"{path}.value", errors);
    }

    /// <summary>
    /// Checks a contact group or member role list at <paramref name="path"/>: 1 to 20 code names; a well-formed list is added to
    /// <paramref name="named"/>.
    /// </summary>
    /// <param name="list">The code names.</param>
    /// <param name="kind">What the names name.</param>
    /// <param name="path">Path of the list.</param>
    /// <param name="errors">Receives the errors.</param>
    /// <param name="named">Receives the list with its path, for the existence check of a save.</param>
    private static void CheckNames(IReadOnlyList<string> list, NameKind kind, string path, List<RuleError> errors, List<NamedList> named)
    {
        bool roles = kind == NameKind.MemberRole;
        if (list.Count == 0)
        {
            errors.Add((roles ? ValidationTexts.NoMemberRoles : ValidationTexts.NoContactGroups).At(path));
        }

        int limit = roles ? RuleLimits.MemberRoles : RuleLimits.ContactGroups;
        if (list.Count > limit)
        {
            errors.Add((roles ? ValidationTexts.TooManyMemberRoles : ValidationTexts.TooManyContactGroups).At(path, limit));
        }

        bool wellFormed = true;
        for (int j = 0; j < list.Count; j++)
        {
            if (list[j] is null || !CodeName().IsMatch(list[j]))
            {
                errors.Add(ValidationTexts.CodeName.At($"{path}[{j}]"));
                wellFormed = false;
            }
        }

        if (wellFormed)
        {
            named.Add(new NamedList(path, list, kind));
        }
    }

    /// <summary>Checks the built-in actions of a rule, each at its own path, and returns them.</summary>
    /// <param name="items">The actions and where the too-many errors go.</param>
    /// <param name="pinsRespectFilters">Whether pins without their own setting respect the applied facets.</param>
    /// <param name="hasTyped">Whether the rule also has typed actions, which count as actions.</param>
    /// <param name="errors">Receives the errors.</param>
    private static RuleActions CheckActions(ActionItems items, bool pinsRespectFilters, bool hasTyped, List<RuleError> errors)
    {
        if (items.Pins.Count == 0 && items.Hides.Count == 0 && items.Boosts.Count == 0 && items.Data.Count == 0 && !hasTyped)
        {
            errors.Add(ValidationTexts.NoActions.At("actions"));
        }

        if (items.Pins.Count > RuleLimits.Pins)
        {
            errors.Add(ValidationTexts.TooManyPins.At(items.PinsPath, RuleLimits.Pins));
        }

        var pinnedItems = new HashSet<Guid>();
        var positions = new HashSet<int>();
        foreach (var (item, path) in items.Pins)
        {
            if (item is not { } pin)
            {
                errors.Add(ValidationTexts.MustBeObject.At(path));
                continue;
            }

            if (pin.ItemGuid == Guid.Empty)
            {
                errors.Add(ValidationTexts.Required.At($"{path}.itemGuid"));
            }
            else if (!pinnedItems.Add(pin.ItemGuid))
            {
                errors.Add(ValidationTexts.AlreadyPinned.At($"{path}.itemGuid"));
            }

            if (pin.Position is < 1 or > RuleLimits.MaxPosition)
            {
                errors.Add(ValidationTexts.OneTo.At($"{path}.position", RuleLimits.MaxPosition));
            }
            else if (!positions.Add(pin.Position))
            {
                errors.Add(ValidationTexts.PositionUsed.At($"{path}.position"));
            }
        }

        if (items.Hides.Count > RuleLimits.Hides)
        {
            errors.Add(ValidationTexts.TooManyHides.At(items.HidesPath, RuleLimits.Hides));
        }

        var hidden = new HashSet<Guid>();
        foreach (var (item, path) in items.Hides)
        {
            if (item == Guid.Empty)
            {
                errors.Add(ValidationTexts.Required.At(path));
            }
            else if (!hidden.Add(item))
            {
                errors.Add(ValidationTexts.AlreadyHidden.At(path));
            }
            else if (pinnedItems.Contains(item))
            {
                errors.Add(ValidationTexts.HiddenAndPinned.At(path));
            }
        }

        if (items.Boosts.Count > RuleLimits.Boosts)
        {
            errors.Add(ValidationTexts.TooManyBoosts.At(items.BoostsPath, RuleLimits.Boosts));
        }

        var boosted = new HashSet<(string, string)>();
        foreach (var (item, path) in items.Boosts)
        {
            if (item is not { } boost)
            {
                errors.Add(ValidationTexts.MustBeObject.At(path));
                continue;
            }

            bool fieldOk = CheckText(boost.Field, RuleLimits.BoostFieldLength, $"{path}.field", errors);
            bool valueOk = CheckText(boost.Value, RuleLimits.ValueLength, $"{path}.value", errors);
            if (boost.Strength == 0 || Math.Abs(boost.Strength) > RuleLimits.MaxStrength)
            {
                errors.Add(ValidationTexts.Strength.At($"{path}.strength", RuleLimits.MaxStrength));
            }

            if (fieldOk && valueOk && !boosted.Add((boost.Field, boost.Value)))
            {
                errors.Add(ValidationTexts.AlreadyBoosted.At(path));
            }
        }

        JsonElement? userData = null;
        for (int i = 0; i < items.Data.Count; i++)
        {
            var (data, path) = items.Data[i];
            if (i > 0)
            {
                errors.Add(ValidationTexts.UserDataOnce.At(path));
            }
            else if (data is not { ValueKind: JsonValueKind.Object } value)
            {
                errors.Add(ValidationTexts.UserDataObject.At(path));
            }
            else if (JsonSerializer.SerializeToUtf8Bytes(value).Length > RuleLimits.UserDataBytes)
            {
                errors.Add(ValidationTexts.UserDataTooLarge.At(path, RuleLimits.UserDataBytes));
            }
            else
            {
                userData = value.Clone();
            }
        }

        return new RuleActions(
            [.. items.Pins.Select(pin => pin.Pin).OfType<RulePin>()],
            [.. items.Hides.Select(hide => hide.Item)],
            [.. items.Boosts.Select(boost => boost.Boost).OfType<RuleBoost>()],
            userData,
            pinsRespectFilters);
    }

    private static bool CheckText(string? value, int maxLength, string path, List<RuleError> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
        {
            errors.Add(ValidationTexts.RequiredMaxLength.At(path, maxLength));
            return false;
        }

        return true;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Whitespace();

    // Kentico's code name characters, up to the length of a contact group's code name.
    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,200}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex CodeName();

    /// <summary>What the names of a <see cref="NamedList"/> name.</summary>
    private enum NameKind
    {
        /// <summary>Contact group code names.</summary>
        ContactGroup,

        /// <summary>Member role code names.</summary>
        MemberRole,
    }

    /// <summary>A well-formed list of contact group or member role names in the conditions, for the existence check of a save.</summary>
    /// <param name="Path">Path of the list.</param>
    /// <param name="Names">The names.</param>
    /// <param name="Kind">What they name.</param>
    private sealed record NamedList(string Path, IReadOnlyList<string> Names, NameKind Kind);

    /// <summary>Conditions as stored with groups.</summary>
    /// <param name="Match">Whether any or all groups must match; absent is any.</param>
    /// <param name="Groups">The groups; absent is none.</param>
    internal sealed record StoredConditions(RuleMatch Match, List<StoredGroup?>? Groups);

    /// <summary>A stored condition group.</summary>
    /// <param name="Match">Whether any or all conditions must match; absent is any.</param>
    /// <param name="Conditions">The conditions; absent is none.</param>
    internal sealed record StoredGroup(RuleMatch Match, List<StoredEntry?>? Conditions);

    /// <summary>A stored condition or action: its type identifier and settings.</summary>
    /// <param name="Type">The registered identifier.</param>
    /// <param name="Properties">The settings object; absent is all defaults.</param>
    internal sealed record StoredEntry(string? Type, JsonElement? Properties);

    /// <summary>A rule's built-in actions, each with the path its errors go under, and the paths of the too-many errors.</summary>
    /// <param name="PinsPath">Where too many pins is reported.</param>
    /// <param name="HidesPath">Where too many hides is reported.</param>
    /// <param name="BoostsPath">Where too many boosts is reported.</param>
    /// <param name="Pins">Pins and the paths of their settings.</param>
    /// <param name="Hides">Hidden items and the paths of their values.</param>
    /// <param name="Boosts">Boosts and the paths of their settings.</param>
    /// <param name="Data">User data and the paths of their values.</param>
    private sealed record ActionItems(
        string PinsPath,
        string HidesPath,
        string BoostsPath,
        List<(RulePin? Pin, string Path)> Pins,
        List<(Guid Item, string Path)> Hides,
        List<(RuleBoost? Boost, string Path)> Boosts,
        List<(JsonElement? Data, string Path)> Data);
}
