using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>Either the field weights of an index in stored order (no errors) or every error found (no weights).</summary>
/// <param name="Weights">Field name → weight, in stored order; null when invalid.</param>
/// <param name="Errors">All errors; empty when valid. Paths: <c>fieldWeights</c>, <c>fieldWeights[2]</c> (unusable name), <c>fieldWeights.title</c>.</param>
internal sealed record FieldWeightsParseResult(IReadOnlyList<KeyValuePair<string, float>>? Weights, IReadOnlyList<RuleError> Errors);

/// <summary>Validates saved index settings and reads and writes the stored field weights JSON.</summary>
internal static class IndexSettingsSerializer
{
    /// <summary>Error path of the index name.</summary>
    public const string IndexNamePath = "indexName";

    /// <summary>Error path of the field weights (entries add <c>.name</c> or <c>[i]</c>).</summary>
    public const string FieldWeightsPath = "fieldWeights";

    /// <summary>Error path of the synonym weight.</summary>
    public const string SynonymWeightPath = "synonymWeight";

    /// <summary>Error path of the synonym max expansions.</summary>
    public const string SynonymMaxExpansionsPath = "synonymMaxExpansions";

    /// <summary>Error path of the rule max boost factor.</summary>
    public const string RuleMaxBoostFactorPath = "ruleMaxBoostFactor";

    /// <summary>Error path of the facet values per dimension.</summary>
    public const string FacetValuesPerDimensionPath = "facetValuesPerDimension";

    /// <summary>Error path of the suggestion max results.</summary>
    public const string SuggestionMaxResultsPath = "suggestionMaxResults";

    /// <summary>Error path of the suggestion min input length.</summary>
    public const string SuggestionMinInputLengthPath = "suggestionMinInputLength";

    /// <summary>Error path of the "Did you mean below" hit threshold.</summary>
    public const string SuggestionDidYouMeanBelowPath = "suggestionDidYouMeanBelow";

    /// <summary>Error path of the typo minimum word length.</summary>
    public const string TypoMinWordLengthPath = "typoMinWordLength";

    /// <summary>Error path of the typo two-edit minimum length.</summary>
    public const string TypoTwoEditMinLengthPath = "typoTwoEditMinLength";

    /// <summary>Error path of the typo variant weight.</summary>
    public const string TypoWeightPath = "typoWeight";

    /// <summary>Error path of the ranking method.</summary>
    public const string RankingMethodPath = "rankingMethod";

    // Stored text, never written into HTML: keeping non-ASCII field names literal keeps the JSON readable in the event log.
    private static readonly JavaScriptEncoder StoredText = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>Validates a row's index name and every saved setting; null settings (appsettings default) are not checked.</summary>
    /// <param name="settings">The row to check.</param>
    /// <param name="isRankingMethod">Whether a ranking method identifier is registered; null checks only the identifier's length.</param>
    /// <returns>Every error found, each with the path of its setting; empty when the row is valid. Never throws on bad input.</returns>
    public static IReadOnlyList<RuleError> Validate(IndexSettingsInfo settings, Func<string, bool>? isRankingMethod = null)
    {
        var errors = new List<RuleError>();
        if (string.IsNullOrWhiteSpace(settings.IndexName) || settings.IndexName.Length > RuleLimits.IndexNameLength)
        {
            errors.Add(ValidationTexts.RequiredMaxLength.At(IndexNamePath, RuleLimits.IndexNameLength));
        }

        errors.AddRange(Validate(IndexSettingsValues.From(settings), isRankingMethod));
        return errors;
    }

    /// <summary>Validates every given setting value; null values (keep the underlying setting) are not checked.</summary>
    /// <param name="settings">The values to check.</param>
    /// <param name="isRankingMethod">Whether a ranking method identifier is registered; null checks only the identifier's length.</param>
    /// <returns>Every error found, each with the path of its setting; empty when the values are valid. Never throws on bad input.</returns>
    public static IReadOnlyList<RuleError> Validate(IndexSettingsValues settings, Func<string, bool>? isRankingMethod = null)
    {
        var errors = new List<RuleError>();
        if (!string.IsNullOrWhiteSpace(settings.FieldWeights))
        {
            errors.AddRange(ParseFieldWeights(settings.FieldWeights).Errors);
        }

        void Add(RuleError? error)
        {
            if (error is not null)
            {
                errors.Add(error);
            }
        }

        Add(settings.SynonymWeight is { } synonymWeight ? CheckSynonymWeight(synonymWeight) : null);
        Add(settings.SynonymMaxExpansions is { } maxExpansions ? CheckSynonymMaxExpansions(maxExpansions) : null);
        Add(settings.RuleMaxBoostFactor is { } maxBoostFactor ? CheckRuleMaxBoostFactor(maxBoostFactor) : null);
        Add(settings.FacetValuesPerDimension is { } facetValues ? CheckFacetValuesPerDimension(facetValues) : null);
        Add(settings.SuggestionMaxResults is { } maxResults ? CheckSuggestionMaxResults(maxResults) : null);
        Add(settings.SuggestionMinInputLength is { } minInputLength ? CheckSuggestionMinInputLength(minInputLength) : null);
        Add(settings.SuggestionDidYouMeanBelow is { } didYouMeanBelow ? CheckSuggestionDidYouMeanBelow(didYouMeanBelow) : null);
        Add(settings.TypoMinWordLength is { } minWordLength ? CheckTypoMinWordLength(minWordLength) : null);

        // The row alone cannot know the appsettings minimum, so a lone two-edit length is checked against the smallest allowed minimum.
        Add(settings.TypoTwoEditMinLength is { } twoEditMinLength
            ? CheckTypoTwoEditMinLength(twoEditMinLength, settings.TypoMinWordLength is { } savedMin && CheckTypoMinWordLength(savedMin) is null ? savedMin : IndexSettingsLimits.MinTypoMinWordLength)
            : null);
        Add(settings.TypoWeight is { } typoWeight ? CheckTypoWeight(typoWeight) : null);
        Add(settings.RankingMethod is { } rankingMethod ? CheckRankingMethod(rankingMethod, isRankingMethod) : null);
        return errors;
    }

