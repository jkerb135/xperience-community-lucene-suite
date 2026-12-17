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
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Parses and validates a stored or edited rule. Null or blank JSON is an empty array / object.</summary>
    public static RuleParseResult Parse(RuleMetadata metadata, string? conditionsJson, string? actionsJson)
    {
        var errors = new List<RuleError>();
        var conditions = Deserialize<List<RuleQueryCondition?>>(conditionsJson, "[]", "conditions", errors);
        var actions = Deserialize<RuleActions>(actionsJson, "{}", "actions", errors);

        var (validFrom, validUntil) = ValidateMetadata(metadata, errors);
        var normalizedConditions = conditions is null ? [] : NormalizeConditions(conditions, errors);
        var normalizedActions = actions is null ? null : NormalizeActions(actions, errors);

        if (errors.Count > 0 || conditions is null || normalizedActions is null)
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
            normalizedConditions,
            normalizedActions);
        return new RuleParseResult(definition, []);
    }

    /// <summary>
    /// Writes a rule in the shape without groups, which the rule editor reads: a conditions array of which any must match and an actions object.
    /// </summary>
    /// <param name="definition">The rule.</param>
    /// <returns>The conditions and actions JSON, or null when the rule has typed entries or groups that shape cannot express.</returns>
    public static (string Conditions, string Actions)? WriteLegacy(RuleDefinition definition)
    {
        // Each group must be one condition (or none), and the groups must be combined with Any, the only way the shape combines conditions.
        if (RuleEngine.HasTypedEntries(definition)
            || (definition.Match == RuleMatch.All && definition.Groups.Count > 1)
            || definition.Groups.Any(group => group.Conditions.Count > 1))
        {
            return null;
        }

        var conditions = definition.Groups.Select(group => group.Conditions.Count == 0 ? new RuleQueryCondition(null, null, [], []) : group.Conditions[0]);
        return (JsonSerializer.Serialize(conditions, Options), JsonSerializer.Serialize(definition.Actions, Options));
    }

    /// <summary>Trims, collapses whitespace and lower-cases invariantly; no PII placeholders, unlike the analytics scrubber.</summary>
    internal static string NormalizeText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? string.Empty : Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    private static T? Deserialize<T>(string? json, string empty, string root, List<RuleError> errors)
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

            string path = MapPath(root, exception.Path);
            errors.Add(TypeError(path));
            return null;
        }
    }

    // The serializer's own message names CLR types and byte offsets, so a wrongly typed member gets the field's validation message.
    private static RuleError TypeError(string path) =>
        path.EndsWith(".position", StringComparison.Ordinal) ? ValidationTexts.OneTo.At(path, RuleLimits.MaxPosition)
        : path.EndsWith(".strength", StringComparison.Ordinal) ? ValidationTexts.Strength.At(path, RuleLimits.MaxStrength)
        : ValidationTexts.WrongType.At(path);

    // "$[0].pattern" → "conditions[0].pattern"; "$.pins[1]" → "actions.pins[1]".
    private static string MapPath(string root, string? path) =>
        string.IsNullOrEmpty(path) || path == "$" ? root : root + path[1..];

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

    private static List<RuleQueryCondition> NormalizeConditions(List<RuleQueryCondition?> conditions, List<RuleError> errors)
    {
        if (conditions.Count > RuleLimits.Conditions)
        {
            errors.Add(ValidationTexts.TooManyConditions.At("conditions", RuleLimits.Conditions));
        }

        var result = new List<RuleQueryCondition>(conditions.Count);
        for (int i = 0; i < conditions.Count; i++)
        {
            string path = $"conditions[{i}]";
            if (conditions[i] is not { } condition)
            {
                errors.Add(ValidationTexts.MustBeObject.At(path));
                continue;
            }

            string? pattern = condition.Pattern is null ? null : NormalizeText(condition.Pattern);
            if (pattern is null && condition.Anchoring is not null)
            {
                errors.Add(ValidationTexts.PatternRequired.At($"{path}.pattern"));
            }
            else if (pattern is not null && condition.Anchoring is null)
            {
                errors.Add(ValidationTexts.AnchoringRequired.At($"{path}.anchoring"));
            }
            else if (pattern == string.Empty && condition.Anchoring != RuleAnchoring.Is)
            {
                errors.Add(ValidationTexts.EmptyPattern.At($"{path}.pattern"));
            }
            else if (pattern?.Length > RuleLimits.PatternLength)
            {
                errors.Add(ValidationTexts.PatternTooLong.At($"{path}.pattern", RuleLimits.PatternLength));
            }

            var facets = condition.Facets ?? [];
            if (facets.Count > RuleLimits.Facets)
            {
                errors.Add(ValidationTexts.TooManyFacets.At($"{path}.facets", RuleLimits.Facets));
            }

            for (int j = 0; j < facets.Count; j++)
            {
                if (facets[j] is not { } facet)
                {
                    errors.Add(ValidationTexts.MustBeObject.At($"{path}.facets[{j}]"));
                    continue;
                }

                CheckText(facet.Dimension, RuleLimits.ValueLength, $"{path}.facets[{j}].dimension", errors);
                CheckText(facet.Value, RuleLimits.ValueLength, $"{path}.facets[{j}].value", errors);
            }

            var contexts = condition.Contexts ?? [];
            if (contexts.Count > RuleLimits.Contexts)
            {
                errors.Add(ValidationTexts.TooManyContexts.At($"{path}.contexts", RuleLimits.Contexts));
            }

            for (int j = 0; j < contexts.Count; j++)
            {
                if (contexts[j] is null || !ContextName().IsMatch(contexts[j]))
                {
                    errors.Add(ValidationTexts.ContextName.At($"{path}.contexts[{j}]"));
                }
            }

            result.Add(new RuleQueryCondition(condition.Anchoring, pattern, facets, contexts));
        }

        return result;
    }

    private static RuleActions NormalizeActions(RuleActions actions, List<RuleError> errors)
    {
        var pins = actions.Pins ?? [];
        var hides = actions.Hides ?? [];
        var boosts = actions.Boosts ?? [];
        var userData = actions.UserData?.Clone();

        if (pins.Count == 0 && hides.Count == 0 && boosts.Count == 0 && userData is null)
        {
            errors.Add(ValidationTexts.NoActions.At("actions"));
        }

        if (pins.Count > RuleLimits.Pins)
        {
            errors.Add(ValidationTexts.TooManyPins.At("actions.pins", RuleLimits.Pins));
        }

        var pinnedItems = new HashSet<Guid>();
        var positions = new HashSet<int>();
        for (int i = 0; i < pins.Count; i++)
        {
            string path = $"actions.pins[{i}]";
            if (pins[i] is not { } pin)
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

        if (hides.Count > RuleLimits.Hides)
        {
            errors.Add(ValidationTexts.TooManyHides.At("actions.hides", RuleLimits.Hides));
        }

        var hidden = new HashSet<Guid>();
        for (int i = 0; i < hides.Count; i++)
        {
            string path = $"actions.hides[{i}]";
            if (hides[i] == Guid.Empty)
            {
                errors.Add(ValidationTexts.Required.At(path));
            }
            else if (!hidden.Add(hides[i]))
            {
                errors.Add(ValidationTexts.AlreadyHidden.At(path));
            }
            else if (pinnedItems.Contains(hides[i]))
            {
                errors.Add(ValidationTexts.HiddenAndPinned.At(path));
            }
        }

        if (boosts.Count > RuleLimits.Boosts)
        {
            errors.Add(ValidationTexts.TooManyBoosts.At("actions.boosts", RuleLimits.Boosts));
        }

        var boosted = new HashSet<(string, string)>();
        for (int i = 0; i < boosts.Count; i++)
        {
            string path = $"actions.boosts[{i}]";
            if (boosts[i] is not { } boost)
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

        if (userData is { } data)
        {
            if (data.ValueKind != JsonValueKind.Object)
            {
                errors.Add(ValidationTexts.UserDataObject.At("actions.userData"));
            }
            else if (JsonSerializer.SerializeToUtf8Bytes(data).Length > RuleLimits.UserDataBytes)
            {
                errors.Add(ValidationTexts.UserDataTooLarge.At("actions.userData", RuleLimits.UserDataBytes));
            }
        }

        return new RuleActions(pins, hides, boosts, userData, actions.PinsRespectFilters);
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

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,100}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex ContextName();
}
