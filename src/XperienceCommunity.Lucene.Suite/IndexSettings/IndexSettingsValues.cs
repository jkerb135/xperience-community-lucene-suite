namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>Tuning values that override an index's settings, each optional: a saved settings row's values, or an A/B test variant's.</summary>
/// <param name="FieldWeights">Field weights JSON (an object of field name to weight), or null to keep the underlying ones.</param>
/// <param name="SynonymWeight">Score weight of a synonym variant, or null.</param>
/// <param name="SynonymMaxExpansions">Most synonym variants per search, or null.</param>
/// <param name="RuleMaxBoostFactor">Score multiplier of a +100 rule boost, or null.</param>
/// <param name="FacetValuesPerDimension">Most values returned per facet dimension, or null.</param>
/// <param name="SuggestionMaxResults">Most suggestions returned by default, or null.</param>
/// <param name="SuggestionMinInputLength">Shortest input that gets suggestions, or null.</param>
/// <param name="SuggestionDidYouMeanBelow">Hit count below which a search gets a "Did you mean" correction, or null.</param>
/// <param name="TypoEnabled">Whether typo tolerance is on, or null.</param>
/// <param name="TypoMinWordLength">Shortest corrected word, or null.</param>
/// <param name="TypoTwoEditMinLength">Shortest word corrected within two edits, or null.</param>
/// <param name="TypoWeight">Score weight of the corrected variant, or null.</param>
/// <param name="RankingMethod">Identifier of the ranking method searches use, or null to keep the underlying one.</param>
internal sealed record IndexSettingsValues(
    string? FieldWeights = null,
    double? SynonymWeight = null,
    int? SynonymMaxExpansions = null,
    double? RuleMaxBoostFactor = null,
    int? FacetValuesPerDimension = null,
    int? SuggestionMaxResults = null,
    int? SuggestionMinInputLength = null,
    int? SuggestionDidYouMeanBelow = null,
    bool? TypoEnabled = null,
    int? TypoMinWordLength = null,
    int? TypoTwoEditMinLength = null,
    double? TypoWeight = null,
    string? RankingMethod = null)
{
    /// <summary>The values of a saved settings row.</summary>
    /// <param name="row">The row.</param>
    /// <returns>Its values; the index name and bookkeeping columns are not part of them.</returns>
    public static IndexSettingsValues From(IndexSettingsInfo row) => new(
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
        row.RankingMethod);
}
