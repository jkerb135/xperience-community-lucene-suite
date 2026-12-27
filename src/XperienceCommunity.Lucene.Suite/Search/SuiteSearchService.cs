using System.Collections.Concurrent;
using System.Diagnostics;

using Lucene.Net.Analysis;
using Lucene.Net.Index;
using Lucene.Net.Search;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Semantic;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// The Suite's search: rules, synonyms, stopwords, typo tolerance and Did you mean over a Kentico Lucene index. Derive from it to change the
/// request, the scored query or the response through <see cref="OnSearching"/>, <see cref="BuildQuery"/> and <see cref="OnSearched"/>, and
/// register the subclass with <see cref="LuceneSuiteServiceCollectionExtensions.AddLuceneSuiteSearchService{TService}"/>.
/// </summary>
/// <remarks>
/// The service is a singleton used by every search, including the admin's query tester and rule previews. A subclass reads per-request
/// data (such as the signed-in member) through <see cref="IHttpContextAccessor"/>, never from a scoped service, and must be thread-safe.
/// </remarks>
public class SuiteSearchService : ISuiteSearchService
{
    private readonly ILuceneIndexManager indexManager;
    private readonly ILuceneSearchService searchService;
    private readonly IServiceProvider serviceProvider;
    private readonly ISearchQueryFactory queryFactory;
    private readonly IndexSettingsProvider indexSettings;
    private readonly RuleProvider ruleProvider;
    private readonly SynonymProvider synonymProvider;
    private readonly StopwordProvider stopwordProvider;
    private readonly SuggestionSource suggestions;
    private readonly IHttpContextAccessor httpContextAccessor;
    private readonly TimeProvider timeProvider;
    private readonly ILogger logger;
    private readonly LogThrottle logThrottle;
    private readonly LogThrottle synonymLogThrottle;
    private readonly LogThrottle stopwordLogThrottle;
    private readonly LogThrottle typoLogThrottle;
    private readonly LogThrottle didYouMeanLogThrottle;
    private readonly LogThrottle typeAheadLogThrottle;
    private readonly LogThrottle skippedRuleLogThrottle;
    private readonly LogThrottle abandonedLogThrottle;
    private readonly LogThrottle testLogThrottle;
    private readonly LogThrottle rankingLogThrottle;
    private readonly LogThrottle embeddingLogThrottle;
    // Indexes already reported as missing the access field; one warning each per process.
    private readonly ConcurrentDictionary<string, byte> accessWarnings = new(StringComparer.Ordinal);

    /// <summary>Creates the service from the Suite's registered services; a subclass passes on the instance it receives.</summary>
    /// <param name="dependencies">The Suite's services, resolved from dependency injection.</param>
    public SuiteSearchService(SuiteSearchServiceDependencies dependencies)
        : this(
            (dependencies ?? throw new ArgumentNullException(nameof(dependencies))).IndexManager,
            dependencies.SearchService,
            dependencies.ServiceProvider,
            dependencies.QueryFactory,
            dependencies.IndexSettings,
            dependencies.RuleProvider,
            dependencies.SynonymProvider,
            dependencies.StopwordProvider,
            dependencies.Suggestions,
            dependencies.HttpContextAccessor,
            dependencies.TimeProvider,
            dependencies.Logger)
    {
    }