    /// <summary>Checks a ranking method identifier: not blank, at most 200 characters, and registered when <paramref name="isRegistered"/> is given.</summary>
    /// <param name="value">Saved identifier.</param>
    /// <param name="isRegistered">Whether an identifier is registered; null skips that check (searches fall back to the standard ranking instead).</param>
    /// <returns>The error at <see cref="RankingMethodPath"/>, or null when valid.</returns>
    public static RuleError? CheckRankingMethod(string value, Func<string, bool>? isRegistered = null) =>
        string.IsNullOrWhiteSpace(value) || value.Length > AbTesting.TestVariantChanges.RankingMethodMaxLength
            ? ValidationTexts.RequiredMaxLength.At(RankingMethodPath, AbTesting.TestVariantChanges.RankingMethodMaxLength)
            : isRegistered is not null && !isRegistered(value)
                ? ValidationTexts.TestRankingUnregistered.At(RankingMethodPath, value)
                : null;

    /// <summary>Checks a typo minimum word length: 3–20.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="TypoMinWordLengthPath"/>, or null when valid.</returns>
    public static RuleError? CheckTypoMinWordLength(int value) =>
        Between(value, IndexSettingsLimits.MinTypoMinWordLength, IndexSettingsLimits.MaxTypoMinWordLength, TypoMinWordLengthPath);

    /// <summary>Checks a typo two-edit minimum length: at least the effective minimum word length and at most 30.</summary>
    /// <param name="value">Saved value.</param>
    /// <param name="minWordLength">The minimum word length in force alongside it (saved, else the appsettings default).</param>
    /// <returns>The error at <see cref="TypoTwoEditMinLengthPath"/>, or null when valid.</returns>
    public static RuleError? CheckTypoTwoEditMinLength(int value, int minWordLength) =>
        Between(value, minWordLength, IndexSettingsLimits.MaxTypoTwoEditMinLength, TypoTwoEditMinLengthPath);

    /// <summary>Checks a typo variant weight: greater than 0 and at most 1 (NaN fails).</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="TypoWeightPath"/>, or null when valid.</returns>
    public static RuleError? CheckTypoWeight(double value) =>
        value > 0 && value <= IndexSettingsLimits.MaxTypoWeight
            ? null
            : ValidationTexts.WeightRange.At(TypoWeightPath, IndexSettingsLimits.MaxTypoWeight);

    /// <summary>Checks a synonym weight: greater than 0 and at most 1 (NaN fails).</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="SynonymWeightPath"/>, or null when valid.</returns>
    public static RuleError? CheckSynonymWeight(double value) =>
        value > 0 && value <= IndexSettingsLimits.MaxSynonymWeight
            ? null
            : ValidationTexts.WeightRange.At(SynonymWeightPath, IndexSettingsLimits.MaxSynonymWeight);

    /// <summary>Checks a synonym max expansions value: 1–50.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="SynonymMaxExpansionsPath"/>, or null when valid.</returns>
    public static RuleError? CheckSynonymMaxExpansions(int value) =>
        Between(value, IndexSettingsLimits.MinSynonymMaxExpansions, IndexSettingsLimits.MaxSynonymMaxExpansions, SynonymMaxExpansionsPath);

    /// <summary>Checks a rule max boost factor: greater than 1 and at most 1000 (NaN fails).</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="RuleMaxBoostFactorPath"/>, or null when valid.</returns>
    public static RuleError? CheckRuleMaxBoostFactor(double value) =>
        value > IndexSettingsLimits.MinRuleMaxBoostFactor && value <= IndexSettingsLimits.MaxRuleMaxBoostFactor
            ? null
            : ValidationTexts.BoostFactorRange.At(RuleMaxBoostFactorPath, IndexSettingsLimits.MinRuleMaxBoostFactor, IndexSettingsLimits.MaxRuleMaxBoostFactor);

