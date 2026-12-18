using System.Globalization;
using System.Text.Json;

using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Admin.IndexSettings;

/// <summary>The index settings editor form. Every setting is optional: empty means the appsettings default.</summary>
[FormCategory(Label = "{$lucenesuite.admin.settings.category.fields$}", Order = 1)]
[FormCategory(Label = "{$lucenesuite.admin.settings.category.matching$}", Order = 10)]
[FormCategory(Label = "{$lucenesuite.admin.settings.category.ranking$}", Order = 20)]
[FormCategory(Label = "{$lucenesuite.admin.settings.category.suggestions$}", Order = 30)]
[FormCategory(Label = "{$lucenesuite.admin.settings.category.filters$}", Order = 40)]
public sealed class IndexSettingsEditModel
{
    /// <summary>Field weights JSON (an object of field name → weight, in list order); empty uses the appsettings fields.</summary>
    [FieldWeightsComponent(Label = "{$lucenesuite.admin.settings.field.fieldweights$}", Order = 2)]
    public string FieldWeights { get; set; } = string.Empty;

    /// <summary>Whether searches correct misspelled words: "default" uses the appsettings default, "on" or "off" overrides it. The page sets the options, which name that default.</summary>
    [RadioGroupComponent(Label = "{$lucenesuite.admin.settings.field.typoenabled$}", ExplanationText = "{$lucenesuite.admin.settings.field.typoenabled.explanation$}", Inline = true, Order = 11)]
    public string TypoEnabled { get; set; } = IndexSettingsEditMapping.TypoDefault;

    /// <summary>Shortest typed word (characters) that is corrected; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.typominwordlength$}", Order = 12)]
    public int? TypoMinWordLength { get; set; }

    /// <summary>Shortest typed word (characters) corrected within two edits instead of one; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.typotwoeditminlength$}", Order = 13)]
    public int? TypoTwoEditMinLength { get; set; }

    /// <summary>Score weight of the corrected variant; empty uses the appsettings default.</summary>
    [DecimalNumberInputComponent(Label = "{$lucenesuite.admin.settings.field.typoweight$}", Order = 14)]
    public decimal? TypoWeight { get; set; }

    /// <summary>Score weight of a synonym variant; empty uses the appsettings default.</summary>
    [DecimalNumberInputComponent(Label = "{$lucenesuite.admin.settings.field.synonymweight$}", Order = 15)]
    public decimal? SynonymWeight { get; set; }

    /// <summary>Most synonym variants per search; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.synonymmaxexpansions$}", Order = 16)]
    public int? SynonymMaxExpansions { get; set; }

    /// <summary>Score multiplier of a +100 rule boost; empty uses the appsettings default.</summary>
    [DecimalNumberInputComponent(Label = "{$lucenesuite.admin.settings.field.rulemaxboostfactor$}", Order = 21)]
    public decimal? RuleMaxBoostFactor { get; set; }

    /// <summary>Identifier of the ranking method every search of the index uses; empty for the standard ranking. The page sets the registered methods.</summary>
    [RankingMethodComponent(Label = "{$lucenesuite.admin.settings.field.rankingmethod$}", ExplanationText = "{$lucenesuite.admin.settings.field.rankingmethod.explanation$}", Order = 22)]
    public string? RankingMethod { get; set; }

    /// <summary>Most suggestions returned when the caller does not ask for a number; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.suggestionmaxresults$}", Order = 31)]
    public int? SuggestionMaxResults { get; set; }

    /// <summary>Shortest input that gets suggestions; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.suggestionmininputlength$}", Order = 32)]
    public int? SuggestionMinInputLength { get; set; }

    /// <summary>A search with fewer hits than this gets a "Did you mean" correction; 0 turns it off; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.suggestiondidyoumeanbelow$}", Order = 33)]
    public int? SuggestionDidYouMeanBelow { get; set; }

