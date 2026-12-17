using System.Text;
using System.Text.Json;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// What a variant changes in its visitors' searches, read from <see cref="TestVariantInfo.Changes"/>:
/// <c>{ "settings": { … }, "rankingMethod": "id", "rulesOff": [guid], "rulesOn": [guid] }</c>, every member optional.
/// </summary>
/// <param name="Settings">Index settings applied over the index's own; null values keep the index's, and null changes none.</param>
/// <param name="RankingMethod">Identifier of the ranking method the variant searches with; null keeps the standard ranking.</param>
/// <param name="RulesOff">Enabled rules of the index that do not fire for the variant.</param>
/// <param name="RulesOn">Disabled rules of the index that fire for the variant only.</param>
internal sealed record TestVariantChanges(IndexSettingsValues? Settings, string? RankingMethod, IReadOnlyList<Guid> RulesOff, IReadOnlyList<Guid> RulesOn)
{
    /// <summary>Most characters of a ranking method identifier.</summary>
    public const int RankingMethodMaxLength = 200;

    /// <summary>Path of the typo tolerance switch, which the index settings validator has no path for (a boolean is always valid).</summary>
    private const string TypoEnabledPath = "typoEnabled";

    /// <summary>No change: the variant searches like the control.</summary>
    public static TestVariantChanges None { get; } = new(null, null, [], []);

    /// <summary>Whether the variant changes nothing.</summary>
    public bool IsEmpty => Settings is null && RankingMethod is null && RulesOff.Count == 0 && RulesOn.Count == 0;

    /// <summary>Whether the variant changes the index's settings (a setting or the ranking method), which Manage index settings covers.</summary>
    public bool ChangesSettings => Settings is not null || RankingMethod is not null;

    /// <summary>Whether the variant turns rules off or on, which Manage rules covers.</summary>
    public bool ChangesRules => RulesOff.Count > 0 || RulesOn.Count > 0;

    /// <summary>
    /// Whether two changes do the same to a search: the same settings (field weights in the same order), the same ranking method ignoring case,
    /// and the same rules turned off and on in any order.
    /// </summary>
    /// <param name="other">The changes to compare with.</param>
    /// <returns>True when they are equal in meaning, however their JSON was written.</returns>
    public bool SameAs(TestVariantChanges other) =>
        (Settings ?? new()) with { FieldWeights = null } == (other.Settings ?? new()) with { FieldWeights = null }
        && Weights(Settings).SequenceEqual(Weights(other.Settings))
        && string.Equals(RankingMethod, other.RankingMethod, StringComparison.OrdinalIgnoreCase)
        && RulesOff.ToHashSet().SetEquals(other.RulesOff)
        && RulesOn.ToHashSet().SetEquals(other.RulesOn);