    /// <summary>Creates the service from its individual dependencies.</summary>
    internal SuiteSearchService(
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
        ILogger<SuiteSearchService> logger)
    {
        (this.indexManager, this.searchService, this.serviceProvider, this.queryFactory) = (indexManager, searchService, serviceProvider, queryFactory);
        (this.indexSettings, this.ruleProvider, this.synonymProvider, this.stopwordProvider) = (indexSettings, ruleProvider, synonymProvider, stopwordProvider);
        (this.suggestions, this.httpContextAccessor, this.timeProvider, this.logger) = (suggestions, httpContextAccessor, timeProvider, logger);
        logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        synonymLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        stopwordLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        typoLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        didYouMeanLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        typeAheadLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        skippedRuleLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        abandonedLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        testLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        rankingLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
        embeddingLogThrottle = new(timeProvider, TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Most distinct values of a field the query-matches-a-field-value condition compares ignoring case; lowered by tests.
    /// </summary>
    internal int MaxFieldValues { get; init; } = RuleEvaluator.MaxFieldValues;

    /// <summary>
    /// Most characters of a field's values the query-matches-a-field-value condition reads to compare them ignoring case; lowered by tests.
    /// </summary>
    internal int MaxFieldChars { get; init; } = RuleEvaluator.MaxFieldChars;

    /// <summary>The count of custom rule calls abandoned at a budget and still running: the process's own, or a test's with a lower cap.</summary>
    internal RuleEvaluator.AbandonedCalls AbandonedCalls { get; init; } = RuleEvaluator.AbandonedCalls.Shared;

    /// <summary>
    /// Runs <see cref="OnSearching"/>, then the search (rules, synonyms, stopwords, typo tolerance, pins, filters, Did you mean, with
    /// <see cref="BuildQuery"/>), then <see cref="OnSearched"/>. When the ranking method <see cref="RankingMethod.UsesQueryEmbedding"/>, the search
    /// text, with email addresses and long numbers masked, is first sent to the registered embedding generator.
    /// </summary>
    /// <param name="request">The search to run.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>
    /// The response; its <see cref="SuiteSearchResponse.Elapsed"/> covers the hooks too, and its <see cref="SuiteSearchResponse.LanguageName"/> is the
    /// language searched.
    /// </returns>
    /// <exception cref="ArgumentException">When the request (after <see cref="OnSearching"/>) is invalid or names an index that does not exist.</exception>
    /// <exception cref="InvalidOperationException">When a hook returns null, or <see cref="OnSearching"/> changes the index.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();

        // Analytics records the caller's request under its index, so the hook may change anything but the index.
        // The language it returns is the one searched, and the response reports it so analytics records that language.
        var searched = OnSearching(request)
            ?? throw new InvalidOperationException("OnSearching returned null; return the request to search.");
        if (!string.Equals(searched.IndexName, request.IndexName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OnSearching must not change IndexName.");
        }

        // The caller's show-only restriction, viewed variant, admin origin, AI use, contact groups, assumed conditions and access, and preview state survive a hook that returns a new request.
        request = searched with
        {
            ShowOnly = request.ShowOnly,
            ViewAsVariant = request.ViewAsVariant,
            // What is sent to an AI service is never the signed-in visitor's.
            IsAdminSearch = request.IsAdminSearch || request.IsForAiService,
            IsForAiService = request.IsForAiService,
            ContactGroups = request.ContactGroups,
            AssumedConditions = request.AssumedConditions,
            AssumedAccess = request.AssumedAccess,
            IsPreview = request.IsPreview,
        };
        // Set after the hook, so nothing it returns can widen what the visitor sees.
        request = request with { VisitorAccess = SuiteVisitorAccess.Of(request, serviceProvider, timeProvider.GetUtcNow().UtcDateTime) };
        SearchExecutor.Validate(request);

        var index = indexManager.GetIndex(request.IndexName)
            ?? throw new ArgumentException($"Lucene index '{request.IndexName}' does not exist.", nameof(request));
        var strategy = (ILuceneIndexingStrategy)serviceProvider.GetRequiredService(index.LuceneIndexingStrategyType);
        var facetsConfig = strategy.FacetsConfigFactory();
        // Searches that are not recorded (admin tools, previews, probes) are not the visitor's own: they run as the excluded control and never
        // draw or write the variant cookie.
        var testVariant = ResolveTestVariant(request);

        // The only awaited step: the Lucene search below is synchronous.
        var queryEmbedding = await QueryEmbeddingAsync(request, testVariant, cancellationToken);
        var response = SearchWithRules(request, testVariant, executor => facetsConfig is not null
            ? searchService.UseSearcherWithDrillSideways(index, (searcher, drillSideways) =>
                executor.Search(request, index.LuceneAnalyzer, searcher, drillSideways, facetsConfig))
            : searchService.UseSearcher(index, searcher =>
                executor.Search(request, index.LuceneAnalyzer, searcher)), queryEmbedding);

        var mapped = OnSearched(request, response)
            ?? throw new InvalidOperationException("OnSearched returned null; return the response.");
        return mapped with { Elapsed = stopwatch.Elapsed, LanguageName = request.LanguageName, TestVariant = response.TestVariant, SiteAccess = response.SiteAccess };
    }

    /// <summary>
    /// Called before the request is validated and searched; returns the request to search. Rules, pins, the search and Did you mean all see
    /// the returned request; analytics records the caller's, with the returned language. Use it to add filters or a sort for the current visitor,
    /// or to change <see cref="SuiteSearchRequest.LanguageName"/>; the returned language is validated and applied.
    /// </summary>
    /// <param name="request">The caller's request.</param>
    /// <returns>The request to search, by default <paramref name="request"/>; it must keep the same <see cref="SuiteSearchRequest.IndexName"/>.</returns>
    /// <remarks>Also runs for the admin's query tester and rule previews, where no member is signed in. Exceptions reach the caller.</remarks>
    protected virtual SuiteSearchRequest OnSearching(SuiteSearchRequest request) => request;

    /// <summary>
    /// Called with the scored query (text, synonym and typo variants, and rule boosts); returns the query to score with. Pins, hidden
    /// items, filters and the visitor's access are applied to the returned query, so it changes scores but cannot show what they exclude.
    /// </summary>
    /// <param name="rankedQuery">The scored query the Suite built.</param>
    /// <param name="request">The request being searched (after <see cref="OnSearching"/>).</param>
    /// <returns>The query to score with, by default <paramref name="rankedQuery"/>.</returns>
    /// <remarks>
    /// Narrow results with filters in <see cref="OnSearching"/> instead: Did you mean and typo correction count matches without this query.
    /// Exceptions reach the caller; the search is not retried without rules.
    /// </remarks>
    protected virtual Query BuildQuery(Query rankedQuery, SuiteSearchRequest request) => rankedQuery;

    /// <summary>Called with the finished response; returns the response the caller gets. Use it to map hits or trim fields.</summary>
    /// <param name="request">The request that was searched (after <see cref="OnSearching"/>).</param>
    /// <param name="response">The Suite's response.</param>
    /// <returns>
    /// The response to return, by default <paramref name="response"/>; its <see cref="SuiteSearchResponse.Elapsed"/> and
    /// <see cref="SuiteSearchResponse.LanguageName"/> are set afterwards.
    /// </returns>
    /// <remarks>Exceptions reach the caller.</remarks>
    protected virtual SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) => response;

    /// <summary>
    /// Expands synonyms, removes stopwords, evaluates rules and runs <paramref name="run"/> with all three (the executor adds the typo-corrected variant);
    /// a failure of any falls back to a plain run.
    /// </summary>
    /// <remarks>Request errors (<see cref="ArgumentException"/>) are not rule or synonym failures and still reach the caller.</remarks>
    internal SuiteSearchResponse SearchWithRules(SuiteSearchRequest request, Func<SearchExecutor, SuiteSearchResponse> run) => SearchWithRules(request, null, run);

    /// <summary>
    /// Runs the search like <see cref="SearchWithRules(SuiteSearchRequest, Func{SearchExecutor, SuiteSearchResponse})"/> with an A/B test variant's
    /// changes applied: its index settings over the index's for the whole search, and its ranking method.
    /// </summary>
    /// <param name="request">The search to run.</param>
    /// <param name="testVariant">The variant searched, or null when the index runs no test.</param>
    /// <param name="run">Runs the executor against the index.</param>
    /// <param name="queryEmbedding">The search text's unit-length embedding for the ranking method, or null.</param>
    /// <returns>
    /// The response, carrying the variant searched; excluded from the test's metrics when its ranking method failed and the standard ranking ran instead.
    /// </returns>
    internal SuiteSearchResponse SearchWithRules(SuiteSearchRequest request, SuiteTestVariant? testVariant, Func<SearchExecutor, SuiteSearchResponse> run,
        ReadOnlyMemory<float>? queryEmbedding = null)
    {
        using var variantSettings = UseVariantSettings(request.IndexName, testVariant);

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

        var requestAborted = httpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;
        bool rulesFailed = false;
        RuleOutcome? outcome = null;
        Func<IndexReader, Analyzer, Query?, RuleOutcome>? finishRules = null;
        if (request.ApplyRules)
        {
            try
            {
                // A variant may turn rules off, or turn disabled rules on for its visitors only; the control searches with the rules as they are.
                var changes = testVariant?.Changes ?? TestVariantChanges.None;
                var rules = RuleEngine.ForVariant(ruleProvider.GetRules(request.IndexName), changes.RulesOff, changes.RulesOn);
                var input = RuleInput.Of(request, timeProvider.GetUtcNow().UtcDateTime, serviceProvider);
                outcome = RuleEngine.Evaluate(rules, input);

                // Only rules with custom conditions or actions need the evaluator; it finishes them against the searched index's reader.
                if (outcome.UnevaluatedRuleIds.Count > 0)
                {
                    finishRules = new RuleEvaluator(
                        rules,
                        input,
                        request.LanguageName,
                        outcome,
                        serviceProvider.GetRequiredService<RuleTypeRegistry>(),
                        serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                        serviceProvider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value.Rules.CustomConditionBudget,
                        timeProvider,
                        requestAborted,
                        (skipped, failure) => WarnSkippedRule(request.IndexName, skipped, failure),
                        MaxFieldValues,
                        MaxFieldChars,
                        field => logger.LogWarning(
                            "Lucene Suite: case-insensitive matching is off for field {Field} on index {Index}: more than {Cap} values or {Characters} characters.",
                            field,
                            request.IndexName,
                            MaxFieldValues,
                            MaxFieldChars),
                        AbandonedCalls,
                        WarnAbandonedCap).Finish;
                }
            }
            catch (Exception exception)
            {
                Warn(exception, "Lucene Suite could not load or evaluate rules for index {Index}; searching without rules (further failures suppressed for a minute).", request.IndexName);
                rulesFailed = true;
            }
        }

        // The search API is synchronous, so the candidate load (a database read only on a cache miss) waits here, canceled with the HTTP request.
        // Candidates are the past searches of the language searched, so a correction is never a text popular only in another language.
        SuggestionLists DidYouMeanLists() => suggestions.LoadListsAsync(request.IndexName, request.LanguageName, requestAborted).GetAwaiter().GetResult();

        // Rules above saw request.Query as typed; only the Lucene text query uses the stopword-free text.
        // A Did-you-mean correction is counted with the stopwords a search for it would remove: none when this request opts out or they failed.
        // A variant's ranking method overrides the index's. A ranking method that fails is replaced by the standard ranking for this search,
        // which then never counts toward the variant when the method was the variant's; a failing index method affects every variant alike.
        bool rankingFailed = false;
        // Stored embeddings are compared only when they come from the registered generator's model; read only by searches that compare them.
        string? EmbeddingModel() => SuiteEmbedding.ModelId(serviceProvider.GetService<IEmbeddingGenerator<string, Embedding<float>>>());
        string? variantMethod = testVariant?.Changes.RankingMethod;
        Func<Query, SuiteSearchRequest, Analyzer, IndexReader, Query>? rank = request.RelatedTo is null && (variantMethod ?? settings.RankingMethod) is { } method
            && !string.Equals(method, StandardRankingMethod.Identifier, StringComparison.OrdinalIgnoreCase)
                ? (ranked, searched, analyzer, reader) => Rank(method, variantMethod is not null, new RankingContext(searched.IndexName, searched.Query, ranked, settings.FieldWeights, analyzer, reader) { QueryEmbedding = queryEmbedding, EmbeddingModel = queryEmbedding is null ? null : EmbeddingModel() }, requestAborted, ref rankingFailed)
                : null;

        // A related-items request ranks by its source item, on the reader and with the cancellation of the search, like a ranking method.
        Func<Guid, Query?, Analyzer, IndexReader, Query>? related = request.RelatedTo is null ? null : (source, sourceFilter, analyzer, reader) =>
            RelatedItems.Query(reader, source, sourceFilter, settings.FieldWeights, analyzer,
                serviceProvider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value.Semantic, EmbeddingModel(), requestAborted);

        var executor = new SearchExecutor(queryFactory, settings, outcome, expansion, stopwordsApplied ? searchText : null, DidYouMeanLists, stopwordsFailed ? null : stopwords, BuildQuery, finishRules, rank, related);
        var rewriting = executor;
        bool typoFailed = false;
        SuiteSearchResponse response;
        try
        {
            response = run(executor);
        }
        // A failing BuildQuery is the subclass's error, not a rules failure: it reaches the caller and the search is not run again.
        catch (Exception exception) when (executor.HookFailure is null && (outcome is not null || expansion.Variants.Count > 0 || stopwordsApplied || executor.TypoVariant is not null) && exception is not ArgumentException)
        {
            Warn(exception, "Lucene Suite could not apply rules, synonyms, stopwords or typo tolerance on index {Index}; searching without them (further failures suppressed for a minute).", request.IndexName);
            rulesFailed |= executor.Outcome is { FiredRuleIds.Count: > 0 };
            synonymsFailed |= expansion.Variants.Count > 0;
            stopwordsFailed |= stopwordsApplied;
            typoFailed = executor.TypoVariant is not null;
            outcome = null;
            expansion = SynonymExpansion.None;
            removedStopwords = [];

            // The plain run searches the typed text alone, so it builds no typo variant either.
            // The variant's ranking still applies, so the variant's search stays the variant's.
            executor = new SearchExecutor(queryFactory, settings with { Typos = settings.Typos with { Enabled = false } }, didYouMeanLists: DidYouMeanLists, buildQuery: BuildQuery, rank: rank, related: related);
            response = run(executor);
        }

        // The executor holds the outcome finished against the searched index; the plain run after a failure has none.
        outcome = executor.Outcome;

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

        if (executor.TypeAheadFailure is { } typeAheadFailure && typeAheadLogThrottle.ShouldLog())
        {
            logger.LogWithoutText(LogLevel.Warning, typeAheadFailure, "Lucene Suite could not analyze the last word for a type-ahead prefix on index {Index}; searching without the prefix (further failures suppressed for a minute).", request.IndexName);
        }

        if ((executor.MissingAccessField || rewriting.MissingAccessField) && accessWarnings.TryAdd(request.IndexName, 0))
        {
            logger.LogWarning(
                "Lucene Suite: index {Index} has no access field while CMSLuceneSearch:IncludeSecuredItems is on, so its searches return nothing. Rebuild the index (further searches of this index are not reported).",
                request.IndexName);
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
            SkippedRules = outcome?.Skipped ?? [],
            AppliedSynonyms = [.. expansion.Applied.Select(applied => new SuiteAppliedSynonym(applied.SynonymId, applied.Term, applied.Replacement))],
            SynonymsFailed = synonymsFailed,
            RemovedStopwords = removedStopwords,
            StopwordsFailed = stopwordsFailed,
            TypoToleranceFailed = typoFailed,
            DidYouMeanFailed = didYouMeanFailed,
            TestVariant = rankingFailed && variantMethod is not null ? testVariant! with { Included = false } : testVariant,
            TestRankingFailed = rankingFailed && variantMethod is not null,
            SiteAccess = executor.SiteAccess,
        };
    }

    /// <summary>Applies an A/B test variant's index settings over the index's until disposed.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="testVariant">The variant searched, or null.</param>
    /// <returns>The override scope; null when there is no variant or it changes no setting.</returns>
    /// <remarks>
    /// The variant's settings are validated when the test is read; any value that no longer fits the index's (a typo length pair) keeps the index's.
    /// </remarks>
    private static IDisposable? UseVariantSettings(string indexName, SuiteTestVariant? testVariant) =>
        testVariant?.Changes.Settings is { } changed
            ? IndexSettingsProvider.UseOverride(indexName, index => IndexSettingsProvider.Merge(changed, index).Settings)
            : null;

    /// <summary>
    /// The unit-length embedding of the search text, when the search's ranking method (the variant's, else the index's) uses one, an embedding
    /// generator is registered, the search has text and is not a type-ahead search. The generator receives the text with email addresses and long
    /// numbers masked, and <see cref="SuiteEmbeddingPurpose.Query"/> as the purpose.
    /// </summary>
    /// <param name="request">The validated request.</param>
    /// <param name="testVariant">The variant searched, or null.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>
    /// The embedding, or null when none is needed or it failed or took longer than <see cref="SuiteSemanticOptions.QueryTimeout"/> (logged with the
    /// exception's type only, at most once a minute).
    /// </returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    private async Task<ReadOnlyMemory<float>?> QueryEmbeddingAsync(SuiteSearchRequest request, SuiteTestVariant? testVariant, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query) || request.TypeAheadField is not null
            || serviceProvider.GetService<IEmbeddingGenerator<string, Embedding<float>>>() is not { } generator)
        {
            return null;
        }

