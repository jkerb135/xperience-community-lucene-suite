using System.Globalization;
using System.Text.Json;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Admin.IndexSettings;

/// <summary>The index settings editor form. Every setting is optional: empty means the appsettings default.</summary>
[FormCategory(Label = "Ranking", Order = 1)]
[FormCategory(Label = "Results", Order = 10)]
[FormCategory(Label = "Suggestions", Order = 20)]
public sealed class IndexSettingsEditModel
{
    /// <summary>Field weights JSON (an object of field name → weight, in priority order); empty uses the appsettings fields.</summary>
    [FieldWeightsComponent(Label = "Field weights", Order = 2)]
    public string FieldWeights { get; set; } = string.Empty;

    /// <summary>Score weight of a synonym variant; empty uses the appsettings default.</summary>
    [DecimalNumberInputComponent(Label = "Synonym weight", Order = 3)]
    public decimal? SynonymWeight { get; set; }

    /// <summary>Most synonym variants per search; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "Synonym max expansions", Order = 4)]
    public int? SynonymMaxExpansions { get; set; }

    /// <summary>Score multiplier of a +100 rule boost; empty uses the appsettings default.</summary>
    [DecimalNumberInputComponent(Label = "Rule max boost factor", Order = 5)]
    public decimal? RuleMaxBoostFactor { get; set; }

    /// <summary>Most values returned per facet dimension; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "Facet values per dimension", Order = 11)]
    public int? FacetValuesPerDimension { get; set; }

    /// <summary>Most suggestions returned when the caller does not ask for a number; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "Suggestion max results", Order = 21)]
    public int? SuggestionMaxResults { get; set; }

    /// <summary>Shortest input that gets suggestions; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "Suggestion min input length", Order = 22)]
    public int? SuggestionMinInputLength { get; set; }

    /// <summary>The stored row's LastModified when the form was loaded (empty when the index had no row); a mismatch at save means someone else saved first.</summary>
    [RuleHiddenComponent(Order = 30)]
    public string? LoadedVersion { get; set; }
}

/// <summary>The stored settings of an index, decoupled from <see cref="IndexSettingsInfo"/> (which needs a running Kentico instance).</summary>
/// <param name="FieldWeights">Stored field weights JSON; null uses appsettings.</param>
/// <param name="SynonymWeight">Stored synonym weight; null uses appsettings.</param>
/// <param name="SynonymMaxExpansions">Stored synonym max expansions; null uses appsettings.</param>
/// <param name="RuleMaxBoostFactor">Stored rule max boost factor; null uses appsettings.</param>
/// <param name="FacetValuesPerDimension">Stored facet values per dimension; null uses appsettings.</param>
/// <param name="SuggestionMaxResults">Stored suggestion max results; null uses appsettings.</param>
/// <param name="SuggestionMinInputLength">Stored suggestion min input length; null uses appsettings.</param>
/// <param name="LastModified">Last change, the concurrency token; null for an index without a row.</param>
internal sealed record StoredIndexSettings(
    string? FieldWeights,
    double? SynonymWeight,
    int? SynonymMaxExpansions,
    double? RuleMaxBoostFactor,
    int? FacetValuesPerDimension,
    int? SuggestionMaxResults,
    int? SuggestionMinInputLength,
    DateTime? LastModified)
{
    /// <summary>An index without a row: every setting unset.</summary>
    public static StoredIndexSettings None { get; } = new(null, null, null, null, null, null, null, null);

    /// <summary>Reads the stored values of a row.</summary>
    /// <param name="row">The index's row, or null when it has none.</param>
    /// <returns>Its stored values, or <see cref="None"/>.</returns>
    public static StoredIndexSettings From(IndexSettingsInfo? row) => row is null
        ? None
        : new(row.FieldWeights, row.SynonymWeight, row.SynonymMaxExpansions, row.RuleMaxBoostFactor, row.FacetValuesPerDimension, row.SuggestionMaxResults, row.SuggestionMinInputLength, row.LastModified);

    /// <summary>Writes these values to a row (in memory; the caller saves it). Null values store NULL.</summary>
    /// <param name="row">The row to update.</param>
    public void CopyTo(IndexSettingsInfo row)
    {
        row.FieldWeights = FieldWeights;
        row.SynonymWeight = SynonymWeight;
        row.SynonymMaxExpansions = SynonymMaxExpansions;
        row.RuleMaxBoostFactor = RuleMaxBoostFactor;
        row.FacetValuesPerDimension = FacetValuesPerDimension;
        row.SuggestionMaxResults = SuggestionMaxResults;
        row.SuggestionMinInputLength = SuggestionMinInputLength;
    }
}