    /// <summary>Most values returned per facet dimension; empty uses the appsettings default.</summary>
    [NumberInputComponent(Label = "{$lucenesuite.admin.settings.field.facetvaluesperdimension$}", Order = 41)]
    public int? FacetValuesPerDimension { get; set; }

    /// <summary>Whether sentence-like searches are turned into filter values by the site's chat client; unchecked leaves them as text.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.settings.field.naturallanguagefilters$}", ExplanationText = "{$lucenesuite.admin.settings.field.naturallanguagefilters.explanation$}", Order = 42)]
    public bool NaturalLanguageFilters { get; set; }

    /// <summary>Whether Search reports offers AI review of the index's searches with the site's chat client; unchecked hides it.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.admin.settings.field.aireview$}", ExplanationText = "{$lucenesuite.admin.settings.field.aireview.explanation$}", Order = 43)]
    public bool AiReview { get; set; }

    /// <summary>The stored row's LastModified when the form was loaded (empty when the index had no row); a mismatch at save means someone else saved first.</summary>
    [RuleHiddenComponent(Order = 50)]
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
/// <param name="SuggestionDidYouMeanBelow">Stored Did you mean hit threshold; null uses appsettings.</param>
/// <param name="TypoEnabled">Stored typo tolerance switch; null uses appsettings.</param>
/// <param name="TypoMinWordLength">Stored typo minimum word length; null uses appsettings.</param>
/// <param name="TypoTwoEditMinLength">Stored typo two-edit minimum length; null uses appsettings.</param>
/// <param name="TypoWeight">Stored typo correction weight; null uses appsettings.</param>
/// <param name="LastModified">Last change, the concurrency token; null for an index without a row.</param>
internal sealed record StoredIndexSettings(
    string? FieldWeights,
    double? SynonymWeight,
    int? SynonymMaxExpansions,
    double? RuleMaxBoostFactor,
    int? FacetValuesPerDimension,
    int? SuggestionMaxResults,
    int? SuggestionMinInputLength,
    int? SuggestionDidYouMeanBelow,
    bool? TypoEnabled,
    int? TypoMinWordLength,
    int? TypoTwoEditMinLength,
    double? TypoWeight,
    DateTime? LastModified)
{
    /// <summary>Stored ranking method identifier; null uses the standard ranking.</summary>
    public string? RankingMethod { get; init; }

    /// <summary>Stored natural-language filters switch; null is off.</summary>
    public bool? NaturalLanguageFilters { get; init; }

    /// <summary>Stored AI review switch; null is off.</summary>
    public bool? AiReview { get; init; }

    /// <summary>An index without a row: every setting unset.</summary>
    public static StoredIndexSettings None { get; } = new(null, null, null, null, null, null, null, null, null, null, null, null, null);

    /// <summary>Reads the stored values of a row.</summary>
    /// <param name="row">The index's row, or null when it has none.</param>
    /// <returns>Its stored values, or <see cref="None"/>.</returns>
    public static StoredIndexSettings From(IndexSettingsInfo? row) => row is null
        ? None
        : new(
            row.FieldWeights,
            row.SynonymWeight,
            row.SynonymMaxExpansions,
            row.RuleMaxBoostFactor,
            row.FacetValuesPerDimension,
            row.SuggestionMaxResults,
            row.SuggestionMinInputLength,
            row.SuggestionDidYouMeanBelow,
            row.TypoEnabled,
            row.TypoMinWordLength,
            row.TypoTwoEditMinLength,
            row.TypoWeight,
            row.LastModified)
        {
            RankingMethod = row.RankingMethod,
            NaturalLanguageFilters = row.NaturalLanguageFilters,
            AiReview = row.AiReview,
        };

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
        row.SuggestionDidYouMeanBelow = SuggestionDidYouMeanBelow;
        row.TypoEnabled = TypoEnabled;
        row.TypoMinWordLength = TypoMinWordLength;
        row.TypoTwoEditMinLength = TypoTwoEditMinLength;
        row.TypoWeight = TypoWeight;
        row.RankingMethod = RankingMethod;
        row.NaturalLanguageFilters = NaturalLanguageFilters;
        row.AiReview = AiReview;
    }
}

