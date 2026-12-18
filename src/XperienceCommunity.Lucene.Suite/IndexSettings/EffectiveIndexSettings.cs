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
/// <param name="SuggestionDidYouMeanBelow">A search with fewer hits than this gets a "Did you mean" correction; 0 never does.</param>
/// <param name="Typos">Typo tolerance of the index.</param>
internal sealed record EffectiveIndexSettings(
    IReadOnlyList<KeyValuePair<string, float>> FieldWeights,
    double SynonymWeight,
    int SynonymMaxExpansions,
    double RuleMaxBoostFactor,
    int FacetValuesPerDimension,
    int SuggestionMaxResults,
    int SuggestionMinInputLength,
    int SuggestionDidYouMeanBelow,
    TypoSettings Typos)
{
    /// <summary>Identifier of the ranking method every search of the index uses; null for the standard ranking.</summary>
    public string? RankingMethod { get; init; }

    /// <summary>Whether sentence-like searches of the index are turned into filter values by the site's chat client; off unless the index's row turns it on.</summary>
    public bool NaturalLanguageFilters { get; init; }

    /// <summary>Whether Search reports offers AI review of the index's searches with the site's chat client; off unless the index's row turns it on.</summary>
    public bool AiReview { get; init; }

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
        options.Suggestions.MinInputLength,
        options.Suggestions.DidYouMeanBelow,
        new TypoSettings(options.Typos.Enabled, options.Typos.MinWordLength, options.Typos.TwoEditMinLength, options.Typos.Weight, options.Typos.MaxCandidatesPerWord));
}

/// <summary>How one index corrects misspelled words: each value is the index's valid saved value, else the appsettings default.</summary>
/// <param name="Enabled">Whether searches also search a typo-corrected variant of the text.</param>
/// <param name="MinWordLength">Shortest typed word (characters) that is corrected.</param>
/// <param name="TwoEditMinLength">Shortest typed word (characters) corrected within two edits instead of one; at least <paramref name="MinWordLength"/>.</param>
/// <param name="Weight">Score weight of the corrected variant, in (0, 1].</param>
/// <param name="MaxCandidatesPerWord">Most dictionary terms examined per word and field (appsettings only).</param>
internal sealed record TypoSettings(bool Enabled, int MinWordLength, int TwoEditMinLength, double Weight, int MaxCandidatesPerWord);
