namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>Allowed ranges of saved index settings, enforced by <see cref="IndexSettingsSerializer"/>; they match the appsettings ranges where those exist.</summary>
internal static class IndexSettingsLimits
{
    /// <summary>Most entries in a field weight list.</summary>
    public const int FieldWeights = 50;

    /// <summary>Most characters in a field name.</summary>
    public const int FieldNameLength = 200;

    /// <summary>Largest field weight (exclusive lower bound is 0).</summary>
    public const double MaxFieldWeight = 100;

    /// <summary>Largest synonym weight (exclusive lower bound is 0).</summary>
    public const double MaxSynonymWeight = 1;

    /// <summary>Fewest synonym variants per search.</summary>
    public const int MinSynonymMaxExpansions = 1;

    /// <summary>Most synonym variants per search.</summary>
    public const int MaxSynonymMaxExpansions = 50;

    /// <summary>Exclusive lower bound of the rule max boost factor.</summary>
    public const double MinRuleMaxBoostFactor = 1;

    /// <summary>Largest rule max boost factor.</summary>
    public const double MaxRuleMaxBoostFactor = 1000;

    /// <summary>Fewest values per facet dimension.</summary>
    public const int MinFacetValuesPerDimension = 1;

    /// <summary>Most values per facet dimension; applies to saved values only.</summary>
    public const int MaxFacetValuesPerDimension = 100;

    /// <summary>Fewest default suggestions.</summary>
    public const int MinSuggestionMaxResults = 1;

    /// <summary>Most default suggestions; equal to the largest accepted <c>maxResults</c>.</summary>
    public const int MaxSuggestionMaxResults = Suggestions.ISuiteSuggestions.MaxResultsLimit;

    /// <summary>Shortest allowed suggestion input length setting.</summary>
    public const int MinSuggestionMinInputLength = 1;

    /// <summary>Longest allowed suggestion input length setting.</summary>
    public const int MaxSuggestionMinInputLength = 20;

    /// <summary>Smallest "Did you mean below" hit threshold; 0 turns Did you mean off.</summary>
    public const int MinSuggestionDidYouMeanBelow = 0;

    /// <summary>Largest "Did you mean below" hit threshold.</summary>
    public const int MaxSuggestionDidYouMeanBelow = 1000;

    /// <summary>Smallest typo minimum word length.</summary>
    public const int MinTypoMinWordLength = 3;

    /// <summary>Largest typo minimum word length.</summary>
    public const int MaxTypoMinWordLength = 20;

    /// <summary>Largest typo two-edit minimum length; the smallest is the effective typo minimum word length.</summary>
    public const int MaxTypoTwoEditMinLength = 30;

    /// <summary>Largest typo variant weight (exclusive lower bound is 0).</summary>
    public const double MaxTypoWeight = 1;

    /// <summary>Fewest dictionary terms examined per word and field; applies to appsettings only.</summary>
    public const int MinTypoMaxCandidatesPerWord = 1;

    /// <summary>Most dictionary terms examined per word and field; applies to appsettings only.</summary>
    public const int MaxTypoMaxCandidatesPerWord = 500;
}