/// <summary>Maps between <see cref="StoredIndexSettings"/> and <see cref="IndexSettingsEditModel"/>, and validates an edit with the stored-value rules and the index's fields.</summary>
internal static class IndexSettingsEditMapping
{
    /// <summary>Shown when field weights are changed while the index exposes no fields to check them against.</summary>
    public static string RebuildMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.fieldweights.rebuild");

    /// <summary>Typo tolerance option value that stores NULL (the appsettings default).</summary>
    public const string TypoDefault = "default";

    /// <summary>Typo tolerance option value that stores on.</summary>
    public const string TypoOn = "on";

    /// <summary>Typo tolerance option value that stores off.</summary>
    public const string TypoOff = "off";

    /// <summary>Error path of the typo tolerance options (the stored switch itself has no check).</summary>
    public const string TypoEnabledPath = "typoEnabled";

    /// <summary>Shown when the posted typo tolerance value is none of the options' values.</summary>
    public static string TypoEnabledMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.typoenabled.unknown");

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
        SuggestionDidYouMeanBelow = stored.SuggestionDidYouMeanBelow,
        TypoEnabled = stored.TypoEnabled switch { true => TypoOn, false => TypoOff, null => TypoDefault },
        TypoMinWordLength = stored.TypoMinWordLength,
        TypoTwoEditMinLength = stored.TypoTwoEditMinLength,
        TypoWeight = ToDecimal(stored.TypoWeight),
        RankingMethod = stored.RankingMethod,
        NaturalLanguageFilters = stored.NaturalLanguageFilters == true,
        AiReview = stored.AiReview == true,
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
    /// <param name="typoDefaults">Appsettings typo defaults, which stand in for an empty typo length when the pair is checked.</param>
    /// <param name="isRankingMethod">Whether a ranking method identifier is registered; null checks only its length.</param>
    /// <returns>Every error, each with the serializer path of its setting; empty when the edit can be saved.</returns>
    public static IReadOnlyList<RuleError> Validate(
        IndexSettingsEditModel model,
        StoredIndexSettings stored,
        IndexFieldCatalogResult catalog,
        SuiteTyposOptions typoDefaults,
        Func<string, bool>? isRankingMethod = null)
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
        Add(model.SuggestionDidYouMeanBelow is { } didYouMeanBelow ? IndexSettingsSerializer.CheckSuggestionDidYouMeanBelow(didYouMeanBelow) : null);