    /// <summary>Checks a facet values per dimension value: 1–100.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="FacetValuesPerDimensionPath"/>, or null when valid.</returns>
    public static RuleError? CheckFacetValuesPerDimension(int value) =>
        Between(value, IndexSettingsLimits.MinFacetValuesPerDimension, IndexSettingsLimits.MaxFacetValuesPerDimension, FacetValuesPerDimensionPath);

    /// <summary>Checks a suggestion max results value: 1–20.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="SuggestionMaxResultsPath"/>, or null when valid.</returns>
    public static RuleError? CheckSuggestionMaxResults(int value) =>
        Between(value, IndexSettingsLimits.MinSuggestionMaxResults, IndexSettingsLimits.MaxSuggestionMaxResults, SuggestionMaxResultsPath);

    /// <summary>Checks a suggestion min input length value: 1–20.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="SuggestionMinInputLengthPath"/>, or null when valid.</returns>
    public static RuleError? CheckSuggestionMinInputLength(int value) =>
        Between(value, IndexSettingsLimits.MinSuggestionMinInputLength, IndexSettingsLimits.MaxSuggestionMinInputLength, SuggestionMinInputLengthPath);

    /// <summary>Checks a "Did you mean below" hit threshold: 0–1000.</summary>
    /// <param name="value">Saved value.</param>
    /// <returns>The error at <see cref="SuggestionDidYouMeanBelowPath"/>, or null when valid.</returns>
    public static RuleError? CheckSuggestionDidYouMeanBelow(int value) =>
        Between(value, IndexSettingsLimits.MinSuggestionDidYouMeanBelow, IndexSettingsLimits.MaxSuggestionDidYouMeanBelow, SuggestionDidYouMeanBelowPath);

    /// <summary>
    /// Parses and validates stored field weights: a JSON object of 1–50 entries, each a non-blank field name of at most 200 characters,
    /// unique ignoring case, with a number weight greater than 0 and at most 100.
    /// </summary>
    /// <param name="json">Stored field weights JSON.</param>
    /// <returns>The entries in stored order, or every error found; never throws on bad input.</returns>
    public static FieldWeightsParseResult ParseFieldWeights(string? json)
    {
        var errors = new List<RuleError>();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json ?? string.Empty);
        }
        catch (JsonException exception)
        {
            return new FieldWeightsParseResult(null, [new RuleError(FieldWeightsPath, exception.Message)]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new FieldWeightsParseResult(null, [ValidationTexts.FieldWeightsObject.At(FieldWeightsPath)]);
            }

            var entries = document.RootElement.EnumerateObject().ToList();
            if (entries.Count is 0 or > IndexSettingsLimits.FieldWeights)
            {
                errors.Add(ValidationTexts.FieldWeightsCount.At(FieldWeightsPath, IndexSettingsLimits.FieldWeights));
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var weights = new List<KeyValuePair<string, float>>();
            for (int i = 0; i < entries.Count; i++)
            {
                string name = entries[i].Name;
                if (string.IsNullOrWhiteSpace(name) || name.Length > IndexSettingsLimits.FieldNameLength)
                {
                    errors.Add(ValidationTexts.FieldName.At($"{FieldWeightsPath}[{i}]", IndexSettingsLimits.FieldNameLength));
                    continue;
                }

                string path = $"{FieldWeightsPath}.{name}";
                if (!names.Add(name))
                {
                    errors.Add(ValidationTexts.DuplicateField.At(path));
                    continue;
                }

                // Checked again as a float, the type Lucene boosts use, so a tiny positive weight cannot round to 0.
                var value = entries[i].Value;
                double weight = value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double parsed) ? parsed : double.NaN;
                float boost = (float)weight;
                if (!(weight > 0 && boost > 0 && weight <= IndexSettingsLimits.MaxFieldWeight))
                {
                    errors.Add(ValidationTexts.FieldWeight.At(path, IndexSettingsLimits.MaxFieldWeight));
                    continue;
                }

                weights.Add(new KeyValuePair<string, float>(name, boost));
            }

            return errors.Count > 0 ? new FieldWeightsParseResult(null, errors) : new FieldWeightsParseResult(weights, []);
        }
    }

    /// <summary>Serializes field weights to the stored JSON shape (an object of field → weight), keeping their order; non-ASCII names stay literal.</summary>
    /// <param name="weights">Fields and weights, highest priority first.</param>
    /// <returns>The JSON object text. Does not validate the entries.</returns>
    public static string SerializeFieldWeights(IReadOnlyList<(string Field, float Weight)> weights)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = StoredText }))
        {
            writer.WriteStartObject();
            foreach (var (field, weight) in weights)
            {
                writer.WriteNumber(field, weight);
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Checks that an integer setting lies in an inclusive range.</summary>
    /// <param name="value">Saved value.</param>
    /// <param name="min">Smallest allowed value.</param>
    /// <param name="max">Largest allowed value.</param>
    /// <param name="path">Error path of the setting.</param>
    /// <returns>The error, or null when valid.</returns>
    private static RuleError? Between(int value, int min, int max, string path) =>
        value >= min && value <= max ? null : ValidationTexts.Between.At(path, min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture));
}
