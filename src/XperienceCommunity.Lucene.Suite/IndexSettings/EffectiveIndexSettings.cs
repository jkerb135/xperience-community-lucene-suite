using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>The tuning settings one index searches and suggests with: each is the index's valid saved value, else the appsettings default.</summary>
/// <param name="FieldWeights">Searched fields and their boosts, highest priority first; the first is the item title field. Empty when neither source has any.</param>
/// <param name="SynonymWeight">Score weight of a synonym variant, in (0, 1].</param>
/// <param name="SynonymMaxExpansions">Most synonym variants per search.</param>
/// <param name="RuleMaxBoostFactor">Score multiplier of a +100 rule boost.</param>
/// <param name="FacetValuesPerDimension">Most values returned per facet dimension.</param>
/// <param name="SuggestionMaxResults">Most suggestions returned when the caller does not ask for a number.</param>
/// <param name="SuggestionMinInputLength">Shortest input that gets suggestions.</param>
internal sealed record EffectiveIndexSettings(
    IReadOnlyList<KeyValuePair<string, float>> FieldWeights,
    double SynonymWeight,
    int SynonymMaxExpansions,
    double RuleMaxBoostFactor,
    int FacetValuesPerDimension,
    int SuggestionMaxResults,
    int SuggestionMinInputLength)
{
    /// <summary>Builds the settings of an index from appsettings alone.</summary>
    /// <param name="options">Suite options.</param>
    /// <param name="indexName">Index whose <see cref="SuiteSearchOptions.SearchFields"/> entry supplies the field weights (case-insensitive).</param>
    /// <returns>The appsettings values; empty field weights when the index has no SearchFields entry.</returns>
    public static EffectiveIndexSettings Defaults(SuiteSearchOptions options, string indexName) => new(
        options.SearchFields.TryGetValue(indexName, out var fields) ? [.. fields] : [],
        options.Synonyms.Weight,
        options.Synonyms.MaxExpansions,
        options.Rules.MaxBoostFactor,
        options.FacetValuesPerDimension,
        options.Suggestions.MaxResults,
        options.Suggestions.MinInputLength);
}