/// <summary>Maps between <see cref="StoredIndexSettings"/> and <see cref="IndexSettingsEditModel"/>, and validates an edit with the stored-value rules and the index's fields.</summary>
internal static class IndexSettingsEditMapping
{
    /// <summary>Shown when field weights are changed while the index exposes no fields to check them against.</summary>
    public const string RebuildMessage = "The index has no searchable fields yet (empty or rebuilding). Rebuild it before choosing fields.";

    /// <summary>Version token compared at save: the round-trip format of LastModified, empty for an index without a row.</summary>
    /// <param name="stored">Stored settings.</param>
    /// <returns>The token.</returns>
    public static string VersionOf(StoredIndexSettings stored) =>
        stored.LastModified?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>True when the row changed (or was created) after the form loaded it.</summary>
    /// <param name="loadedVersion">Token the form loaded with; null and empty both mean "no row".</param>
    /// <param name="stored">The settings as they are now.</param>
    /// <returns>Whether saving would overwrite someone else's change.</returns>
    public static bool IsStale(string? loadedVersion, StoredIndexSettings stored) => (loadedVersion ?? string.Empty) != VersionOf(stored);

    /// <summary>The form values of stored settings, shown as stored (invalid values included, so a save reports them).</summary>
    /// <param name="stored">Stored settings.</param>
    /// <returns>The form model.</returns>
    public static IndexSettingsEditModel FromStored(StoredIndexSettings stored) => new()
    {
        FieldWeights = IsCleared(stored.FieldWeights) ? string.Empty : stored.FieldWeights!,
        SynonymWeight = ToDecimal(stored.SynonymWeight),
        SynonymMaxExpansions = stored.SynonymMaxExpansions,
        RuleMaxBoostFactor = ToDecimal(stored.RuleMaxBoostFactor),
        FacetValuesPerDimension = stored.FacetValuesPerDimension,
        SuggestionMaxResults = stored.SuggestionMaxResults,
        SuggestionMinInputLength = stored.SuggestionMinInputLength,
        LoadedVersion = VersionOf(stored),
    };

    /// <summary>
    /// Validates an edit: every setting with the stored-value rules, and the field names against the index's fields.
    /// A field list equal to the stored one (same names, order and weights) skips the field check, so an index that is rebuilding
    /// never blocks saving the other settings.
    /// </summary>
    /// <param name="model">Submitted form values.</param>
    /// <param name="stored">The settings as they are now.</param>
    /// <param name="catalog">The index's fields.</param>
    /// <returns>Every error, each with the serializer path of its setting; empty when the edit can be saved.</returns>
    public static IReadOnlyList<RuleError> Validate(IndexSettingsEditModel model, StoredIndexSettings stored, IndexFieldCatalogResult catalog)
    {
        var errors = new List<RuleError>();
        if (!IsCleared(model.FieldWeights))
        {
            var parsed = IndexSettingsSerializer.ParseFieldWeights(model.FieldWeights);
            if (parsed.Weights is not { } weights)
            {
                errors.AddRange(parsed.Errors);
            }
            else if (!SameList(weights, stored.FieldWeights))
            {
                errors.AddRange(CatalogErrors(weights, catalog));
            }
        }

        void Add(RuleError? error)
        {
            if (error is not null)
            {
                errors.Add(error);
            }
        }

        Add(model.SynonymWeight is { } synonymWeight ? IndexSettingsSerializer.CheckSynonymWeight((double)synonymWeight) : null);
        Add(model.SynonymMaxExpansions is { } maxExpansions ? IndexSettingsSerializer.CheckSynonymMaxExpansions(maxExpansions) : null);
        Add(model.RuleMaxBoostFactor is { } maxBoostFactor ? IndexSettingsSerializer.CheckRuleMaxBoostFactor((double)maxBoostFactor) : null);
        Add(model.FacetValuesPerDimension is { } facetValues ? IndexSettingsSerializer.CheckFacetValuesPerDimension(facetValues) : null);
        Add(model.SuggestionMaxResults is { } maxResults ? IndexSettingsSerializer.CheckSuggestionMaxResults(maxResults) : null);
        Add(model.SuggestionMinInputLength is { } minInputLength ? IndexSettingsSerializer.CheckSuggestionMinInputLength(minInputLength) : null);
        return errors;
    }

