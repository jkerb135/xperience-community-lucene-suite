using System.Globalization;

using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>
/// Loads suggestion candidates from <see cref="SearchDailyInfo"/> and the blocklist through Kentico's cache, then matches with <see cref="SuggestionEngine"/>
/// and proposes corrections with <see cref="DidYouMeanEngine"/>.
/// </summary>
/// <param name="daily">Kentico provider of daily KPI rows (the candidates).</param>
/// <param name="blocklist">Kentico provider of blocked suggestions.</param>
/// <param name="indexManager">Resolves index names; unknown indexes get no suggestions.</param>
/// <param name="searchService">Lends the index searcher whose terms Did you mean corrects from and whose results it counts.</param>
/// <param name="queryFactory">Builds the query that counts a Did-you-mean correction's results and the visitor's text's.</param>
/// <param name="cache">Kentico progressive cache of candidates and blocks.</param>
/// <param name="options">Suite options; supply the window, candidate and cache settings.</param>
/// <param name="indexSettings">Supplies each index's effective max results, min input length, searched fields and typo lengths.</param>
/// <param name="stopwords">Supplies each index's stopwords, removed before Did you mean corrects index terms, as search removes them.</param>
/// <param name="clock">Clock of the suggestion window.</param>
internal class SuggestionSource(
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    ILuceneIndexManager indexManager,
    ILuceneSearchService searchService,
    ISearchQueryFactory queryFactory,
    IProgressiveCache cache,
    IOptions<SuiteSearchOptions> options,
    IndexSettingsProvider indexSettings,
    StopwordProvider stopwords,
    TimeProvider clock) : ISuiteSuggestions
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, CancellationToken cancellationToken = default)
    {
        if (maxResults is { } requested)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(requested, 1, nameof(maxResults));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(requested, ISuiteSuggestions.MaxResultsLimit, nameof(maxResults));
        }

        // Checked before anything is cached, so arbitrary names from public callers never create cache entries.
        if (input is null || input.Length > ISuiteSuggestions.MaxInputLength || string.IsNullOrWhiteSpace(indexName) || indexManager.GetIndex(indexName) is null)
        {
            return [];
        }

        // Max results and min input length are per index; an explicit maxResults wins over the index's value.
        var effective = indexSettings.GetOrDefaults(indexName);
        int max = maxResults ?? effective.SuggestionMaxResults;

        var lists = await LoadListsAsync(indexName, cancellationToken);
        return SuggestionEngine.Match(lists.Candidates, lists.Blocks, input, effective.SuggestionMinInputLength, max);
    }

    /// <inheritdoc />
    public async Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, CancellationToken cancellationToken = default)
    {
        // Checked before anything is cached, as for SuggestAsync, so arbitrary names from public callers never create cache entries.
        if (queryText is null || queryText.Length > ISuiteSuggestions.MaxInputLength || SynonymEngine.MatchKey(queryText).Length == 0
            || string.IsNullOrWhiteSpace(indexName) || indexManager.GetIndex(indexName) is not { } index)
        {
            return null;
        }

        var settings = indexSettings.GetOrDefaults(indexName);
        var lists = await LoadListsAsync(indexName, cancellationToken);
        var stopwordSet = stopwords.GetStopwords(indexName);

        // Corrected and counted from the text a search would run with: the index's stopwords removed exactly as search removes them.
        string searchText = StopwordEngine.Remove(stopwordSet, queryText).Text;

        // The searcher is borrowed once, for the corrections and the result check of either source; Lucene's read takes no token, so
        // cancellation is checked just before it.
        cancellationToken.ThrowIfCancellationRequested();
        return searchService.UseSearcher(index, searcher => DidYouMeanEngine.Pick(
            queryText,
            lists,
            settings.Typos,
            typed => DidYouMeanEngine.FromIndexTerms(typed, searchText, settings, searcher.IndexReader, index.LuceneAnalyzer),
            SearchExecutor.FindsMore(queryFactory, indexName, index.LuceneAnalyzer, searcher, stopwordSet, searchText)));
    }

    /// <summary>Returns the index's suggestion candidates and blocklist from Kentico's cache, loading them on a miss.</summary>
    /// <param name="indexName">Index whose lists are loaded; the cache key ignores case.</param>
    /// <param name="cancellationToken">Cancels the load; checked first, so a canceled caller never reads even a cached entry.</param>
    /// <returns>The candidates (cached for <see cref="SuiteSuggestionOptions.CacheMinutes"/>) and the blocklist (cleared by any blocklist change).</returns>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    /// <exception cref="Exception">Database failures propagate.</exception>
    internal virtual async Task<SuggestionLists> LoadListsAsync(string indexName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = options.Value.Suggestions;
        string cacheKey = indexName.ToLowerInvariant();
        var candidates = await cache.LoadAsync(
            (_, token) => LoadCandidates(indexName, settings, token),
            new CacheSettings(settings.CacheMinutes, "lucenesuite", "suggestions", cacheKey),
            cancellationToken);
        var blocks = await cache.LoadAsync(
            (cacheSettings, token) =>
            {
                cacheSettings.CacheDependency = CacheHelper.GetCacheDependency($"{BlockedSuggestionInfo.OBJECT_TYPE}|all");
                return LoadBlocks(indexName, token);
            },
            new CacheSettings(settings.CacheMinutes, "lucenesuite", "blockedsuggestions", cacheKey),
            cancellationToken);
        return new SuggestionLists(candidates, blocks);
    }

    /// <summary>The last <see cref="SuiteSuggestionOptions.WindowDays"/> complete UTC days, ending yesterday.</summary>
    internal (DateOnly From, DateOnly To) Window(SuiteSuggestionOptions settings)
    {
        var to = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-1);
        return (to.AddDays(1 - settings.WindowDays), to);
    }

    private async Task<IReadOnlyList<SuggestionCandidate>> LoadCandidates(string indexName, SuiteSuggestionOptions settings, CancellationToken cancellationToken)
    {
        var (from, to) = Window(settings);
        const string searches = nameof(SearchDailyInfo.Searches);
        const string zero = nameof(SearchDailyInfo.ZeroResultSearches);
        // The engine's filters also run in SQL, so the TopN cap counts only eligible texts. Values are validated numbers.
        var query = daily.Get()
            .TopN(settings.MaxCandidates)
            .Columns(
                new QueryColumn(nameof(SearchDailyInfo.QueryText)),
                new AggregatedColumn(AggregationType.Sum, searches).As(searches),
                new AggregatedColumn(AggregationType.Sum, zero).As(zero))
            .WhereEquals(nameof(SearchDailyInfo.IndexName), indexName)
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(from))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(to))
            .WhereNotEmpty(nameof(SearchDailyInfo.QueryText))
            .WhereNotContains(nameof(SearchDailyInfo.QueryText), QueryScrubber.EmailPlaceholder)
            .WhereNotContains(nameof(SearchDailyInfo.QueryText), QueryScrubber.NumberPlaceholder)
            .WhereIn(nameof(SearchDailyInfo.QueryText), Surfacing.Query(daily, indexName, options.Value.Analytics.Surfacing))
            .GroupBy(nameof(SearchDailyInfo.QueryText))
            .Having(string.Create(CultureInfo.InvariantCulture, $"SUM([{searches}]) >= {settings.MinSearches} AND SUM([{zero}]) < {settings.MaxNoResultRate:R} * SUM([{searches}])"))
            .OrderByDescending(searches)
            .OrderByAscending(nameof(SearchDailyInfo.QueryText));
        var rows = await query.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return SuggestionEngine.Candidates(
            rows.Select(row => new SuggestionRow(
                row.QueryText,
                ValidationHelper.GetLong(row.GetValue(searches), 0, CultureInfo.InvariantCulture),
                ValidationHelper.GetLong(row.GetValue(zero), 0, CultureInfo.InvariantCulture))),
            settings);
    }

    private async Task<IReadOnlyCollection<SuggestionBlock>> LoadBlocks(string indexName, CancellationToken cancellationToken)
    {
        var rows = await blocklist.Get()
            .WhereEquals(nameof(BlockedSuggestionInfo.IndexName), indexName)
            .Columns(nameof(BlockedSuggestionInfo.Text), nameof(BlockedSuggestionInfo.MatchMode))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return rows
            .Select(row => new SuggestionBlock(
                SynonymEngine.MatchKey(row.Text),
                string.Equals(row.MatchMode, BlockedSuggestionInfo.MatchModeWord, StringComparison.OrdinalIgnoreCase)))
            .Where(block => block.Key.Length > 0)
            .ToList();
    }
}