        // The option's value is posted by the client, so anything but its three values is refused.
        Add(model.TypoEnabled is TypoDefault or TypoOn or TypoOff ? null : new RuleError(TypoEnabledPath, TypoEnabledMessage));
        errors.AddRange(TypoLengthErrors(model.TypoMinWordLength, model.TypoTwoEditMinLength, typoDefaults));
        Add(model.TypoWeight is { } typoWeight ? IndexSettingsSerializer.CheckTypoWeight((double)typoWeight) : null);
        Add(string.IsNullOrEmpty(model.RankingMethod) ? null : IndexSettingsSerializer.CheckRankingMethod(model.RankingMethod, isRankingMethod));
        return errors;
    }

    /// <summary>
    /// Checks the typo lengths the way the settings provider reads them back, so no saved pair is one it would discard:
    /// each length in range, and the minimum word length at most the two-edit length, an empty one standing for its appsettings default.
    /// </summary>
    /// <param name="minWordLength">Submitted minimum word length, or null.</param>
    /// <param name="twoEditMinLength">Submitted two-edit minimum length, or null.</param>
    /// <param name="typoDefaults">Appsettings typo defaults.</param>
    /// <returns>
    /// The errors; a conflicting pair is reported once, on the two-edit length when it was submitted, else on the minimum word length.
    /// </returns>
    private static IEnumerable<RuleError> TypoLengthErrors(int? minWordLength, int? twoEditMinLength, SuiteTyposOptions typoDefaults)
    {
        var minError = minWordLength is { } min ? IndexSettingsSerializer.CheckTypoMinWordLength(min) : null;
        if (minError is not null)
        {
            yield return minError;
        }

        // An out-of-range minimum would be dropped at read time, so the two-edit length is checked against the default then.
        int effectiveMin = minWordLength is { } validMin && minError is null ? validMin : typoDefaults.MinWordLength;
        if (twoEditMinLength is { } twoEdit)
        {
            if (IndexSettingsSerializer.CheckTypoTwoEditMinLength(twoEdit, effectiveMin) is { } twoEditError)
            {
                yield return twoEditError;
            }
        }
        else if (minWordLength is { } savedMin && minError is null && savedMin > typoDefaults.TwoEditMinLength)
        {
            yield return new RuleError(
                IndexSettingsSerializer.TypoMinWordLengthPath,
                LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.typominwordlength.abovetwoedit", typoDefaults.TwoEditMinLength.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>The typo tolerance options in the format of Kentico's radio group: one "value;label" per line.</summary>
    /// <param name="siteDefault">The appsettings typo tolerance default, which the first option names.</param>
    /// <returns>The site default, On and Off.</returns>
    public static string TypoOptions(bool siteDefault) => string.Join(
        Environment.NewLine,
        $"{TypoDefault};{(siteDefault ? LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.typoenabled.defaulton") : LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.typoenabled.defaultoff"))}",
        $"{TypoOn};{LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.typoenabled.on")}",
        $"{TypoOff};{LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.typoenabled.off")}");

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
            .Select(weight => new RuleError($"{IndexSettingsSerializer.FieldWeightsPath}.{weight.Key}", LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.fieldweights.unknownfield", weight.Key)))];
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
            model.SuggestionDidYouMeanBelow,
            model.TypoEnabled switch { TypoOn => true, TypoOff => false, _ => null },
            model.TypoMinWordLength,
            model.TypoTwoEditMinLength,
            (double?)model.TypoWeight,
            null)
        {
            RankingMethod = string.IsNullOrEmpty(model.RankingMethod) ? null : model.RankingMethod,
            // Unchecked stores NULL, the off state an index without a row has.
            NaturalLanguageFilters = model.NaturalLanguageFilters ? true : null,
            AiReview = model.AiReview ? true : null,
        };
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
        IndexSettingsSerializer.SuggestionDidYouMeanBelowPath => nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow),
        TypoEnabledPath => nameof(IndexSettingsEditModel.TypoEnabled),
        IndexSettingsSerializer.TypoMinWordLengthPath => nameof(IndexSettingsEditModel.TypoMinWordLength),
        IndexSettingsSerializer.TypoTwoEditMinLengthPath => nameof(IndexSettingsEditModel.TypoTwoEditMinLength),
        IndexSettingsSerializer.TypoWeightPath => nameof(IndexSettingsEditModel.TypoWeight),
        IndexSettingsSerializer.RankingMethodPath => nameof(IndexSettingsEditModel.RankingMethod),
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
                if (error.Code == ValidationTexts.DuplicateField.Code)
                {
                    duplicatesSeen.TryGetValue(name, out int seen);
                    duplicatesSeen[name] = seen + 1;
                    occurrence = seen + 1;
                }

                row = occurrence < occurrences.Count ? occurrences[occurrence] : -1;
            }

            return row >= 0 && row < names.Count ? LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.fieldweights.row", row + 1, names[row], LuceneSuiteAdminResources.Message(error)) : LuceneSuiteAdminResources.Message(error);
        }));
    }

    /// <summary>The appsettings field defaults as marketers read them, e.g. "Title (2), Content (1)".</summary>
    /// <param name="options">Suite options.</param>
    /// <param name="indexName">Index whose <see cref="SuiteSearchOptions.SearchFields"/> entry is described (case-insensitive).</param>
    /// <returns>The fields with their weights in configured order, or "none configured".</returns>
    public static string DefaultFieldsText(SuiteSearchOptions options, string indexName) =>
        options.SearchFields.TryGetValue(indexName, out var fields) && fields.Count > 0
            ? string.Join(", ", fields.Select(field => string.Create(CultureInfo.InvariantCulture, $"{field.Key} ({field.Value})")))
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.fieldweights.noneconfigured");

    /// <summary>
    /// The explanation of each number setting, by model property name: what it does, and that empty uses the site default, which it names;
    /// for example "The most suggestions listed under the search box. Leave empty to use the site default (8).".
    /// </summary>
    /// <param name="defaults">Suite options.</param>
    /// <returns>The explanation and the appsettings default by model property name.</returns>
    public static IReadOnlyDictionary<string, (string Explanation, IFormattable SiteDefault)> NumberSettings(SuiteSearchOptions defaults) =>
        new Dictionary<string, (string, IFormattable)>
        {
            [nameof(IndexSettingsEditModel.TypoMinWordLength)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.typominwordlength.explanation", NumberText(defaults.Typos.MinWordLength)), defaults.Typos.MinWordLength),
            [nameof(IndexSettingsEditModel.TypoTwoEditMinLength)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.typotwoeditminlength.explanation", NumberText(defaults.Typos.TwoEditMinLength)), defaults.Typos.TwoEditMinLength),
            [nameof(IndexSettingsEditModel.TypoWeight)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.typoweight.explanation", NumberText(defaults.Typos.Weight)), defaults.Typos.Weight),
            [nameof(IndexSettingsEditModel.SynonymWeight)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.synonymweight.explanation", NumberText(defaults.Synonyms.Weight)), defaults.Synonyms.Weight),
            [nameof(IndexSettingsEditModel.SynonymMaxExpansions)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.synonymmaxexpansions.explanation", NumberText(defaults.Synonyms.MaxExpansions)), defaults.Synonyms.MaxExpansions),
            [nameof(IndexSettingsEditModel.RuleMaxBoostFactor)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.rulemaxboostfactor.explanation", NumberText(defaults.Rules.MaxBoostFactor)), defaults.Rules.MaxBoostFactor),
            [nameof(IndexSettingsEditModel.SuggestionMaxResults)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.suggestionmaxresults.explanation", NumberText(defaults.Suggestions.MaxResults)), defaults.Suggestions.MaxResults),
            [nameof(IndexSettingsEditModel.SuggestionMinInputLength)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.suggestionmininputlength.explanation", NumberText(defaults.Suggestions.MinInputLength)), defaults.Suggestions.MinInputLength),
            [nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.suggestiondidyoumeanbelow.explanation", NumberText(defaults.Suggestions.DidYouMeanBelow)), defaults.Suggestions.DidYouMeanBelow),
            [nameof(IndexSettingsEditModel.FacetValuesPerDimension)] = (LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.facetvaluesperdimension.explanation", NumberText(defaults.FacetValuesPerDimension)), defaults.FacetValuesPerDimension),
        };

    /// <summary>A default as the form shows it.</summary>
    /// <param name="value">The appsettings default.</param>
    /// <returns>The invariant number, e.g. "0.8".</returns>
    public static string NumberText(IFormattable value) => value.ToString(null, CultureInfo.InvariantCulture);

    /// <summary>The explanation of the field weights: what the weights, the order and the first field do, and the site defaults.</summary>
    /// <param name="options">Suite options.</param>
    /// <param name="indexName">Index the editor edits.</param>
    /// <returns>The explanation naming the appsettings fields.</returns>
    public static string FieldWeightsExplanation(SuiteSearchOptions options, string indexName) =>
        LuceneSuiteAdminResources.Format("lucenesuite.admin.settings.field.fieldweights.explanation", DefaultFieldsText(options, indexName));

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