    /// <summary>Checks field names against the index's fields (ordinal match).</summary>
    /// <param name="weights">Valid field weights.</param>
    /// <param name="catalog">The index's fields.</param>
    /// <returns>
    /// One <see cref="RebuildMessage"/> error when the index exposes no fields (empty, rebuilding or unreadable);
    /// otherwise one error per field the index does not have; empty when every field exists.
    /// </returns>
    public static IReadOnlyList<RuleError> CatalogErrors(IReadOnlyList<KeyValuePair<string, float>> weights, IndexFieldCatalogResult catalog)
    {
        if (catalog.Fields.Count == 0)
        {
            return [new RuleError(IndexSettingsSerializer.FieldWeightsPath, RebuildMessage)];
        }

        var known = catalog.Fields.ToHashSet(StringComparer.Ordinal);
        return [.. weights
            .Where(weight => !known.Contains(weight.Key))
            .Select(weight => new RuleError($"{IndexSettingsSerializer.FieldWeightsPath}.{weight.Key}", $"{weight.Key} is not a field of this index."))];
    }

    /// <summary>The values to store for a valid edit: the field list re-serialized in order (NULL when cleared), numbers as doubles, empty as NULL.</summary>
    /// <param name="model">Submitted form values that passed <see cref="Validate"/>.</param>
    /// <returns>The new stored values (LastModified is maintained by Kentico).</returns>
    /// <exception cref="ArgumentException">The field weights are not valid.</exception>
    public static StoredIndexSettings ToStored(IndexSettingsEditModel model)
    {
        string? fieldWeights = null;
        if (!IsCleared(model.FieldWeights))
        {
            var weights = IndexSettingsSerializer.ParseFieldWeights(model.FieldWeights).Weights
                ?? throw new ArgumentException("Only valid field weights can be stored.", nameof(model));
            fieldWeights = IndexSettingsSerializer.SerializeFieldWeights([.. weights.Select(weight => (weight.Key, weight.Value))]);
        }

        return new StoredIndexSettings(
            fieldWeights,
            (double?)model.SynonymWeight,
            model.SynonymMaxExpansions,
            (double?)model.RuleMaxBoostFactor,
            model.FacetValuesPerDimension,
            model.SuggestionMaxResults,
            model.SuggestionMinInputLength,
            null);
    }

    /// <summary>The form field that shows the errors of a serializer path.</summary>
    /// <param name="path">Error path, e.g. <c>synonymWeight</c> or <c>fieldWeights.title</c>.</param>
    /// <returns>The model property name; null for a path no field shows (the error then goes to the page message).</returns>
    public static string? FieldOf(string path) => path switch
    {
        _ when path == IndexSettingsSerializer.FieldWeightsPath
            || path.StartsWith($"{IndexSettingsSerializer.FieldWeightsPath}.", StringComparison.Ordinal)
            || path.StartsWith($"{IndexSettingsSerializer.FieldWeightsPath}[", StringComparison.Ordinal) => nameof(IndexSettingsEditModel.FieldWeights),
        IndexSettingsSerializer.SynonymWeightPath => nameof(IndexSettingsEditModel.SynonymWeight),
        IndexSettingsSerializer.SynonymMaxExpansionsPath => nameof(IndexSettingsEditModel.SynonymMaxExpansions),
        IndexSettingsSerializer.RuleMaxBoostFactorPath => nameof(IndexSettingsEditModel.RuleMaxBoostFactor),
        IndexSettingsSerializer.FacetValuesPerDimensionPath => nameof(IndexSettingsEditModel.FacetValuesPerDimension),
        IndexSettingsSerializer.SuggestionMaxResultsPath => nameof(IndexSettingsEditModel.SuggestionMaxResults),
        IndexSettingsSerializer.SuggestionMinInputLengthPath => nameof(IndexSettingsEditModel.SuggestionMinInputLength),
        _ => null,
    };

