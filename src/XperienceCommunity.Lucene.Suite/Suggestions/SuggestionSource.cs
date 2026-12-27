using System.Globalization;

using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>
/// Loads suggestion candidates from <see cref="SearchDailyInfo"/>, curated suggestions and the blocklist through Kentico's cache, then matches with
/// <see cref="SuggestionEngine"/> and proposes corrections with <see cref="DidYouMeanEngine"/> (from the candidates only, which have search counts).
/// </summary>
/// <param name="daily">Kentico provider of daily KPI rows (the candidates).</param>
/// <param name="blocklist">Kentico provider of blocked suggestions.</param>
/// <param name="curated">Kentico provider of curated suggestions, offered before the candidates.</param>
/// <param name="indexManager">Resolves index names; unknown indexes get no suggestions.</param>
/// <param name="searchService">Lends the index searcher whose terms Did you mean corrects from and whose results it counts.</param>
/// <param name="queryFactory">Builds the query that counts a Did-you-mean correction's results and the visitor's text's.</param>
/// <param name="cache">Kentico progressive cache of candidates, curated suggestions and blocks.</param>
/// <param name="options">Suite options; supply the window, candidate and cache settings.</param>
/// <param name="indexSettings">Supplies each index's effective max results, min input length, searched fields and typo lengths.</param>
/// <param name="stopwords">Supplies each index's stopwords, removed before Did you mean corrects index terms, as search removes them.</param>
/// <param name="clock">Clock of the suggestion window.</param>
/// <param name="services">
/// Resolves the visitor's member reader, which reads the current request's member, and Kentico Lucene's secured items setting, as search does;
/// the visitor decides which documents suggestions and corrections may reveal.
/// </param>
internal class SuggestionSource(
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    IInfoProvider<CuratedSuggestionInfo> curated,
    ILuceneIndexManager indexManager,
    ILuceneSearchService searchService,
    ISearchQueryFactory queryFactory,
    IProgressiveCache cache,
    IOptions<SuiteSearchOptions> options,
    IndexSettingsProvider indexSettings,
    StopwordProvider stopwords,
    TimeProvider clock,
    IServiceProvider services) : ISuiteSuggestions
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, string? languageName = null, CancellationToken cancellationToken = default)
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

        var lists = await LoadListsAsync(indexName, languageName, cancellationToken);
        var first = await LoadCuratedAsync(indexName, languageName, cancellationToken);
        var matched = SuggestionEngine.Match(first, lists.Candidates, lists.Blocks, input, effective.SuggestionMinInputLength, max);
        return matched.Count == 0 ? matched : FindingVisible(indexName, languageName, matched, cancellationToken);
    }

    /// <summary>
    /// The suggestions whose every word occurs in a document the current visitor may see and that find at least one such document, counted with
    /// the query a search for each would run (stopwords removed; no synonyms, typo variants, rules or filters), so neither a search only hidden
    /// documents answer nor a hidden word riding along with a visible one is offered. An index without the access field while
    /// secured items are not indexed keeps every suggestion, unless the site registered an access filter for it.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The requested language, told to the site's access filters; null for every language.</param>
    /// <param name="suggestions">The suggestions to check, at most <see cref="ISuiteSuggestions.MaxResultsLimit"/>, so each request runs at most that many counts.</param>
    /// <param name="cancellationToken">Checked before the index is read.</param>
    /// <returns>The suggestions kept, in order.</returns>
    /// <exception cref="Exception">Index read failures propagate.</exception>
    private IReadOnlyList<string> FindingVisible(string indexName, string? languageName, IReadOnlyList<string> suggestions, CancellationToken cancellationToken)
    {
        if (indexManager.GetIndex(indexName) is not { } index)
        {
            return suggestions;
        }

        var stopwordSet = stopwords.GetStopwords(indexName);
        cancellationToken.ThrowIfCancellationRequested();
        return searchService.UseSearcher(index, searcher =>
        {
            if (VisitorAccess(indexName, languageName is null ? null : Listed(index, languageName)).Filter(MultiFields.GetMergedFieldInfos(searcher.IndexReader)) is not { } filter)
            {
                return suggestions;
            }

            var visible = new VisibleDocuments(searcher.IndexReader, filter);
            IReadOnlyList<string> fields = [.. indexSettings.GetOrDefaults(indexName).FieldWeights.Select(field => field.Key)];
            return (IReadOnlyList<string>)[.. suggestions.Where(suggestion =>
            {
                string text = StopwordEngine.Remove(stopwordSet, suggestion).Text;

                // The count ORs the words, so one visible word would carry a word only hidden documents hold; each word is checked alone.
                if (!text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word => visible.ContainsWord(word, fields, index.LuceneAnalyzer)))
                {
                    return false;
                }

                var collector = new TotalHitCountCollector();
                var query = queryFactory.Create(indexName, text, index.LuceneAnalyzer);
                searcher.Search(SearchExecutor.Restricted(query, filter), collector);
                return collector.TotalHits > 0;
            })];
        });
    }

    /// <summary>The current visitor's access, built as for a search of <paramref name="indexName"/>.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The language as the index lists it, or null for every language.</param>
    /// <returns>The access.</returns>
    private SuiteVisitorAccess VisitorAccess(string indexName, string? languageName) =>
        SuiteVisitorAccess.Of(new SuiteSearchRequest { IndexName = indexName, LanguageName = languageName }, services, clock.GetUtcNow().UtcDateTime);

    /// <inheritdoc />
    public async Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, string? languageName = null, CancellationToken cancellationToken = default)
    {
        // Checked before anything is cached, as for SuggestAsync, so arbitrary names from public callers never create cache entries.
        if (queryText is null || queryText.Length > ISuiteSuggestions.MaxInputLength || SynonymEngine.MatchKey(queryText).Length == 0
            || string.IsNullOrWhiteSpace(indexName) || indexManager.GetIndex(indexName) is not { } index)
        {
            return null;
        }

        string? language = null;
        if (languageName is not null && (language = Listed(index, languageName)) is null)
        {
            return null;
        }

        var settings = indexSettings.GetOrDefaults(indexName);
        var lists = await LoadListsAsync(indexName, languageName, cancellationToken);
        var stopwordSet = stopwords.GetStopwords(indexName);

        // Corrected and counted from the text a search would run with: the index's stopwords removed exactly as search removes them.
        string searchText = StopwordEngine.Remove(stopwordSet, queryText).Text;

        var visitor = VisitorAccess(indexName, language);

        // The searcher is borrowed once, for the corrections and the result check of either source; Lucene's read takes no token, so
        // cancellation is checked just before it.
        cancellationToken.ThrowIfCancellationRequested();
        return searchService.UseSearcher(index, searcher =>
        {
            // As in a search: words and counts come only from documents the visitor may see, when the index records who may see them.
            var filter = visitor.Filter(MultiFields.GetMergedFieldInfos(searcher.IndexReader));
            var visible = filter is null ? null : new VisibleDocuments(searcher.IndexReader, filter);
            Query? counted = SearchExecutor.LanguageFilter(language) is { } languageFilter
                ? (filter is null ? languageFilter : new BooleanQuery { { languageFilter, Occur.MUST }, { filter, Occur.MUST } })
                : filter;
            return DidYouMeanEngine.Pick(
                queryText,
                lists,
                settings.Typos,
                typed => DidYouMeanEngine.FromIndexTerms(typed, searchText, settings, searcher.IndexReader, index.LuceneAnalyzer, visible),
                SearchExecutor.FindsMore(queryFactory, indexName, index.LuceneAnalyzer, searcher, stopwordSet, searchText, counted,
                    visible, [.. settings.FieldWeights.Select(field => field.Key)]));
        });
    }

    /// <summary>Returns the index's suggestion candidates in a language and its blocklist from Kentico's cache, loading them on a miss.</summary>
    /// <param name="indexName">Index whose lists are loaded; the cache key ignores case.</param>
    /// <param name="languageName">
    /// Language whose searches are the candidates; null for every search. A language the index does not list (or an index that does not
    /// exist) gets no candidates and no cache entry; the blocklist applies to every language.
    /// </param>
    /// <param name="cancellationToken">Cancels the load; checked first, so a canceled caller never reads even a cached entry.</param>
    /// <returns>The candidates (cached per language for <see cref="SuiteSuggestionOptions.CacheMinutes"/>) and the blocklist (cleared by any blocklist change).</returns>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    /// <exception cref="Exception">Database failures propagate.</exception>
    internal virtual async Task<SuggestionLists> LoadListsAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = options.Value.Suggestions;
        string cacheKey = indexName.ToLowerInvariant();
        var (refused, language) = CacheLanguage(indexName, languageName);
        IReadOnlyList<SuggestionCandidate> candidates = refused
            ? []
            : await cache.LoadAsync(
                (_, token) => LoadCandidates(indexName, language, settings, token),
                new CacheSettings(settings.CacheMinutes, "lucenesuite", "suggestions", cacheKey, language?.ToLowerInvariant() ?? string.Empty),
                cancellationToken);
        var blocks = await cache.LoadAsync(
            (cacheSettings, token) =>
            {
                cacheSettings.CacheDependency = CacheHelper.GetCacheDependency($"{BlockedSuggestionInfo.OBJECT_TYPE}|all");
                return LoadBlocks(blocklist, indexName, token);
            },
            new CacheSettings(settings.CacheMinutes, "lucenesuite", "blockedsuggestions", cacheKey),
            cancellationToken);
        return new SuggestionLists(candidates, blocks);
    }

    /// <summary>Returns the index's curated suggestions for a language from Kentico's cache, loading them on a miss.</summary>
    /// <param name="indexName">Index whose suggestions are loaded; the cache key ignores case.</param>
    /// <param name="languageName">
    /// Language whose visitors are served: its suggestions and those for every language. Null serves every suggestion of the index. A language
    /// the index does not list gets none and no cache entry, as for the candidates.
    /// </param>
    /// <param name="cancellationToken">Cancels the load; checked first.</param>
    /// <returns>
    /// The enabled suggestions in their order, each match key once; cached per index and language like the candidates, and cleared at once by
    /// any change of a curated suggestion.
    /// </returns>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    /// <exception cref="Exception">Database failures propagate.</exception>
    internal virtual async Task<IReadOnlyList<CuratedSuggestion>> LoadCuratedAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (refused, language) = CacheLanguage(indexName, languageName);
        if (refused)
        {
            return [];
        }

        var published = await cache.LoadAsync(
            (cacheSettings, token) =>
            {
                cacheSettings.CacheDependency = CacheHelper.GetCacheDependency($"{CuratedSuggestionInfo.OBJECT_TYPE}|all");
                return LoadCurated(indexName, language, token);
            },
            new CacheSettings(options.Value.Suggestions.CacheMinutes, "lucenesuite", "curatedsuggestions", indexName.ToLowerInvariant(), language?.ToLowerInvariant() ?? string.Empty),
            cancellationToken);
        return published.At(clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>The last <see cref="SuiteSuggestionOptions.WindowDays"/> complete UTC days, ending yesterday.</summary>
    internal (DateOnly From, DateOnly To) Window(SuiteSuggestionOptions settings)
    {
        var to = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-1);
        return (to.AddDays(1 - settings.WindowDays), to);
    }

    /// <summary>The language a list is loaded and cached for; the language comes from public requests, so only one the index lists may become part of a cache key.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The requested language; null for every language.</param>
    /// <returns>Refused when a language was requested that the index does not list (or the index does not exist); otherwise the index's spelling of it, or null.</returns>
    private (bool Refused, string? Language) CacheLanguage(string indexName, string? languageName)
    {
        string? language = languageName is null ? null : Listed(indexManager.GetIndex(indexName), languageName);
        return (languageName is not null && language is null, language);
    }

    /// <summary>The index's spelling of a language it lists.</summary>
    /// <param name="index">The index; null when it does not exist.</param>
    /// <param name="languageName">The requested language's code name, compared ignoring case.</param>
    /// <returns>The listed name; null when the index does not exist or does not list the language.</returns>
    private static string? Listed(LuceneIndex? index, string languageName) =>
        index?.LanguageNames.Find(name => string.Equals(name, languageName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the suggestion candidates of an index from the daily rows of the suggestion window, leaving out the excluded sources' rows.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">Only rows recorded in this language are read; null reads every row, whatever its language.</param>
    /// <param name="settings">The window, thresholds and candidate cap.</param>
    /// <param name="cancellationToken">Cancels the database read.</param>
    /// <returns>The filtered, merged candidates, most searched first.</returns>
    private async Task<IReadOnlyList<SuggestionCandidate>> LoadCandidates(string indexName, string? languageName, SuiteSuggestionOptions settings, CancellationToken cancellationToken)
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
            // All searches; segment rows repeat their counts.
            .WhereEquals(nameof(SearchDailyInfo.SegmentID), 0)
            .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(from))
            .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(to))
            .WhereNotEmpty(nameof(SearchDailyInfo.QueryText))
            .WhereNotContains(nameof(SearchDailyInfo.QueryText), QueryScrubber.EmailPlaceholder)
            .WhereNotContains(nameof(SearchDailyInfo.QueryText), QueryScrubber.NumberPlaceholder)
            // Excluded sources neither feed candidates nor count toward either threshold.
            .ExceptSources(settings.ExcludedSources)
            .WhereIn(nameof(SearchDailyInfo.QueryText), Surfacing.Query(daily, indexName, options.Value.Analytics.Surfacing, settings.ExcludedSources))
            .GroupBy(nameof(SearchDailyInfo.QueryText))
            .Having(string.Create(CultureInfo.InvariantCulture, $"SUM([{searches}]) >= {settings.MinSearches} AND SUM([{zero}]) < {settings.MaxNoResultRate:R} * SUM([{searches}])"))
            .OrderByDescending(searches)
            .OrderByAscending(nameof(SearchDailyInfo.QueryText));
        if (languageName is not null)
        {
            // Rows recorded without a language are left out: their language is unknown.
            query = query.WhereEquals(nameof(SearchDailyInfo.LanguageName), languageName);
        }

        var rows = await query.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return SuggestionEngine.Candidates(
            rows.Select(row => new SuggestionRow(
                row.QueryText,
                ValidationHelper.GetLong(row.GetValue(searches), 0, CultureInfo.InvariantCulture),
                ValidationHelper.GetLong(row.GetValue(zero), 0, CultureInfo.InvariantCulture))),
            settings);
    }

    /// <summary>Reads the curated suggestions of an index that apply to a language, from the index's first <see cref="CuratedSuggestionInfo.MaxPerIndex"/> rows.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">Rows of this language and rows for every language are kept; null keeps every row.</param>
    /// <param name="cancellationToken">Cancels the database read.</param>
    /// <returns>The published and scheduled rows, which give the suggestions live at a moment in their order, each match key once.</returns>
    private async Task<PublishedSet<CuratedRow, IReadOnlyList<CuratedSuggestion>>> LoadCurated(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        // The cap is taken over the whole index before the language filter, so every language reads from the same first rows; rows past it,
        // as a restore or a race between two adds can leave, are never suggested.
        var rows = await curated.Get()
            .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
            .Columns(
                nameof(CuratedSuggestionInfo.LanguageName),
                nameof(CuratedSuggestionInfo.Text),
                nameof(CuratedSuggestionInfo.PublishedFromUtc),
                nameof(CuratedSuggestionInfo.PublishedUntilUtc),
                nameof(CuratedSuggestionInfo.SortOrder))
            .OrderByAscending(nameof(CuratedSuggestionInfo.SortOrder), nameof(CuratedSuggestionInfo.Text))
            .TopN(CuratedSuggestionInfo.MaxPerIndex)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return new PublishedSet<CuratedRow, IReadOnlyList<CuratedSuggestion>>(
            [.. rows
                .Where(row => languageName is null || row.LanguageName is null || string.Equals(row.LanguageName, languageName, StringComparison.OrdinalIgnoreCase))
                .Select(row => (row.Publication(), new CuratedRow(row.Text, row.SortOrder)))],
            SuggestionEngine.Curated);
    }

    /// <summary>Reads an index's blocklist from the database, uncached; suggestions and the admin's checks read the same list.</summary>
    /// <param name="blocklist">Kentico provider of blocked suggestions.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="cancellationToken">Cancels the database read.</param>
    /// <returns>The entries with a match key; an entry without one blocks nothing.</returns>
    internal static async Task<IReadOnlyCollection<SuggestionBlock>> LoadBlocks(IInfoProvider<BlockedSuggestionInfo> blocklist, string indexName, CancellationToken cancellationToken)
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