    /// <summary>
    /// Reads and checks the changes JSON: the size cap, the members' shapes, the settings' ranges (as the index settings editor checks them) and
    /// that no rule is both turned on and off. Unknown members are refused.
    /// </summary>
    /// <param name="json">The stored JSON; null or blank changes nothing.</param>
    /// <param name="path">Path the errors are reported under, such as <c>variants[1].changes</c>.</param>
    /// <returns>The changes (no errors), or every error found (no changes); never throws on bad input.</returns>
    public static (TestVariantChanges? Changes, IReadOnlyList<RuleError> Errors) Parse(string? json, string path)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (None, []);
        }

        if (Encoding.UTF8.GetByteCount(json) > RuleLimits.PropertiesBytes)
        {
            return (null, [ValidationTexts.PropertiesTooLarge.At(path, RuleLimits.PropertiesBytes)]);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return (null, [ValidationTexts.MustBeObject.At(path)]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, [ValidationTexts.MustBeObject.At(path)]);
            }

            var errors = new List<RuleError>();
            IndexSettingsValues? settings = null;
            string? rankingMethod = null;
            List<Guid> rulesOff = [];
            List<Guid> rulesOn = [];
            foreach (var member in document.RootElement.EnumerateObject())
            {
                string memberPath = $"{path}.{member.Name}";
                switch (member.Name)
                {
                    case "settings":
                        settings = ParseSettings(member.Value, memberPath, errors);
                        break;
                    case "rankingMethod":
                        rankingMethod = ParseRankingMethod(member.Value, memberPath, errors);
                        break;
                    case "rulesOff":
                        rulesOff = ParseRules(member.Value, memberPath, errors);
                        break;
                    case "rulesOn":
                        rulesOn = ParseRules(member.Value, memberPath, errors);
                        break;
                    default:
                        errors.Add(ValidationTexts.UnknownMember.At(memberPath));
                        break;
                }
            }

            for (int i = 0; i < rulesOn.Count; i++)
            {
                if (rulesOff.Contains(rulesOn[i]))
                {
                    errors.Add(ValidationTexts.TestRuleOnAndOff.At($"{path}.rulesOn[{i}]"));
                }
            }

            return errors.Count > 0 ? (null, errors) : (new TestVariantChanges(settings, rankingMethod, rulesOff, rulesOn), []);
        }
    }

    /// <summary>The field weights of settings values, in order.</summary>
    /// <param name="settings">The values, or null.</param>
    /// <returns>The parsed weights; empty when none are set or they cannot be read.</returns>
    private static IReadOnlyList<KeyValuePair<string, float>> Weights(IndexSettingsValues? settings) =>
        settings?.FieldWeights is { } json ? IndexSettingsSerializer.ParseFieldWeights(json).Weights ?? [] : [];

    /// <summary>Reads the settings object and checks it with the index settings validator.</summary>
    /// <param name="value">The settings member.</param>
    /// <param name="path">Its path.</param>
    /// <param name="errors">Receives every error.</param>
    /// <returns>The values, or null when the object sets none.</returns>
    private static IndexSettingsValues? ParseSettings(JsonElement value, string path, List<RuleError> errors)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add(ValidationTexts.MustBeObject.At(path));
            return null;
        }

        var row = new IndexSettingsValues();
        bool any = false;
        foreach (var setting in value.EnumerateObject())
        {
            string settingPath = $"{path}.{setting.Name}";
            var item = setting.Value;
            if (item.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            bool read;
            switch (setting.Name)
            {
                case IndexSettingsSerializer.FieldWeightsPath:
                    read = item.ValueKind == JsonValueKind.Object;
                    row = read ? row with { FieldWeights = item.GetRawText() } : row;
                    break;
                case IndexSettingsSerializer.SynonymWeightPath:
                    read = Number(item, out double synonymWeight);
                    row = read ? row with { SynonymWeight = synonymWeight } : row;
                    break;
                case IndexSettingsSerializer.SynonymMaxExpansionsPath:
                    read = Integer(item, out int maxExpansions);
                    row = read ? row with { SynonymMaxExpansions = maxExpansions } : row;
                    break;
                case IndexSettingsSerializer.RuleMaxBoostFactorPath:
                    read = Number(item, out double boostFactor);
                    row = read ? row with { RuleMaxBoostFactor = boostFactor } : row;
                    break;
                case IndexSettingsSerializer.FacetValuesPerDimensionPath:
                    read = Integer(item, out int facetValues);
                    row = read ? row with { FacetValuesPerDimension = facetValues } : row;
                    break;
                case IndexSettingsSerializer.SuggestionMaxResultsPath:
                    read = Integer(item, out int maxResults);
                    row = read ? row with { SuggestionMaxResults = maxResults } : row;
                    break;
                case IndexSettingsSerializer.SuggestionMinInputLengthPath:
                    read = Integer(item, out int minInput);
                    row = read ? row with { SuggestionMinInputLength = minInput } : row;
                    break;
                case IndexSettingsSerializer.SuggestionDidYouMeanBelowPath:
                    read = Integer(item, out int didYouMeanBelow);
                    row = read ? row with { SuggestionDidYouMeanBelow = didYouMeanBelow } : row;
                    break;
                case TypoEnabledPath:
                    read = item.ValueKind is JsonValueKind.True or JsonValueKind.False;
                    row = read ? row with { TypoEnabled = item.GetBoolean() } : row;
                    break;
                case IndexSettingsSerializer.TypoMinWordLengthPath:
                    read = Integer(item, out int minWordLength);
                    row = read ? row with { TypoMinWordLength = minWordLength } : row;
                    break;
                case IndexSettingsSerializer.TypoTwoEditMinLengthPath:
                    read = Integer(item, out int twoEditMinLength);
                    row = read ? row with { TypoTwoEditMinLength = twoEditMinLength } : row;
                    break;
                case IndexSettingsSerializer.TypoWeightPath:
                    read = Number(item, out double typoWeight);
                    row = read ? row with { TypoWeight = typoWeight } : row;
                    break;
                default:
                    errors.Add(ValidationTexts.UnknownMember.At(settingPath));
                    continue;
            }

            if (read)
            {
                any = true;
            }
            else
            {
                errors.Add(ValidationTexts.WrongType.At(settingPath));
            }
        }

        // Ranges and field weights are checked as the index settings editor checks them, at the variant's paths.
        errors.AddRange(IndexSettingsSerializer.Validate(row).Select(error => error with { Path = $"{path}.{error.Path}" }));
        return any ? row : null;
    }

    /// <summary>Reads a JSON number as a double.</summary>
    /// <param name="item">The value.</param>
    /// <param name="value">The number, or 0.</param>
    /// <returns>False for a value that is not a number.</returns>
    private static bool Number(JsonElement item, out double value)
    {
        value = 0;
        return item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out value);
    }

    /// <summary>Reads a JSON number as a whole 32-bit number.</summary>
    /// <param name="item">The value.</param>
    /// <param name="value">The number, or 0.</param>
    /// <returns>False for a value that is not a whole number in range.</returns>
    private static bool Integer(JsonElement item, out int value)
    {
        value = 0;
        return item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out value);
    }

    /// <summary>Reads the ranking method identifier.</summary>
    /// <param name="value">The member.</param>
    /// <param name="path">Its path.</param>
    /// <param name="errors">Receives every error.</param>
    /// <returns>The identifier, or null for the standard ranking or a bad value.</returns>
    private static string? ParseRankingMethod(JsonElement value, string path, List<RuleError> errors)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } id || string.IsNullOrWhiteSpace(id) || id.Length > RankingMethodMaxLength)
        {
            errors.Add(ValidationTexts.RequiredMaxLength.At(path, RankingMethodMaxLength));
            return null;
        }

        return id;
    }

    /// <summary>Reads a list of rule GUIDs.</summary>
    /// <param name="value">The member.</param>
    /// <param name="path">Its path.</param>
    /// <param name="errors">Receives every error.</param>
    /// <returns>The GUIDs in order.</returns>
    private static List<Guid> ParseRules(JsonElement value, string path, List<RuleError> errors)
    {
        var guids = new List<Guid>();
        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add(ValidationTexts.MustBeArray.At(path));
            return guids;
        }

        int i = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var guid) && guid != Guid.Empty)
            {
                guids.Add(guid);
            }
            else
            {
                errors.Add(ValidationTexts.WrongType.At($"{path}[{i}]"));
            }

            i++;
        }

        return guids;
    }
}