    /// <summary>
    /// The one message the field weights component shows for its errors: each names its row and field ("Row 2 (body): …"),
    /// list-level errors are shown as they are.
    /// </summary>
    /// <param name="json">The submitted field weights JSON, used to number the rows.</param>
    /// <param name="errors">Field weight errors (paths <c>fieldWeights</c>, <c>fieldWeights[i]</c>, <c>fieldWeights.name</c>), in entry order.</param>
    /// <returns>The messages joined by spaces.</returns>
    public static string FieldWeightsMessage(string? json, IReadOnlyList<RuleError> errors)
    {
        var names = EntryNames(json);
        string prefix = $"{IndexSettingsSerializer.FieldWeightsPath}.";
        var duplicatesSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return string.Join(" ", errors.Select(error =>
        {
            int row = -1;
            if (error.Path.StartsWith($"{IndexSettingsSerializer.FieldWeightsPath}[", StringComparison.Ordinal))
            {
                row = int.TryParse(error.Path.AsSpan(IndexSettingsSerializer.FieldWeightsPath.Length + 1).TrimEnd(']'), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index : -1;
            }
            else if (error.Path.StartsWith(prefix, StringComparison.Ordinal))
            {
                string name = error.Path[prefix.Length..];
                var occurrences = names.Select((entry, index) => (entry, index)).Where(pair => string.Equals(pair.entry, name, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.index).ToList();

                // The serializer flags every later entry of a case-insensitive group as a duplicate, and only the first entry for its weight.
                int occurrence = 0;
                if (error.Message.StartsWith("Duplicate", StringComparison.Ordinal))
                {
                    duplicatesSeen.TryGetValue(name, out int seen);
                    duplicatesSeen[name] = seen + 1;
                    occurrence = seen + 1;
                }

                row = occurrence < occurrences.Count ? occurrences[occurrence] : -1;
            }

            return row >= 0 && row < names.Count ? $"Row {row + 1} ({names[row]}): {error.Message}" : error.Message;
        }));
    }

    /// <summary>The appsettings field defaults as marketers read them, e.g. "Title (2), Content (1)".</summary>
    /// <param name="options">Suite options.</param>
    /// <param name="indexName">Index whose <see cref="SuiteSearchOptions.SearchFields"/> entry is described (case-insensitive).</param>
    /// <returns>The fields with their weights in configured order, or "none configured".</returns>
    public static string DefaultFieldsText(SuiteSearchOptions options, string indexName) =>
        options.SearchFields.TryGetValue(indexName, out var fields) && fields.Count > 0
            ? string.Join(", ", fields.Select(field => string.Create(CultureInfo.InvariantCulture, $"{field.Key} ({field.Value})")))
            : "none configured";

    /// <summary>The explanation of a number setting: empty uses the given appsettings default.</summary>
    /// <param name="value">The appsettings default.</param>
    /// <returns>For example "Leave empty to use the site default (0.8)."</returns>
    public static string DefaultText(IFormattable value) =>
        $"Leave empty to use the site default ({value.ToString(null, CultureInfo.InvariantCulture)}).";

    /// <summary>The explanation of the field weights.</summary>
    /// <param name="options">Suite options.</param>
    /// <param name="indexName">Index the editor edits.</param>
    /// <returns>The explanation naming the appsettings fields.</returns>
    public static string FieldWeightsExplanation(SuiteSearchOptions options, string indexName) =>
        $"Searched fields in priority order. The first field is the result title. Leave empty to use the site defaults: {DefaultFieldsText(options, indexName)}.";

    /// <summary>True when stored or submitted field weights mean "use appsettings": blank, or an empty JSON object.</summary>
    /// <param name="json">Field weights JSON.</param>
    /// <returns>Whether the list is cleared. Unparseable text is not cleared (validation reports it).</returns>
    public static bool IsCleared(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && !document.RootElement.EnumerateObject().Any();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>True when valid submitted weights equal the stored list: same names (ordinal), same order, same float weights.</summary>
    /// <param name="weights">Submitted, valid weights.</param>
    /// <param name="storedJson">Stored field weights JSON.</param>
    /// <returns>Whether the list is unchanged; false when the stored list is unset or invalid.</returns>
    private static bool SameList(IReadOnlyList<KeyValuePair<string, float>> weights, string? storedJson) =>
        !IsCleared(storedJson) && IndexSettingsSerializer.ParseFieldWeights(storedJson).Weights is { } stored && stored.SequenceEqual(weights);

    /// <summary>The entry names of field weights JSON, in order, duplicates included.</summary>
    /// <param name="json">Field weights JSON.</param>
    /// <returns>The names; empty when the text is not a JSON object.</returns>
    private static List<string> EntryNames(string? json)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? string.Empty);
            return document.RootElement.ValueKind == JsonValueKind.Object ? [.. document.RootElement.EnumerateObject().Select(entry => entry.Name)] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>A stored double as a form decimal.</summary>
    /// <param name="value">Stored value.</param>
    /// <returns>The value; null when unset or outside the decimal range (such a value is invalid for every setting anyway).</returns>
    private static decimal? ToDecimal(double? value) =>
        value is { } number && double.IsFinite(number) && Math.Abs(number) < 7.9e28 ? (decimal)number : null;
}