        string? method;
        using (UseVariantSettings(request.IndexName, testVariant))
        {
            method = testVariant?.Changes.RankingMethod ?? indexSettings.GetOrDefaults(request.IndexName).RankingMethod;
        }

        if (method is null || string.Equals(method, StandardRankingMethod.Identifier, StringComparison.OrdinalIgnoreCase) || !UsesQueryEmbedding(method))
        {
            return null;
        }

        var timeout = serviceProvider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value.Semantic.QueryTimeout;
        try
        {
            // The generator gets the timeout through its token; WaitAsync stops waiting for one that ignores it.
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            var vector = await generator.GenerateVectorAsync(QueryScrubber.Mask(request.Query), SuiteEmbeddingPurpose.Options(SuiteEmbeddingPurpose.Query), timeoutSource.Token)
                .WaitAsync(timeout, timeProvider, cancellationToken);
            return SuiteEmbedding.Normalized(vector.Span) ?? throw new InvalidOperationException("The embedding generator returned an empty, zero or non-finite vector.");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (embeddingLogThrottle.ShouldLog())
            {
                // The provider's exception message may quote the search text, so only its type is logged.
                logger.LogWarning("Lucene Suite could not embed the search text on index {Index} ({ExceptionType}); it ranked by keywords only (further failures suppressed for a minute).", request.IndexName, exception.GetType().FullName);
            }

            return null;
        }
    }

    /// <summary>Whether the registered ranking method <paramref name="identifier"/> ranks with the embedding of the search text.</summary>
    /// <param name="identifier">The ranking method's identifier.</param>
    /// <returns>False when it does not, is not registered or cannot be created; ranking reports those failures.</returns>
    private bool UsesQueryEmbedding(string identifier)
    {
        try
        {
            if (serviceProvider.GetRequiredService<RankingMethodRegistry>().Find(identifier) is not { } registration)
            {
                return false;
            }

            using var scope = serviceProvider.GetRequiredService<IServiceScopeFactory>().CreateScope();
            return registration.Create(scope.ServiceProvider).UsesQueryEmbedding;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Ranks a search with a registered ranking method, created through dependency injection for this search.</summary>
    /// <param name="identifier">The ranking method: the A/B test variant's, else the index's.</param>
    /// <param name="fromTest">Whether the method is the variant's, so a failed search does not count toward the test.</param>
    /// <param name="context">The search to rank, with the standard query.</param>
    /// <param name="cancellationToken">Canceled when the HTTP request is aborted.</param>
    /// <param name="failed">Set when the method is not registered, throws or returns null.</param>
    /// <returns>The method's query, or the standard query after a failure (logged with the exception's type only, at most once a minute).</returns>
    private Query Rank(string identifier, bool fromTest, RankingContext context, CancellationToken cancellationToken, ref bool failed)
    {
        try
        {
            var registration = serviceProvider.GetRequiredService<RankingMethodRegistry>().Find(identifier)
                ?? throw new InvalidOperationException($"No ranking method is registered as {identifier}.");
            using var scope = serviceProvider.GetRequiredService<IServiceScopeFactory>().CreateScope();
            return registration.Create(scope.ServiceProvider).Rank(context, cancellationToken)
                ?? throw new InvalidOperationException($"Ranking method {identifier} returned null.");
        }
        catch (Exception exception)
        {
            failed = true;
            if (rankingLogThrottle.ShouldLog())
            {
                // The method's own exception message may quote the visitor's text, so only its type is logged.
                if (fromTest)
                {
                    logger.LogWarning("Lucene Suite could not rank a search on index {Index} with the A/B test ranking method {Method} ({ExceptionType}); it ran with the standard ranking and does not count toward the test (further failures suppressed for a minute).", context.IndexName, identifier, exception.GetType().FullName);
                }
                else
                {
                    logger.LogWarning("Lucene Suite could not rank a search on index {Index} with the index's ranking method {Method} ({ExceptionType}); it ran with the standard ranking (further failures suppressed for a minute).", context.IndexName, identifier, exception.GetType().FullName);
                }
            }

            return context.DefaultQuery;
        }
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
            logger.LogWithoutText(LogLevel.Warning, exception, message, index);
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
            logger.LogWithoutText(LogLevel.Warning, exception, message, index);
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
            logger.LogWithoutText(LogLevel.Warning, exception, message, index);
        }
    }

    /// <summary>
    /// The variant of the index's running A/B test the search uses: the one the request views, else the visitor's, resolved once per request.
    /// Null when the index has no running test (or not the viewed one), the assignment service is not registered, or the tests cannot be loaded
    /// (logged at most once a minute; the search goes on without a test).
    /// </summary>
    /// <param name="request">
    /// The search; an untracked one uses the visitor's existing variant, never counted, and never assigns or writes the cookie; an admin one never
    /// reads the cookie and gets the excluded control.
    /// </param>
    /// <returns>The variant, or null.</returns>
    private SuiteTestVariant? ResolveTestVariant(SuiteSearchRequest request)
    {
        string indexName = request.IndexName;
        try
        {
            var assignment = serviceProvider.GetService<SuiteTestAssignment>();
            return request.ViewAsVariant is var (testGuid, variantKey)
                ? assignment?.View(indexName, testGuid, variantKey)
                : assignment?.Resolve(indexName, request.TrackAnalytics && !request.IsAdminSearch, readCookie: !request.IsAdminSearch);
        }
        catch (Exception exception)
        {
            if (testLogThrottle.ShouldLog())
            {
                logger.LogWithoutText(LogLevel.Warning, exception, "Lucene Suite could not resolve the A/B test variant for index {Index}; searching without a test (further failures suppressed for a minute).", indexName);
            }

            return null;
        }
    }

    private void WarnSynonyms(Exception exception, string message, string index)
    {
        if (synonymLogThrottle.ShouldLog())
        {
            logger.LogWithoutText(LogLevel.Warning, exception, message, index);
        }
    }

    /// <summary>
    /// Logs a skipped rule as a warning, at most once a minute. Names the index, rule, type, reason and the exception's type; never the exception's
    /// message or stack trace, which custom code may fill with the query.
    /// </summary>
    /// <param name="index">Index searched.</param>
    /// <param name="skipped">The skipped rule.</param>
    /// <param name="failure">Full name of the exception type that caused the skip, or null when none did.</param>
    private void WarnSkippedRule(string index, SuiteSkippedRule skipped, string? failure)
    {
        if (skippedRuleLogThrottle.ShouldLog())
        {
            logger.LogWarning(
                "Lucene Suite skipped rule {RuleId} on index {Index} because of condition or action {Type} (reason: {Reason}, exception: {ExceptionType}); the search ran without the rule (further skips suppressed for a minute).",
                skipped.RuleId,
                index,
                skipped.Type,
                skipped.Reason,
                failure ?? "none");
        }
    }

    /// <summary>Logs, at most once a minute, that custom rule code was not started because too many abandoned calls are still running.</summary>
    private void WarnAbandonedCap()
    {
        if (abandonedLogThrottle.ShouldLog())
        {
            logger.LogWarning(
                "Lucene Suite did not start custom rule conditions or actions: too many calls abandoned at their time budget are still running; their rules were skipped (further warnings suppressed for a minute).");
        }
    }

    private void Warn(Exception? exception, string message, string index)
    {
        if (logThrottle.ShouldLog())
        {
            logger.LogWithoutText(LogLevel.Warning, exception, message, index);
        }
    }
}
