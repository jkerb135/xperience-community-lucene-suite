using System.Collections.Concurrent;

using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>Resolves the effective settings of an index (saved value, else appsettings) through Kentico's cache, which any settings change clears (web farms included).</summary>
/// <param name="rows">Kentico provider of index settings rows.</param>
/// <param name="cache">Kentico progressive cache.</param>
/// <param name="options">Suite options; supply the defaults and the cache duration.</param>
/// <param name="timeProvider">Clock of the warning throttles.</param>
/// <param name="logger">Receives the invalid-value and read-failure warnings.</param>
internal class IndexSettingsProvider(
    IInfoProvider<IndexSettingsInfo> rows,
    IProgressiveCache cache,
    IOptions<SuiteSearchOptions> options,
    TimeProvider timeProvider,
    ILogger<IndexSettingsProvider> logger)
{
    // Static so the override follows the async flow, not the provider instance; each flow (request, task) sees only the overrides it set itself.
    private static readonly AsyncLocal<SettingsOverride?> Override = new();

    private readonly ConcurrentDictionary<string, LogThrottle> invalidThrottles = new(StringComparer.OrdinalIgnoreCase);
    private readonly LogThrottle failureThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>Returns the effective settings of <paramref name="indexName"/>; reads the database on a cache miss.</summary>
    /// <param name="indexName">Index whose settings are resolved (case-insensitive).</param>
    /// <returns>
    /// The merged settings; exactly the appsettings values when the index has no row. Invalid saved values are logged at most once a minute per index.
    /// Inside a <see cref="UseOverride"/> scope for this index, the scope's override is applied to them.
    /// </returns>
    /// <exception cref="Exception">Database or cache failures propagate; use <see cref="GetOrDefaults"/> on request paths.</exception>
    public virtual EffectiveIndexSettings Get(string indexName) =>
        // The override is applied to the cached value on the way out, so the cache only ever holds saved settings.
        WithOverride(indexName, cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{IndexSettingsInfo.OBJECT_TYPE}|all");
                return Load(indexName);
            },
            new CacheSettings(options.Value.IndexSettings.CacheMinutes, "lucenesuite", "indexsettings", indexName.ToLowerInvariant())));

    /// <summary>
    /// The query tester's draft: a <see cref="UseOverride"/> scope with <paramref name="weights"/> as the field weights and <paramref name="typoEnabled"/>
    /// as whether typo tolerance is on, each only when given. Every other setting stays as saved or defaulted.
    /// </summary>
    /// <param name="indexName">Index the draft applies to (case-insensitive).</param>
    /// <param name="weights">Draft fields and weights, highest priority first, or null to keep the saved ones; not validated here.</param>
    /// <param name="typoEnabled">Forces typo tolerance on or off, or null to keep the saved state.</param>
    /// <returns>A scope whose disposal restores what the flow read before (an enclosing draft, or the saved settings).</returns>
    internal static IDisposable UseDraft(string indexName, IReadOnlyList<KeyValuePair<string, float>>? weights = null, bool? typoEnabled = null) =>
        UseOverride(indexName, settings => settings with
        {
            FieldWeights = weights ?? settings.FieldWeights,
            Typos = typoEnabled is { } enabled ? settings.Typos with { Enabled = enabled } : settings.Typos,
        });

    /// <summary>
    /// Makes the current async flow read <paramref name="apply"/>'s result instead of the effective settings of <paramref name="indexName"/> until the
    /// scope is disposed, so one search runs with other settings (an A/B test variant's, a query tester draft). The scope replaces an enclosing one.
    /// Other indexes and other flows are unaffected, and the cache is never written.
    /// </summary>
    /// <param name="indexName">Index the override applies to (case-insensitive).</param>
    /// <param name="apply">Returns the settings to use given the saved (or default) ones; must not throw.</param>
    /// <returns>A scope whose disposal restores what the flow read before (an enclosing override, or the saved settings).</returns>
    internal static IDisposable UseOverride(string indexName, Func<EffectiveIndexSettings, EffectiveIndexSettings> apply)
    {
        var previous = Override.Value;
        Override.Value = new SettingsOverride(indexName, apply);
        return new OverrideScope(previous);
    }

    /// <summary>Returns the effective settings of <paramref name="indexName"/>, or the appsettings defaults when they cannot be read, so a settings failure never fails a search or suggestion.</summary>
    /// <param name="indexName">Index whose settings are resolved.</param>
    /// <returns>The effective settings, or <see cref="EffectiveIndexSettings.Defaults"/> after a failure (logged as a warning at most once a minute); either way with the flow's override for this index, if any.</returns>
    public EffectiveIndexSettings GetOrDefaults(string indexName)
    {
        try
        {
            return Get(indexName);
        }
        catch (Exception exception)
        {
            if (failureThrottle.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite could not read index settings for {Index}; using appsettings defaults (further failures suppressed for a minute).", indexName);
            }

            return WithOverride(indexName, EffectiveIndexSettings.Defaults(options.Value, indexName));
        }
    }

    /// <summary>Applies the current flow's override to <paramref name="settings"/> when it targets <paramref name="indexName"/>.</summary>
    /// <param name="indexName">Index the settings belong to.</param>
    /// <param name="settings">Saved (or default) effective settings.</param>
    /// <returns>The overridden settings, or <paramref name="settings"/> unchanged when no override applies.</returns>
    private static EffectiveIndexSettings WithOverride(string indexName, EffectiveIndexSettings settings) =>
        Override.Value is { } current && string.Equals(current.IndexName, indexName, StringComparison.OrdinalIgnoreCase) ? current.Apply(settings) : settings;

    /// <summary>Merges a saved row over the appsettings defaults, one setting at a time.</summary>
    /// <param name="row">The index's saved row, or null when it has none.</param>
    /// <param name="options">Suite options supplying the defaults.</param>
    /// <param name="indexName">Index the settings belong to.</param>
    /// <returns>The effective settings and the error paths of the saved values that were invalid and replaced by their default.</returns>
    internal static (EffectiveIndexSettings Settings, IReadOnlyList<string> Invalid) Merge(IndexSettingsInfo? row, SuiteSearchOptions options, string indexName)
    {
        var (settings, invalid) = Merge(row is null ? null : IndexSettingsValues.From(row), EffectiveIndexSettings.Defaults(options, indexName));

        // Natural-language filters and AI review have no appsettings default: only the index's own row turns them on.
        return (settings with { NaturalLanguageFilters = row?.NaturalLanguageFilters == true, AiReview = row?.AiReview == true }, invalid);
    }

    /// <summary>Merges override values over underlying settings, one setting at a time.</summary>
    /// <param name="row">The values that override, or null for none.</param>
    /// <param name="defaults">The underlying settings: the appsettings defaults for a saved row, the index's settings for a test variant.</param>
    /// <returns>The merged settings and the error paths of the values that were invalid and replaced by the underlying ones.</returns>
    internal static (EffectiveIndexSettings Settings, IReadOnlyList<string> Invalid) Merge(IndexSettingsValues? row, EffectiveIndexSettings defaults)
    {
        if (row is null)
        {
            return (defaults, []);
        }

        var invalid = new List<string>();

        // Each setting stands alone: an invalid value falls back to its own default and leaves the other saved values in force.
        T Pick<T>(T? saved, T fallback, Func<T, RuleError?> check, string path)
            where T : struct
        {
            if (saved is not { } value)
            {
                return fallback;
            }

            if (check(value) is null)
            {
                return value;
            }

            invalid.Add(path);
            return fallback;
        }

        // A saved field list replaces the appsettings list for that index; fields only in appsettings are not searched.
        var fieldWeights = defaults.FieldWeights;
        if (!string.IsNullOrWhiteSpace(row.FieldWeights))
        {
            var parsed = IndexSettingsSerializer.ParseFieldWeights(row.FieldWeights);
            if (parsed.Weights is { } weights)
            {
                fieldWeights = weights;
            }
            else
            {
                invalid.Add(IndexSettingsSerializer.FieldWeightsPath);
            }
        }

        var settings = new EffectiveIndexSettings(
            fieldWeights,
            Pick(row.SynonymWeight, defaults.SynonymWeight, IndexSettingsSerializer.CheckSynonymWeight, IndexSettingsSerializer.SynonymWeightPath),
            Pick(row.SynonymMaxExpansions, defaults.SynonymMaxExpansions, IndexSettingsSerializer.CheckSynonymMaxExpansions, IndexSettingsSerializer.SynonymMaxExpansionsPath),
            Pick(row.RuleMaxBoostFactor, defaults.RuleMaxBoostFactor, IndexSettingsSerializer.CheckRuleMaxBoostFactor, IndexSettingsSerializer.RuleMaxBoostFactorPath),
            Pick(row.FacetValuesPerDimension, defaults.FacetValuesPerDimension, IndexSettingsSerializer.CheckFacetValuesPerDimension, IndexSettingsSerializer.FacetValuesPerDimensionPath),
            Pick(row.SuggestionMaxResults, defaults.SuggestionMaxResults, IndexSettingsSerializer.CheckSuggestionMaxResults, IndexSettingsSerializer.SuggestionMaxResultsPath),
            Pick(row.SuggestionMinInputLength, defaults.SuggestionMinInputLength, IndexSettingsSerializer.CheckSuggestionMinInputLength, IndexSettingsSerializer.SuggestionMinInputLengthPath),
            Pick(row.SuggestionDidYouMeanBelow, defaults.SuggestionDidYouMeanBelow, IndexSettingsSerializer.CheckSuggestionDidYouMeanBelow, IndexSettingsSerializer.SuggestionDidYouMeanBelowPath),
            MergeTypos(row, defaults.Typos, invalid))
        {
            RankingMethod = defaults.RankingMethod,
            NaturalLanguageFilters = defaults.NaturalLanguageFilters,
            AiReview = defaults.AiReview,
        };

        // Whether the method is registered is checked when a search ranks with it, which then falls back to the standard ranking.
        if (row.RankingMethod is { } rankingMethod)
        {
            if (IndexSettingsSerializer.CheckRankingMethod(rankingMethod) is null)
            {
                settings = settings with { RankingMethod = rankingMethod };
            }
            else
            {
                invalid.Add(IndexSettingsSerializer.RankingMethodPath);
            }
        }

        return (settings, invalid);
    }

    /// <summary>Merges the saved typo settings of a row over the appsettings defaults, one setting at a time.</summary>
    /// <param name="row">The overriding values.</param>
    /// <param name="defaults">Underlying typo settings (consistent: appsettings are validated at startup, an index's settings by this merge).</param>
    /// <param name="invalid">Receives the error path of each saved value that was invalid and replaced by its default.</param>
    /// <returns>The effective typo settings; the two-edit length is never below the minimum word length.</returns>
    private static TypoSettings MergeTypos(IndexSettingsValues row, TypoSettings defaults, List<string> invalid)
    {
        int minWordLength = defaults.MinWordLength;
        bool minSaved = false;
        if (row.TypoMinWordLength is { } savedMin)
        {
            if (IndexSettingsSerializer.CheckTypoMinWordLength(savedMin) is null)
            {
                (minWordLength, minSaved) = (savedMin, true);
            }
            else
            {
                invalid.Add(IndexSettingsSerializer.TypoMinWordLengthPath);
            }
        }

        // The two-edit length is checked against the effective minimum; when the pair conflicts, the saved two-edit length falls back first.
        int twoEditMinLength = defaults.TwoEditMinLength;
        if (row.TypoTwoEditMinLength is { } savedTwoEdit)
        {
            if (IndexSettingsSerializer.CheckTypoTwoEditMinLength(savedTwoEdit, minWordLength) is null)
            {
                twoEditMinLength = savedTwoEdit;
            }
            else
            {
                invalid.Add(IndexSettingsSerializer.TypoTwoEditMinLengthPath);
            }
        }

        // A saved minimum above the default two-edit length cannot stand with it, so the minimum falls back too.
        if (minSaved && twoEditMinLength < minWordLength)
        {
            invalid.Add(IndexSettingsSerializer.TypoMinWordLengthPath);
            minWordLength = defaults.MinWordLength;
        }

        double weight = defaults.Weight;
        if (row.TypoWeight is { } savedWeight)
        {
            if (IndexSettingsSerializer.CheckTypoWeight(savedWeight) is null)
            {
                weight = savedWeight;
            }
            else
            {
                invalid.Add(IndexSettingsSerializer.TypoWeightPath);
            }
        }

        return new TypoSettings(row.TypoEnabled ?? defaults.Enabled, minWordLength, twoEditMinLength, weight, defaults.MaxCandidatesPerWord);
    }

    /// <summary>Reads the index's row from the database and merges it over the defaults.</summary>
    /// <param name="indexName">Index whose row is read.</param>
    /// <returns>The effective settings; invalid saved values are logged by setting name, never by value.</returns>
    private EffectiveIndexSettings Load(string indexName)
    {
        var row = rows.Get()
            .WhereEquals(nameof(IndexSettingsInfo.IndexName), indexName)
            .TopN(1)
            .FirstOrDefault();
        var (settings, invalid) = Merge(row, options.Value, indexName);
        if (invalid.Count > 0 && invalidThrottles.GetOrAdd(indexName, _ => new LogThrottle(timeProvider, TimeSpan.FromMinutes(1))).ShouldLog())
        {
            logger.LogWarning("Lucene Suite ignored invalid index settings on index {Index} and used the appsettings defaults for: {Settings}.", indexName, string.Join(", ", invalid));
        }

        return settings;
    }

    /// <summary>Settings one async flow reads for one index instead of the saved ones.</summary>
    /// <param name="IndexName">Index the override applies to.</param>
    /// <param name="Apply">Returns the settings to use given the saved (or default) ones.</param>
    private sealed record SettingsOverride(string IndexName, Func<EffectiveIndexSettings, EffectiveIndexSettings> Apply);

    /// <summary>Restores the flow's previous override when disposed; disposing twice has no further effect.</summary>
    /// <param name="previous">The override in force before the scope began, or null.</param>
    private sealed class OverrideScope(SettingsOverride? previous) : IDisposable
    {
        private bool disposed;

        /// <summary>Restores the previous override (or none) for the current flow.</summary>
        public void Dispose()
        {
            if (!disposed)
            {
                Override.Value = previous;
                disposed = true;
            }
        }
    }
}
