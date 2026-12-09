using System.Diagnostics;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Search;

internal sealed class SuiteSearchService(
    ILuceneIndexManager indexManager,
    ILuceneSearchService searchService,
    IServiceProvider serviceProvider,
    ISearchQueryFactory queryFactory,
    IndexSettingsProvider indexSettings,
    RuleProvider ruleProvider,
    SynonymProvider synonymProvider,
    StopwordProvider stopwordProvider,
    SuggestionSource suggestions,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider timeProvider,
    ILogger<SuiteSearchService> logger) : ISuiteSearchService
{
    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    private readonly LogThrottle synonymLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    private readonly LogThrottle stopwordLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    private readonly LogThrottle typoLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    private readonly LogThrottle didYouMeanLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    public SuiteSearchResponse Search(SuiteSearchRequest request)
    {
        var stopwatch = Stopwatch.StartNew();
        SearchExecutor.Validate(request);

        var index = indexManager.GetIndex(request.IndexName)
            ?? throw new ArgumentException($"Lucene index '{request.IndexName}' does not exist.", nameof(request));
        var strategy = (ILuceneIndexingStrategy)serviceProvider.GetRequiredService(index.LuceneIndexingStrategyType);
        var facetsConfig = strategy.FacetsConfigFactory();

        var response = SearchWithRules(request, executor => facetsConfig is not null
            ? searchService.UseSearcherWithDrillSideways(index, (searcher, drillSideways) =>
                executor.Search(request, index.LuceneAnalyzer, searcher, drillSideways, facetsConfig))
            : searchService.UseSearcher(index, searcher =>
                executor.Search(request, index.LuceneAnalyzer, searcher)));

        return response with { Elapsed = stopwatch.Elapsed };
    }

    /// <summary>
    /// Expands synonyms, removes stopwords, evaluates rules and runs <paramref name="run"/> with all three (the executor adds the typo-corrected variant);
    /// a failure of any falls back to a plain run.
    /// </summary>
    /// <remarks>Request errors (<see cref="ArgumentException"/>) are not rule or synonym failures and still reach the caller.</remarks>
    internal SuiteSearchResponse SearchWithRules(SuiteSearchRequest request, Func<SearchExecutor, SuiteSearchResponse> run)
    {
        // Read once per request; a read failure falls back to the appsettings defaults.
        var settings = indexSettings.GetOrDefaults(request.IndexName);
        bool synonymsFailed = false;
        var expansion = SynonymExpansion.None;
        if (request.ApplySynonyms && !string.IsNullOrWhiteSpace(request.Query))
        {
            try
            {
                expansion = SynonymEngine.Expand(synonymProvider.GetSynonyms(request.IndexName), request.Query, settings.SynonymMaxExpansions);
            }
            catch (Exception exception)
            {
                WarnSynonyms(exception, "Lucene Suite could not load or expand synonyms for index {Index}; searching the original text only (further failures suppressed for a minute).", request.IndexName);
                synonymsFailed = true;
            }
        }

        // Stopwords run after synonyms, so a synonym still matches the visitor's text ("the matrix") before "the" is removed.
        bool stopwordsFailed = false;
        bool stopwordsApplied = false;
        string? searchText = null;
        StopwordSet? stopwords = null;
        IReadOnlyList<string> removedStopwords = [];
        if (request.ApplyStopwords && !string.IsNullOrWhiteSpace(request.Query))
        {
            try
            {
                stopwords = stopwordProvider.GetStopwords(request.IndexName);
                if (stopwords.Count > 0)
                {
                    var original = StopwordEngine.Remove(stopwords, request.Query);
                    var (stripped, variantsChanged) = RemoveStopwords(stopwords, original.Text, expansion);
                    (searchText, removedStopwords, expansion) = (original.Text, original.Removed, stripped);

                    // The engine returns the text unchanged unless it removed a word, so this is "some searched text changed".
                    stopwordsApplied = original.Removed.Count > 0 || variantsChanged;
                }
            }
            catch (Exception exception)
            {
                WarnStopwords(exception, "Lucene Suite could not load or apply stopwords for index {Index}; searching the full text (further failures suppressed for a minute).", request.IndexName);
                stopwordsFailed = true;
            }
        }

        bool rulesFailed = false;
        RuleOutcome? outcome = null;
        if (request.ApplyRules)
        {
            try
            {
                var rules = ruleProvider.GetRules(request.IndexName);
                outcome = RuleEngine.Evaluate(rules, new RuleInput(
                    request.IndexName,
                    request.Query,
                    request.Facets,
                    new HashSet<string>(request.Contexts, StringComparer.Ordinal),
                    timeProvider.GetUtcNow().UtcDateTime));
            }
            catch (Exception exception)
            {
                Warn(exception, "Lucene Suite could not load or evaluate rules for index {Index}; searching without rules (further failures suppressed for a minute).", request.IndexName);
                rulesFailed = true;
            }
        }

        // The search API is synchronous, so the candidate load (a database read only on a cache miss) waits here, canceled with the HTTP request.
        var requestAborted = httpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;
        SuggestionLists DidYouMeanLists() => suggestions.LoadListsAsync(request.IndexName, requestAborted).GetAwaiter().GetResult();

        // Rules above saw request.Query as typed; only the Lucene text query uses the stopword-free text.
        // A Did-you-mean correction is counted with the stopwords a search for it would remove: none when this request opts out or they failed.
        var executor = new SearchExecutor(queryFactory, settings, outcome, expansion, stopwordsApplied ? searchText : null, DidYouMeanLists, stopwordsFailed ? null : stopwords);
        var rewriting = executor;
        bool typoFailed = false;
        SuiteSearchResponse response;
        try
        {
            response = run(executor);
        }
        catch (Exception exception) when ((outcome is not null || expansion.Variants.Count > 0 || stopwordsApplied || executor.TypoVariant is not null) && exception is not ArgumentException)
        {
            Warn(exception, "Lucene Suite could not apply rules, synonyms, stopwords or typo tolerance on index {Index}; searching without them (further failures suppressed for a minute).", request.IndexName);
            rulesFailed |= outcome is { FiredRuleIds.Count: > 0 };
            synonymsFailed |= expansion.Variants.Count > 0;
            stopwordsFailed |= stopwordsApplied;
            typoFailed = executor.TypoVariant is not null;
            outcome = null;
            expansion = SynonymExpansion.None;
            removedStopwords = [];

            // The plain run searches the typed text alone, so it builds no typo variant either.
            executor = new SearchExecutor(queryFactory, settings with { Typos = settings.Typos with { Enabled = false } }, didYouMeanLists: DidYouMeanLists);
            response = run(executor);
        }

        // A canceled request is not a failure: nobody waits for the correction, so nothing is flagged or logged.
        bool didYouMeanFailed = false;
        if (executor.DidYouMeanFailure is { } didYouMeanFailure && !requestAborted.IsCancellationRequested)
        {
            WarnDidYouMean(didYouMeanFailure, "Lucene Suite could not compute a Did-you-mean correction for index {Index}; the search returned without one (further failures suppressed for a minute).", request.IndexName);
            didYouMeanFailed = true;
        }

        if (rewriting.TypoFailure is { } typoFailure)
        {
            WarnTypos(typoFailure, "Lucene Suite could not build typo corrections for index {Index}; searching without them (further failures suppressed for a minute).", request.IndexName);
            typoFailed = true;
        }

        if (executor.BoostsTruncated)
        {
            Warn(null, "Lucene Suite applied only the strongest " + SearchExecutor.MaxBoosts + " boosts on index {Index}; weaker fired boosts were left out.", request.IndexName);
        }

        return response with
        {
            FiredRuleIds = outcome?.FiredRuleIds ?? [],
            UserData = outcome?.UserData.Select(data => new SuiteRuleUserData(data.RuleId, data.Data)).ToArray() ?? [],
            RulesFailed = rulesFailed,
            AppliedSynonyms = [.. expansion.Applied.Select(applied => new SuiteAppliedSynonym(applied.SynonymId, applied.Term, applied.Replacement))],
            SynonymsFailed = synonymsFailed,
            RemovedStopwords = removedStopwords,
            StopwordsFailed = stopwordsFailed,
            TypoToleranceFailed = typoFailed,
            DidYouMeanFailed = didYouMeanFailed,
        };
    }

    /// <summary>Removes stopwords from each synonym variant and drops variants that no longer differ.</summary>
    /// <param name="stopwords">Stopwords of the index.</param>
    /// <param name="searchText">The visitor's text with stopwords removed.</param>
    /// <param name="expansion">Synonym variants of the visitor's text.</param>
    /// <returns>
    /// The stripped variants, each still paired with the substitution that produced it (a dropped variant's substitution is dropped
    /// too), and whether any variant changed or was dropped.
    /// </returns>
    private static (SynonymExpansion Expansion, bool Changed) RemoveStopwords(StopwordSet stopwords, string searchText, SynonymExpansion expansion)
    {
        if (expansion.Variants.Count == 0)
        {
            return (expansion, false);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { SynonymEngine.MatchKey(searchText) };
        var variants = new List<string>();
        var applied = new List<SynonymSubstitution>();
        bool changed = false;
        for (int i = 0; i < expansion.Variants.Count; i++)
        {
            string variant = StopwordEngine.Remove(stopwords, expansion.Variants[i]).Text;
            changed |= !ReferenceEquals(variant, expansion.Variants[i]);

            // A variant that now equals the searched text or an earlier variant would only score the same document twice.
            if (!seen.Add(SynonymEngine.MatchKey(variant)))
            {
                changed = true;
                continue;
            }

            variants.Add(variant);
            applied.Add(expansion.Applied[i]);
        }

        return (variants.Count == 0 ? SynonymExpansion.None : new SynonymExpansion(variants, applied), changed);
    }

    /// <summary>Logs a stopword failure as a warning, at most once a minute.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="message">Log message template with an <c>{Index}</c> placeholder.</param>
    /// <param name="index">Index searched.</param>
    private void WarnStopwords(Exception exception, string message, string index)
    {
        if (stopwordLogThrottle.ShouldLog())
        {
            logger.LogWarning(exception, message, index);
        }
    }

    /// <summary>Logs a typo correction failure as a warning, at most once a minute.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="message">Log message template with an <c>{Index}</c> placeholder.</param>
    /// <param name="index">Index searched.</param>
    private void WarnTypos(Exception exception, string message, string index)
    {
        if (typoLogThrottle.ShouldLog())
        {
            logger.LogWarning(exception, message, index);
        }
    }

    /// <summary>Logs a Did-you-mean failure as a warning, at most once a minute.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="message">Log message template with an <c>{Index}</c> placeholder.</param>
    /// <param name="index">Index searched.</param>
    private void WarnDidYouMean(Exception exception, string message, string index)
    {
        if (didYouMeanLogThrottle.ShouldLog())
        {
            logger.LogWarning(exception, message, index);
        }
    }

    private void WarnSynonyms(Exception exception, string message, string index)
    {
        if (synonymLogThrottle.ShouldLog())
        {
            logger.LogWarning(exception, message, index);
        }
    }

    private void Warn(Exception? exception, string message, string index)
    {
        if (logThrottle.ShouldLog())
        {
            logger.LogWarning(exception, message, index);
        }
    }
}
