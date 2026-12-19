using CMS.Websites;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>Rejects settings that would break searches or skew or lose data; each failure names its configuration key.</summary>
internal sealed class SuiteSearchOptionsValidator : IValidateOptions<SuiteSearchOptions>
{
    private const string Prefix = SuiteSearchOptions.SectionName + ":Analytics:";

    public ValidateOptionsResult Validate(string? name, SuiteSearchOptions options)
    {
        var a = options.Analytics;
        var failures = new List<string>();

        void Positive(TimeSpan value, string key)
        {
            if (value <= TimeSpan.Zero)
            {
                failures.Add($"{Prefix}{key} must be positive (was {value}).");
            }
        }

        void AtLeastOne(int value, string key)
        {
            if (value < 1)
            {
                failures.Add($"{Prefix}{key} must be at least 1 (was {value}).");
            }
        }

        AtLeastOne(a.QueueCapacity, nameof(a.QueueCapacity));
        AtLeastOne(a.BatchSize, nameof(a.BatchSize));
        Positive(a.FlushInterval, nameof(a.FlushInterval));
        Positive(a.SegmentBudget, nameof(a.SegmentBudget));
        AtLeastOne(a.MinSegmentRowSearches, nameof(a.MinSegmentRowSearches));

        Positive(a.Merge.TextChangeWindow, "Merge:" + nameof(a.Merge.TextChangeWindow));
        AtLeastOne(a.Merge.TypoOneEditMinLength, "Merge:" + nameof(a.Merge.TypoOneEditMinLength));
        if (a.Merge.TypoTwoEditMinLength <= a.Merge.TypoOneEditMinLength)
        {
            failures.Add($"{Prefix}Merge:{nameof(a.Merge.TypoTwoEditMinLength)} must be greater than Merge:{nameof(a.Merge.TypoOneEditMinLength)} (was {a.Merge.TypoTwoEditMinLength} ≤ {a.Merge.TypoOneEditMinLength}).");
        }

        // Negated so NaN fails too.
        if (!(a.Merge.DeepBackspaceRatio > 0 && a.Merge.DeepBackspaceRatio < 1))
        {
            failures.Add($"{Prefix}Merge:{nameof(a.Merge.DeepBackspaceRatio)} must be between 0 and 1, exclusive (was {a.Merge.DeepBackspaceRatio}).");
        }

        Positive(a.Attribution.AttributionWindow, "Attribution:" + nameof(a.Attribution.AttributionWindow));
        Positive(a.Job.RollupInterval, "Job:" + nameof(a.Job.RollupInterval));
        AtLeastOne(a.Job.MaxDaysPerRun, "Job:" + nameof(a.Job.MaxDaysPerRun));

        // A day becomes rollable after 1 day + 2 × window + flush + margin and stops being rollable once its input window (start − window) leaves raw retention.
        var minimumRaw = TimeSpan.FromDays(1) + (3 * a.Attribution.AttributionWindow) + a.FlushInterval + RollupScheduler.Margin + a.Job.RollupInterval + TimeSpan.FromHours(1);
        if (a.Retention.RawRetention < minimumRaw)
        {
            failures.Add($"{Prefix}Retention:{nameof(a.Retention.RawRetention)} must be at least 1 day + 3 × Attribution:AttributionWindow + FlushInterval + 5 min + Job:RollupInterval + 1 h = {minimumRaw}, so every day stays rollable for at least one run (was {a.Retention.RawRetention}).");
        }

        if (a.Retention.RawHardLimit < a.Retention.RawRetention)
        {
            failures.Add($"{Prefix}Retention:{nameof(a.Retention.RawHardLimit)} must be at least Retention:RawRetention = {a.Retention.RawRetention} (was {a.Retention.RawHardLimit}).");
        }

        if (a.Retention.DailyRetention < TimeSpan.FromDays(1))
        {
            failures.Add($"{Prefix}Retention:{nameof(a.Retention.DailyRetention)} must be at least 1 day (was {a.Retention.DailyRetention}).");
        }

        Positive(a.Retention.SubThresholdPruneAfter, "Retention:" + nameof(a.Retention.SubThresholdPruneAfter));
        AtLeastOne(a.Surfacing.MinSearches, "Surfacing:" + nameof(a.Surfacing.MinSearches));
        AtLeastOne(a.Surfacing.MinDistinctDays, "Surfacing:" + nameof(a.Surfacing.MinDistinctDays));

        var i = a.Insights;
        void Share(double value, string key)
        {
            // Negated so NaN fails too.
            if (!(value >= 0 && value <= 1))
            {
                failures.Add($"{Prefix}Insights:{key} must be between 0 and 1 (was {value}).");
            }
        }

        void Between(int value, int min, int max, string key)
        {
            if (value < min || value > max)
            {
                failures.Add($"{Prefix}Insights:{key} must be between {min} and {max} (was {value}).");
            }
        }

        AtLeastOne(i.MinSearches, "Insights:" + nameof(i.MinSearches));
        Share(i.ContentGapMinNoResultRate, nameof(i.ContentGapMinNoResultRate));
        Share(i.RelevanceMissMaxCtr, nameof(i.RelevanceMissMaxCtr));
        AtLeastOne(i.BuriedMinClickedSearches, "Insights:" + nameof(i.BuriedMinClickedSearches));
        if (!(i.BuriedMinAvgPosition > 1))
        {
            failures.Add($"{Prefix}Insights:{nameof(i.BuriedMinAvgPosition)} must be greater than 1 (was {i.BuriedMinAvgPosition}).");
        }

        AtLeastOne(i.SlowMinP95Ms, "Insights:" + nameof(i.SlowMinP95Ms));
        Share(i.RegressionMinPoints, nameof(i.RegressionMinPoints));
        AtLeastOne(i.MinAffected, "Insights:" + nameof(i.MinAffected));
        Between(i.MaxQueries, 1, 10_000, nameof(i.MaxQueries));
        Between(i.MaxFindings, 1, 1_000, nameof(i.MaxFindings));

        if (options.FacetValuesPerDimension is < IndexSettingsLimits.MinFacetValuesPerDimension or > IndexSettingsLimits.MaxFacetValuesPerDimension)
        {
            failures.Add($"{SuiteSearchOptions.SectionName}:{nameof(options.FacetValuesPerDimension)} must be between {IndexSettingsLimits.MinFacetValuesPerDimension} and {IndexSettingsLimits.MaxFacetValuesPerDimension} (was {options.FacetValuesPerDimension}).");
        }

        const string rules = SuiteSearchOptions.SectionName + ":Rules:";
        if (!(options.Rules.MaxBoostFactor > 1 && options.Rules.MaxBoostFactor <= 1000))
        {
            failures.Add($"{rules}{nameof(options.Rules.MaxBoostFactor)} must be greater than 1 and at most 1000 (was {options.Rules.MaxBoostFactor}).");
        }

        if (options.Rules.CacheMinutes is < 0 or > 1440)
        {
            failures.Add($"{rules}{nameof(options.Rules.CacheMinutes)} must be between 0 and 1440 (was {options.Rules.CacheMinutes}).");
        }

        if (options.Rules.CustomConditionBudget <= TimeSpan.Zero)
        {
            failures.Add($"{rules}{nameof(options.Rules.CustomConditionBudget)} must be greater than zero (was {options.Rules.CustomConditionBudget}).");
        }

        const string assetText = SuiteSearchOptions.SectionName + ":AssetText:";
        if (options.AssetText.MaxBytes < 1)
        {
            failures.Add($"{assetText}{nameof(options.AssetText.MaxBytes)} must be at least 1 (was {options.AssetText.MaxBytes}).");
        }

        if (options.AssetText.MaxCharacters < 1)
        {
            failures.Add($"{assetText}{nameof(options.AssetText.MaxCharacters)} must be at least 1 (was {options.AssetText.MaxCharacters}).");
        }

        if (options.AssetText.MaxDecodedBytes < 1)
        {
            failures.Add($"{assetText}{nameof(options.AssetText.MaxDecodedBytes)} must be at least 1 (was {options.AssetText.MaxDecodedBytes}).");
        }

        if (options.AssetText.Timeout <= TimeSpan.Zero)
        {
            failures.Add($"{assetText}{nameof(options.AssetText.Timeout)} must be greater than zero (was {options.AssetText.Timeout}).");
        }

        const string semantic = SuiteSearchOptions.SectionName + ":Semantic:";
        var semanticOptions = options.Semantic;
        if (semanticOptions.QueryTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{semantic}{nameof(semanticOptions.QueryTimeout)} must be greater than zero (was {semanticOptions.QueryTimeout}).");
        }

        if (semanticOptions.DocumentTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{semantic}{nameof(semanticOptions.DocumentTimeout)} must be greater than zero (was {semanticOptions.DocumentTimeout}).");
        }

        if (semanticOptions.LexicalCandidates < 1)
        {
            failures.Add($"{semantic}{nameof(semanticOptions.LexicalCandidates)} must be at least 1 (was {semanticOptions.LexicalCandidates}).");
        }

        if (semanticOptions.VectorCandidates < 1)
        {
            failures.Add($"{semantic}{nameof(semanticOptions.VectorCandidates)} must be at least 1 (was {semanticOptions.VectorCandidates}).");
        }

        // Negated so NaN fails too.
        if (!(semanticOptions.MinSimilarity >= 0 && semanticOptions.MinSimilarity <= 1))
        {
            failures.Add($"{semantic}{nameof(semanticOptions.MinSimilarity)} must be between 0 and 1 (was {semanticOptions.MinSimilarity}).");
        }

        if (!(semanticOptions.RrfK > 0 && double.IsFinite(semanticOptions.RrfK)))
        {
            failures.Add($"{semantic}{nameof(semanticOptions.RrfK)} must be greater than zero (was {semanticOptions.RrfK}).");
        }

        const string chat = SuiteSearchOptions.SectionName + ":Chat:";
        if (options.Chat.Timeout <= TimeSpan.Zero)
        {
            failures.Add($"{chat}{nameof(options.Chat.Timeout)} must be greater than zero (was {options.Chat.Timeout}).");
        }

        if (options.Chat.NaturalLanguageMinWords < 2)
        {
            failures.Add($"{chat}{nameof(options.Chat.NaturalLanguageMinWords)} must be at least 2 (was {options.Chat.NaturalLanguageMinWords}).");
        }

        if (options.Chat.MaxFilterValues < 1)
        {
            failures.Add($"{chat}{nameof(options.Chat.MaxFilterValues)} must be at least 1 (was {options.Chat.MaxFilterValues}).");
        }

        if (options.Chat.ReviewMaxItems is < 1 or > 100)
        {
            failures.Add($"{chat}{nameof(options.Chat.ReviewMaxItems)} must be between 1 and 100 (was {options.Chat.ReviewMaxItems}).");
        }

        if (options.Chat.MaxSynonymTerms is < 2 or > SynonymLimits.Terms)
        {
            failures.Add($"{chat}{nameof(options.Chat.MaxSynonymTerms)} must be between 2 and {SynonymLimits.Terms} (was {options.Chat.MaxSynonymTerms}).");
        }

        if (options.Chat.ReviewTimeout <= TimeSpan.Zero)
        {
            failures.Add($"{chat}{nameof(options.Chat.ReviewTimeout)} must be greater than zero (was {options.Chat.ReviewTimeout}).");
        }

        const string synonyms = SuiteSearchOptions.SectionName + ":Synonyms:";
        if (!(options.Synonyms.Weight > 0 && options.Synonyms.Weight <= 1))
        {
            failures.Add($"{synonyms}{nameof(options.Synonyms.Weight)} must be greater than 0 and at most 1 (was {options.Synonyms.Weight}).");
        }

        if (options.Synonyms.MaxExpansions is < 1 or > 50)
        {
            failures.Add($"{synonyms}{nameof(options.Synonyms.MaxExpansions)} must be between 1 and 50 (was {options.Synonyms.MaxExpansions}).");
        }

        if (options.Synonyms.CacheMinutes is < 0 or > 1440)
        {
            failures.Add($"{synonyms}{nameof(options.Synonyms.CacheMinutes)} must be between 0 and 1440 (was {options.Synonyms.CacheMinutes}).");
        }

        const string stopwords = SuiteSearchOptions.SectionName + ":Stopwords:";
        if (options.Stopwords.CacheMinutes is < 0 or > 1440)
        {
            failures.Add($"{stopwords}{nameof(options.Stopwords.CacheMinutes)} must be between 0 and 1440 (was {options.Stopwords.CacheMinutes}).");
        }

        const string typos = SuiteSearchOptions.SectionName + ":Typos:";
        var t = options.Typos;
        if (t.MinWordLength is < IndexSettingsLimits.MinTypoMinWordLength or > IndexSettingsLimits.MaxTypoMinWordLength)
        {
            failures.Add($"{typos}{nameof(t.MinWordLength)} must be between {IndexSettingsLimits.MinTypoMinWordLength} and {IndexSettingsLimits.MaxTypoMinWordLength} (was {t.MinWordLength}).");
        }

        if (t.TwoEditMinLength < t.MinWordLength || t.TwoEditMinLength > IndexSettingsLimits.MaxTypoTwoEditMinLength)
        {
            failures.Add($"{typos}{nameof(t.TwoEditMinLength)} must be at least {typos}{nameof(t.MinWordLength)} and at most {IndexSettingsLimits.MaxTypoTwoEditMinLength} (was {t.TwoEditMinLength}).");
        }

        if (!(t.Weight > 0 && t.Weight <= IndexSettingsLimits.MaxTypoWeight))
        {
            failures.Add($"{typos}{nameof(t.Weight)} must be greater than 0 and at most {IndexSettingsLimits.MaxTypoWeight} (was {t.Weight}).");
        }

        if (t.MaxCandidatesPerWord is < IndexSettingsLimits.MinTypoMaxCandidatesPerWord or > IndexSettingsLimits.MaxTypoMaxCandidatesPerWord)
        {
            failures.Add($"{typos}{nameof(t.MaxCandidatesPerWord)} must be between {IndexSettingsLimits.MinTypoMaxCandidatesPerWord} and {IndexSettingsLimits.MaxTypoMaxCandidatesPerWord} (was {t.MaxCandidatesPerWord}).");
        }

        const string indexSettings = SuiteSearchOptions.SectionName + ":IndexSettings:";
        if (options.IndexSettings.CacheMinutes is < 0 or > 1440)
        {
            failures.Add($"{indexSettings}{nameof(options.IndexSettings.CacheMinutes)} must be between 0 and 1440 (was {options.IndexSettings.CacheMinutes}).");
        }

        const string suggestions = SuiteSearchOptions.SectionName + ":Suggestions:";
        var s = options.Suggestions;
        int retentionDays = (int)a.Retention.DailyRetention.TotalDays;
        void Range(int value, int min, int max, string key)
        {
            if (value < min || value > max)
            {
                failures.Add($"{suggestions}{key} must be between {min} and {max} (was {value}).");
            }
        }

        Range(s.WindowDays, 1, Math.Max(1, retentionDays), nameof(s.WindowDays));
        if (!(s.MaxNoResultRate >= 0 && s.MaxNoResultRate <= 1))
        {
            failures.Add($"{suggestions}{nameof(s.MaxNoResultRate)} must be between 0 and 1 (was {s.MaxNoResultRate}).");
        }

        Range(s.MinSearches, 1, int.MaxValue, nameof(s.MinSearches));
        Range(s.MaxCandidates, 1, 20_000, nameof(s.MaxCandidates));
        Range(s.MinInputLength, 1, 20, nameof(s.MinInputLength));
        Range(s.MaxResults, 1, 20, nameof(s.MaxResults));
        Range(s.CacheMinutes, 0, 1440, nameof(s.CacheMinutes));
        Range(s.DidYouMeanBelow, IndexSettingsLimits.MinSuggestionDidYouMeanBelow, IndexSettingsLimits.MaxSuggestionDidYouMeanBelow, nameof(s.DidYouMeanBelow));
        // Each name is compared with the source searches are recorded under, which is never blank and at most the column's length.
        for (int source = 0; source < (s.ExcludedSources?.Length ?? 0); source++)
        {
            if (string.IsNullOrWhiteSpace(s.ExcludedSources![source]) || s.ExcludedSources[source].Trim().Length > SearchEventInfo.EndpointMaxLength)
            {
                failures.Add($"{suggestions}{nameof(s.ExcludedSources)}:{source} must not be blank or longer than {SearchEventInfo.EndpointMaxLength} characters.");
            }
        }

        // The variant cookie is registered at this level, so it must be a level visitors can consent to; None would mean no consent at all.
        int[] cookieLevels = [CookieLevelConstants.SYSTEM, CookieLevelConstants.ESSENTIAL, CookieLevelConstants.EDITOR, CookieLevelConstants.VISITOR, CookieLevelConstants.ALL];
        if (!cookieLevels.Contains(options.Tests.CookieLevel))
        {
            failures.Add($"{SuiteSearchOptions.SectionName}:Tests:{nameof(options.Tests.CookieLevel)} must be one of {CookieLevelConstants.SYSTEM} (System), "
                + $"{CookieLevelConstants.ESSENTIAL} (Essential), {CookieLevelConstants.EDITOR} (Editor), {CookieLevelConstants.VISITOR} (Visitor) or "
                + $"{CookieLevelConstants.ALL} (All) (was {options.Tests.CookieLevel}).");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
