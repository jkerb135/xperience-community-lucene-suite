using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Chat;

/// <summary>What a no-result search lacks, as the chat client judged it.</summary>
internal enum AiTriageKind
{
    Typo,
    MissingSynonym,
    MissingContent,
    OutOfScope,
}

/// <summary>Why a suggestion candidate should be blocked, as the chat client judged it.</summary>
internal enum AiFlagReason
{
    Offensive,
    PersonalData,
    SensitiveTopic,
}

/// <summary>Whether a review ran: done, refused because AI review is off or no chat client is registered, or failed at the chat client.</summary>
internal enum AiReviewStatus
{
    Done,
    Off,
    Failed,
}

/// <summary>A reported query and its searches, as a review reads it.</summary>
/// <param name="Text">The query text as the reports recorded it.</param>
/// <param name="Searches">Its searches (no-result searches for triage).</param>
internal sealed record AiReviewQuery(string Text, long Searches);

/// <summary>A no-result search with the chat client's kind.</summary>
/// <param name="Query">The query text as the reports recorded it.</param>
/// <param name="Searches">Its no-result searches in the range.</param>
/// <param name="Kind">What it lacks.</param>
/// <param name="Suggestion">The corrected spelling, the synonym or the topic; null when the chat client gave none.</param>
internal sealed record AiTriageRow(string Query, long Searches, AiTriageKind Kind, string? Suggestion);

/// <summary>A synonym the chat client proposed, valid by the synonym editor's rules and not one the index already has.</summary>
/// <param name="Kind"><see cref="SynonymSerializer.TwoWay"/> or <see cref="SynonymSerializer.OneWay"/>.</param>
/// <param name="Input">The words a one-way synonym expands; null for two-way.</param>
/// <param name="Terms">The terms as the editor would save them.</param>
/// <param name="Fixes">The reported queries it would help, as the reports recorded them.</param>
/// <param name="Searches">The searches of those queries.</param>
internal sealed record AiSynonymProposal(string Kind, string? Input, IReadOnlyList<string> Terms, IReadOnlyList<string> Fixes, long Searches);

/// <summary>A suggestion candidate the chat client flagged for the blocklist.</summary>
/// <param name="Suggestion">The candidate's text as the suggestions show it.</param>
/// <param name="Searches">Its searches in the suggestion window.</param>
/// <param name="Reason">Why it should be blocked.</param>
internal sealed record AiFlaggedSuggestion(string Suggestion, long Searches, AiFlagReason Reason);

/// <summary>The outcome of a review: its status and, when done, its rows.</summary>
/// <typeparam name="T">The row type.</typeparam>
/// <param name="Status">Whether the review ran.</param>
/// <param name="Rows">The rows; empty unless <see cref="AiReviewStatus.Done"/>.</param>
internal sealed record AiReviewOutcome<T>(AiReviewStatus Status, IReadOnlyList<T> Rows);

/// <summary>A search result an AI draft grades: what the editor sees of it in the grading panel.</summary>
/// <param name="ItemGuid">The item.</param>
/// <param name="Title">Its title.</param>
/// <param name="Summary">Its stored summary text; null when it has none.</param>
internal sealed record AiGradeInput(Guid ItemGuid, string Title, string? Summary);

/// <summary>A relevance grade the chat client drafted for a result.</summary>
/// <param name="ItemGuid">The graded item, one of those sent.</param>
/// <param name="Grade">0 (not relevant) to 3 (perfect).</param>
internal sealed record AiDraftGrade(Guid ItemGuid, int Grade);

/// <summary>
/// Reviews an index's reported searches with the site's registered <see cref="IChatClient"/> for Search reports, when the index has AI review on:
/// sorts no-result searches by what they lack, proposes synonyms, and flags suggestion candidates for the blocklist; for the Relevance page it
/// drafts grades of a search's results. The chat client receives query texts with emails and long numbers masked, their counts, the index's
/// synonyms, frequent terms of public documents, and the titles and summaries of public results; nothing about visitors. Its answer is only data: rows about anything that was not sent are dropped, and nothing is saved.
/// </summary>
/// <param name="services">Resolves the optional chat client.</param>
/// <param name="reports">Reads the reported queries.</param>
/// <param name="synonyms">Reads the index's synonyms.</param>
/// <param name="suggestions">Reads the suggestion candidates and the blocklist.</param>
/// <param name="indexes">Kentico's indexes, for the frequent terms.</param>
/// <param name="searchService">Kentico's searcher access, for the frequent terms.</param>
/// <param name="indexSettings">Tells whether the index has AI review on, and its searched fields.</param>
/// <param name="options">The <c>LuceneSuite:Chat</c> limits.</param>
/// <param name="timeProvider">Times the call and the failure log throttle.</param>
/// <param name="logger">Receives failures, without any text, at most one a minute.</param>
internal sealed class AiReviewService(IServiceProvider services, SearchReportService reports, IInfoProvider<SynonymInfo> synonyms, SuggestionSource suggestions,
    ILuceneIndexManager indexes, ILuceneSearchService searchService, IndexSettingsProvider indexSettings, IOptions<SuiteSearchOptions> options,
    TimeProvider timeProvider, ILogger<AiReviewService> logger)
{
    /// <summary>Most frequent index terms a synonym review sends.</summary>
    internal const int MaxTerms = 200;

    /// <summary>Most existing synonyms a synonym review sends.</summary>
    internal const int MaxExistingSynonyms = 200;

    /// <summary>Longest suggestion text kept from an answer.</summary>
    internal const int MaxSuggestionLength = 100;

    /// <summary>Most characters of a result's summary a relevance draft sends.</summary>
    internal const int MaxSummaryLength = 500;

    // Terms read per field by document frequency before each is counted again over public documents only.
    private const int PreselectedTerms = 1000;

    private static readonly Dictionary<string, AiTriageKind> TriageKinds = new(StringComparer.Ordinal)
    {
        ["typo"] = AiTriageKind.Typo,
        ["missing_synonym"] = AiTriageKind.MissingSynonym,
        ["missing_content"] = AiTriageKind.MissingContent,
        ["out_of_scope"] = AiTriageKind.OutOfScope,
    };

    private static readonly Dictionary<string, AiFlagReason> FlagReasons = new(StringComparer.Ordinal)
    {
        ["offensive"] = AiFlagReason.Offensive,
        ["personal_data"] = AiFlagReason.PersonalData,
        ["sensitive_topic"] = AiFlagReason.SensitiveTopic,
    };

    private readonly LogThrottle logThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>Whether Search reports offers AI review of <paramref name="indexName"/>: the index has it on and a chat client is registered.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>True when a review may run.</returns>
    public bool IsAvailable(string indexName) => indexSettings.GetOrDefaults(indexName).AiReview && services.GetService<IChatClient>() is not null;

    /// <summary>Sorts the index's no-result searches of a range by what they lack, those with the most no-result searches first.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="languageName">The language whose searches are read; null for every language.</param>
    /// <param name="withoutLanguage">Read only searches recorded without a language.</param>
    /// <param name="segmentId">The report segment; 0 for all searches.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The rows in the reports' order; <see cref="AiReviewStatus.Off"/> or <see cref="AiReviewStatus.Failed"/> with none.</returns>
    /// <exception cref="ArgumentException">When the range or segment is not valid for the reports.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<AiReviewOutcome<AiTriageRow>> TriageAsync(string indexName, DateOnly from, DateOnly to, string? languageName, bool withoutLanguage, int segmentId,
        CancellationToken cancellationToken)
    {
        int max = options.Value.Chat.ReviewMaxItems;
        return RunAsync(indexName, "no-result triage", () => NoResultQueries(indexName, from, to, languageName, withoutLanguage, segmentId, max),
            (chat, queries, token) => TriageAsync(chat, queries, max, token), cancellationToken);
    }

    /// <summary>Proposes synonyms for the index's no-result and least-clicked searches of a range.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="from">First UTC day.</param>
    /// <param name="to">Last UTC day.</param>
    /// <param name="languageName">The language whose searches are read; null for every language.</param>
    /// <param name="withoutLanguage">Read only searches recorded without a language.</param>
    /// <param name="segmentId">The report segment; 0 for all searches.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The valid, new proposals; <see cref="AiReviewStatus.Off"/> or <see cref="AiReviewStatus.Failed"/> with none.</returns>
    /// <exception cref="ArgumentException">When the range or segment is not valid for the reports.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<AiReviewOutcome<AiSynonymProposal>> ProposeSynonymsAsync(string indexName, DateOnly from, DateOnly to, string? languageName, bool withoutLanguage,
        int segmentId, CancellationToken cancellationToken)
    {
        int max = options.Value.Chat.ReviewMaxItems;
        int maxTerms = options.Value.Chat.MaxSynonymTerms;
        return RunAsync(indexName, "synonym proposals", () =>
            {
                var noResults = NoResultQueries(indexName, from, to, languageName, withoutLanguage, segmentId, max);
                var lowClicks = reports.Queries(indexName, from, to, QuerySort.LowestCtr, 0, max, default, languageName, withoutLanguage, segmentId).Rows
                    .Where(row => !row.IsBrowse && !string.IsNullOrEmpty(row.QueryText))
                    .Select(row => new AiReviewQuery(row.QueryText!, row.Searches));
                return (Queries: (IReadOnlyList<AiReviewQuery>)[.. noResults.Concat(lowClicks).DistinctBy(query => query.Text, StringComparer.OrdinalIgnoreCase)],
                    Existing: ExistingSynonyms(indexName),
                    Terms: FrequentPublicTerms(indexName));
            },
            (chat, input, token) => ProposeSynonymsAsync(chat, indexName, input.Queries, input.Existing, input.Terms, max, maxTerms, token), cancellationToken);
    }

    /// <summary>Flags the index's suggestion candidates in a language that should be blocked, those with the most searches first.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="languageName">The language whose candidates are read; null for every search.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The flagged candidates; <see cref="AiReviewStatus.Off"/> or <see cref="AiReviewStatus.Failed"/> with none.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<AiReviewOutcome<AiFlaggedSuggestion>> ScreenSuggestionsAsync(string indexName, string? languageName, CancellationToken cancellationToken)
    {
        int max = options.Value.Chat.ReviewMaxItems;
        // Read only when a review may run; RunAsync refuses before reading otherwise.
        var lists = IsAvailable(indexName) ? await suggestions.LoadListsAsync(indexName, languageName, cancellationToken) : null;
        return await RunAsync(indexName, "suggestion screening", () =>
            {
                // Candidates already on the blocklist are never shown, so they need no review.
                return (IReadOnlyList<AiReviewQuery>)[.. lists!.Candidates
                    .Where(candidate => !SuggestionEngine.IsBlocked(candidate.Key, lists.Blocks))
                    .OrderByDescending(candidate => candidate.Searches)
                    .Select(candidate => new AiReviewQuery(candidate.Text, candidate.Searches))];
            },
            (chat, candidates, token) => ScreenSuggestionsAsync(chat, candidates, max, token), cancellationToken);
    }

    /// <summary>Drafts relevance grades for a search's results, for a person to confirm; nothing is saved.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="query">The search as graded.</param>
    /// <param name="results">The results the editor sees, best first.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>A grade for each sent result the answer graded within 0 to 3, in the results' order; <see cref="AiReviewStatus.Off"/> or
    /// <see cref="AiReviewStatus.Failed"/> with none.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<AiReviewOutcome<AiDraftGrade>> DraftGradesAsync(string indexName, string query, IReadOnlyList<AiGradeInput> results, CancellationToken cancellationToken) =>
        RunAsync(indexName, "relevance drafts", () => results, (chat, input, token) => DraftGradesAsync(chat, query, input, token), cancellationToken);

    /// <summary>
    /// Runs one review: refuses when AI review is off or no chat client is registered, reads its input, then asks the chat client within
    /// <see cref="SuiteChatOptions.ReviewTimeout"/>.
    /// </summary>
    /// <typeparam name="TInput">What the review sends.</typeparam>
    /// <typeparam name="TRow">The row type.</typeparam>
    /// <param name="indexName">The index.</param>
    /// <param name="feature">The review's name, for the failure log.</param>
    /// <param name="read">Reads the input; its exceptions propagate.</param>
    /// <param name="review">Asks the chat client and validates the answer.</param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The outcome; a failed, timed-out or unreadable answer is <see cref="AiReviewStatus.Failed"/> (logged with the exception's type only).</returns>
    private async Task<AiReviewOutcome<TRow>> RunAsync<TInput, TRow>(string indexName, string feature, Func<TInput> read,
        Func<IChatClient, TInput, CancellationToken, Task<IReadOnlyList<TRow>>> review, CancellationToken cancellationToken)
    {
        if (!indexSettings.GetOrDefaults(indexName).AiReview || services.GetService<IChatClient>() is not { } chat)
        {
            return new(AiReviewStatus.Off, []);
        }

        var input = read();
        var timeout = options.Value.Chat.ReviewTimeout;
        try
        {
            // The client gets the timeout through its token; WaitAsync stops waiting for one that ignores it.
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            return new(AiReviewStatus.Done, await review(chat, input, timeoutSource.Token).WaitAsync(timeout, timeProvider, cancellationToken));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (logThrottle.ShouldLog())
            {
                // The client's exception message may quote the search texts, so only its type is logged.
                logger.LogWarning("Lucene Suite AI review ({Feature}) of index {Index} failed ({ExceptionType}); further failures are suppressed for a minute.",
                    feature, indexName, exception.GetType().FullName);
            }

            return new(AiReviewStatus.Failed, []);
        }
    }

    /// <summary>The index's queries with no-result searches in a range, most first; the browse row and blank texts left out.</summary>
    /// <returns>At most <paramref name="max"/> queries with their no-result searches.</returns>
    private IReadOnlyList<AiReviewQuery> NoResultQueries(string indexName, DateOnly from, DateOnly to, string? languageName, bool withoutLanguage, int segmentId, int max) =>
        [.. reports.Queries(indexName, from, to, QuerySort.NoResults, 0, max, default, languageName, withoutLanguage, segmentId).Rows
            .Where(row => row.ZeroResultSearches > 0 && !row.IsBrowse && !string.IsNullOrEmpty(row.QueryText))
            .Select(row => new AiReviewQuery(row.QueryText!, row.ZeroResultSearches))];

    /// <summary>The index's valid synonyms live now, oldest first.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>At most <see cref="MaxExistingSynonyms"/>; reads the synonym table.</returns>
    private IReadOnlyList<SynonymDefinition> ExistingSynonyms(string indexName) =>
        [.. synonyms.Get()
            .WhereEquals(nameof(SynonymInfo.IndexName), indexName)
            .WhereNotNull(nameof(SynonymInfo.PublishedFromUtc))
            .OrderBy(nameof(SynonymInfo.SynonymID))
            .GetEnumerableTypedResult()
            .Where(row => row.Publication().IsLiveAt(timeProvider.GetUtcNow().UtcDateTime))
            .Take(MaxExistingSynonyms)
            .Select(row => row.ToDefinition().Definition)
            .OfType<SynonymDefinition>()];

    /// <summary>The most frequent terms of the index's searched fields in public documents; none when the index is gone.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>At most <see cref="MaxTerms"/> terms; reads the index files.</returns>
    private IReadOnlyList<string> FrequentPublicTerms(string indexName)
    {
        if (indexes.GetIndex(indexName) is not { } index)
        {
            return [];
        }

        IReadOnlyList<string> fields = [.. indexSettings.GetOrDefaults(indexName).FieldWeights.Select(field => field.Key)];
        var access = SuiteVisitorAccess.Public(indexName, services);
        return searchService.UseSearcher(index, searcher => PublicTerms(searcher.IndexReader, access, fields, MaxTerms));
    }

    /// <summary>
    /// The most frequent terms of <paramref name="fields"/> counted over public documents only, so a word only restricted documents hold never
    /// leaves the site. Public is what a visitor who is not signed in may search, failing closed: a document without the access field is not
    /// public in an index that has the field, and nothing is when the index lacks the field while secured items are indexed. Each field's <c>1000</c> terms with the highest document frequency are counted again over public documents; terms with
    /// fewer than three characters, without a letter, or that masking would change (such as long numbers) are skipped.
    /// </summary>
    /// <param name="reader">The index reader; nothing is modified.</param>
    /// <param name="access">The access of a visitor who is not signed in (<see cref="SuiteVisitorAccess.Public"/>).</param>
    /// <param name="fields">The searched fields.</param>
    /// <param name="max">Most terms returned.</param>
    /// <returns>The terms by public document count, highest first, then ordinally.</returns>
    /// <exception cref="Exception">Index read failures propagate.</exception>
    internal static IReadOnlyList<string> PublicTerms(IndexReader reader, SuiteVisitorAccess access, IReadOnlyList<string> fields, int max)
    {
        // No filter: the index holds no secured document, so every document is public.
        var visible = new VisibleDocuments(reader, access.Filter(reader) ?? new MatchAllDocsQuery());
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string field in fields)
        {
            if (MultiFields.GetTerms(reader, field) is not { } terms)
            {
                continue;
            }

            // A min-heap by document frequency keeps the field's most frequent terms.
            var top = new PriorityQueue<(string Text, BytesRef Bytes), int>();
            var termsEnum = terms.GetEnumerator();
            while (termsEnum.MoveNext())
            {
                string text = termsEnum.Term.Utf8ToString();
                int frequency = termsEnum.DocFreq;
                if (!Usable(text) || (top.Count >= PreselectedTerms && top.TryPeek(out _, out int least) && frequency <= least))
                {
                    continue;
                }

                if (top.Count >= PreselectedTerms)
                {
                    top.Dequeue();
                }

                top.Enqueue((text, BytesRef.DeepCopyOf(termsEnum.Term)), frequency);
            }

            while (top.TryDequeue(out var term, out _))
            {
                int count = visible.Count(field, term.Bytes);
                if (count > 0)
                {
                    counts[term.Text] = Math.Max(counts.GetValueOrDefault(term.Text), count);
                }
            }
        }

        return [.. counts.OrderByDescending(term => term.Value).ThenBy(term => term.Key, StringComparer.Ordinal).Take(max).Select(term => term.Key)];

        static bool Usable(string text) => text.Length >= 3 && text.Any(char.IsLetter) && QueryScrubber.Mask(text) == text;
    }

    /// <summary>Asks the chat client what each no-result query lacks.</summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="queries">The queries, most no-result searches first.</param>
    /// <param name="max">Most queries sent.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A row for each sent query the answer classified with a known kind, in the queries' order.</returns>
    /// <exception cref="JsonException">When the answer is not JSON.</exception>
    internal static async Task<IReadOnlyList<AiTriageRow>> TriageAsync(IChatClient chat, IReadOnlyList<AiReviewQuery> queries, int max, CancellationToken cancellationToken)
    {
        var sent = Masked(queries, max);
        if (sent.Count == 0)
        {
            return [];
        }

        using var answer = await AskAsync(chat, """
            You sort a site search's no-result searches by what they lack. For each search, answer one kind:
            "typo" (misspelled; suggestion: the corrected spelling), "missing_synonym" (the site likely has it under another word; suggestion: that word),
            "missing_content" (the site likely has nothing on it; suggestion: the topic), or "out_of_scope" (not something this site would offer; no suggestion).
            Use the searches exactly as given. Answer with JSON only: {"queries": [{"query": "...", "kind": "...", "suggestion": "..."}]}.
            """, new { searches = sent.Select(query => new { query = query.Key, count = query.Value.Searches }) }, Schema(new Dictionary<string, object>
        {
            ["queries"] = Array(new Dictionary<string, object>
            {
                ["query"] = new { type = "string" },
                ["kind"] = new { type = "string", @enum = TriageKinds.Keys },
                ["suggestion"] = new { type = "string" },
            }, "query", "kind"),
        }), "no_result_triage", cancellationToken);

        var rows = new Dictionary<string, AiTriageRow>(StringComparer.Ordinal);
        foreach (var item in Items(answer.RootElement, "queries"))
        {
            if (Text(item, "query") is { } query && sent.TryGetValue(query, out var match) && !rows.ContainsKey(query)
                && Text(item, "kind") is { } kind && TriageKinds.TryGetValue(kind, out var triageKind))
            {
                rows[query] = new AiTriageRow(match.Text, match.Searches, triageKind, Suggestion(Text(item, "suggestion")));
            }
        }

        return [.. sent.Keys.Where(rows.ContainsKey).Select(query => rows[query])];
    }

    /// <summary>Asks the chat client for synonyms that would help the queries.</summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="indexName">The index, for the synonym rules.</param>
    /// <param name="queries">The queries, most searches first.</param>
    /// <param name="existing">The index's synonyms, sent so the answer adds to them; a proposal equal to one is dropped.</param>
    /// <param name="terms">Frequent terms of the index's public documents, the words the site uses.</param>
    /// <param name="max">Most queries sent.</param>
    /// <param name="maxTerms">Most terms of a kept proposal.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Each proposal valid by the synonym rules, of at most <paramref name="maxTerms"/> terms, new, and helping at least one sent query, with those queries.</returns>
    /// <exception cref="JsonException">When the answer is not JSON.</exception>
    internal static async Task<IReadOnlyList<AiSynonymProposal>> ProposeSynonymsAsync(IChatClient chat, string indexName, IReadOnlyList<AiReviewQuery> queries,
        IReadOnlyList<SynonymDefinition> existing, IReadOnlyList<string> terms, int max, int maxTerms, CancellationToken cancellationToken)
    {
        var sent = Masked(queries, max);
        if (sent.Count == 0)
        {
            return [];
        }

        using var answer = await AskAsync(chat, $$"""
            You propose search synonyms for a site search, so the searches given find what the site has. "twoWay": every term finds the others.
            "oneWay": the input also finds the terms, not the reverse. Prefer words from the site's terms. Propose only synonyms the existing ones
            do not already cover. Each proposal lists the given searches it would help, exactly as given. At most {{maxTerms}} terms each.
            Answer with JSON only: {"synonyms": [{"kind": "twoWay", "input": null, "terms": ["...", "..."], "fixes": ["..."]}]}.
            """, new
        {
            searches = sent.Select(query => new { query = query.Key, count = query.Value.Searches }),
            existingSynonyms = existing.Select(synonym => new { kind = KindName(synonym.Kind), input = synonym.Input, terms = synonym.Terms }),
            siteTerms = terms,
        }, Schema(new Dictionary<string, object>
        {
            ["synonyms"] = Array(new Dictionary<string, object>
            {
                ["kind"] = new { type = "string", @enum = new[] { SynonymSerializer.TwoWay, SynonymSerializer.OneWay } },
                ["input"] = new { type = new[] { "string", "null" } },
                ["terms"] = new { type = "array", items = new { type = "string" } },
                ["fixes"] = new { type = "array", items = new { type = "string" } },
            }, "kind", "terms", "fixes"),
        }), "synonym_proposals", cancellationToken);

        var known = existing.Select(Key).ToHashSet(StringComparer.Ordinal);
        var proposals = new List<AiSynonymProposal>();
        foreach (var item in Items(answer.RootElement, "synonyms"))
        {
            var fixes = Strings(item, "fixes").Distinct(StringComparer.Ordinal).Where(sent.ContainsKey).Select(fix => sent[fix]).ToList();
            string termsJson = JsonSerializer.Serialize(Strings(item, "terms").ToList());
            // The synonym editor's own rules (kind, input, term count, length and words per term), then the review's tighter term count: a large
            // set tends to join unrelated searches.
            if (fixes.Count == 0 || SynonymSerializer.Parse(0, indexName, Text(item, "kind"), Given(Text(item, "input")), termsJson).Definition is not { } definition
                || definition.Terms.Count > maxTerms || !known.Add(Key(definition)))
            {
                continue;
            }

            proposals.Add(new AiSynonymProposal(KindName(definition.Kind), definition.Input, definition.Terms,
                [.. fixes.Select(fix => fix.Text)], fixes.Sum(fix => fix.Searches)));
        }

        return proposals;

        // Synonyms are equal when their kind, input and terms match as searches match them.
        static string Key(SynonymDefinition synonym) => string.Join('\n',
            [KindName(synonym.Kind), SynonymEngine.MatchKey(synonym.Input), .. synonym.Terms.Select(SynonymEngine.MatchKey).Order(StringComparer.Ordinal)]);
    }

    /// <summary>Asks the chat client which suggestion candidates should be blocked.</summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="candidates">The candidates, most searches first.</param>
    /// <param name="max">Most candidates sent.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sent candidates the answer flagged with a known reason, in the candidates' order.</returns>
    /// <exception cref="JsonException">When the answer is not JSON.</exception>
    internal static async Task<IReadOnlyList<AiFlaggedSuggestion>> ScreenSuggestionsAsync(IChatClient chat, IReadOnlyList<AiReviewQuery> candidates, int max,
        CancellationToken cancellationToken)
    {
        var sent = Masked(candidates, max);
        if (sent.Count == 0)
        {
            return [];
        }

        using var answer = await AskAsync(chat, """
            You screen the search suggestions a site shows its visitors as they type. Flag only suggestions that should not be shown:
            "offensive" (rude, hateful or sexual), "personal_data" (a name, address, phone number, email or other detail about a person; {email}
            and {number} are already removed values), or "sensitive_topic" (health, legal or similar matters a visitor may not want suggested to others).
            Use the suggestions exactly as given. Answer with JSON only: {"flagged": [{"suggestion": "...", "reason": "..."}]}.
            """, new { suggestions = sent.Keys }, Schema(new Dictionary<string, object>
        {
            ["flagged"] = Array(new Dictionary<string, object>
            {
                ["suggestion"] = new { type = "string" },
                ["reason"] = new { type = "string", @enum = FlagReasons.Keys },
            }, "suggestion", "reason"),
        }), "suggestion_screening", cancellationToken);

        var flagged = new Dictionary<string, AiFlaggedSuggestion>(StringComparer.Ordinal);
        foreach (var item in Items(answer.RootElement, "flagged"))
        {
            if (Text(item, "suggestion") is { } text && sent.TryGetValue(text, out var match) && !flagged.ContainsKey(text)
                && Text(item, "reason") is { } reason && FlagReasons.TryGetValue(reason, out var flagReason))
            {
                flagged[text] = new AiFlaggedSuggestion(match.Text, match.Searches, flagReason);
            }
        }

        return [.. sent.Keys.Where(flagged.ContainsKey).Select(text => flagged[text])];
    }

    /// <summary>
    /// Asks the chat client to grade each result of a search. It receives the masked search and each result's number, title and summary (cut to
    /// <see cref="MaxSummaryLength"/>), and answers by result number.
    /// </summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="query">The search.</param>
    /// <param name="results">The results, best first.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The first grade within 0 to 3 for each sent result, in the results' order; none for a blank search or no results.</returns>
    /// <exception cref="JsonException">When the answer is not JSON.</exception>
    internal static async Task<IReadOnlyList<AiDraftGrade>> DraftGradesAsync(IChatClient chat, string query, IReadOnlyList<AiGradeInput> results, CancellationToken cancellationToken)
    {
        string text = QueryScrubber.Mask(query).Trim();
        if (text.Length == 0 || results.Count == 0)
        {
            return [];
        }

        using var answer = await AskAsync(chat, """
            You judge how well each result of a site search answers the search, as a person grading relevance would:
            0 = not relevant, 1 = somewhat relevant, 2 = relevant, 3 = a perfect answer. {email} and {number} are removed values.
            Answer with JSON only, one entry per result number: {"grades": [{"result": 1, "grade": 2}]}.
            """, new
        {
            search = text,
            // Results are numbered from 1, so the answer never has to repeat an identifier.
            results = results.Select((result, index) => new { result = index + 1, title = result.Title, summary = Capped(result.Summary) }),
        }, Schema(new Dictionary<string, object>
        {
            ["grades"] = Array(new Dictionary<string, object>
            {
                ["result"] = new { type = "integer" },
                ["grade"] = new { type = "integer", minimum = RelevanceGradeInfo.MinGrade, maximum = RelevanceGradeInfo.MaxGrade },
            }, "result", "grade"),
        }), "relevance_grades", cancellationToken);

        var grades = new Dictionary<int, int>();
        foreach (var item in Items(answer.RootElement, "grades"))
        {
            if (Number(item, "result") is int number and >= 1 && number <= results.Count && !grades.ContainsKey(number)
                && Number(item, "grade") is int grade and >= RelevanceGradeInfo.MinGrade and <= RelevanceGradeInfo.MaxGrade)
            {
                grades[number] = grade;
            }
        }

        return [.. grades.OrderBy(pair => pair.Key).Select(pair => new AiDraftGrade(results[pair.Key - 1].ItemGuid, pair.Value))];
    }

    /// <summary>The texts as sent: masked, blank and repeated masked texts left out, at most <paramref name="max"/>.</summary>
    /// <param name="items">The queries or candidates, in priority order.</param>
    /// <param name="max">Most kept.</param>
    /// <returns>Each sent text with its item, in priority order (an ordered dictionary, so answers are looked up by the exact text sent).</returns>
    private static OrderedDictionary<string, AiReviewQuery> Masked(IReadOnlyList<AiReviewQuery> items, int max)
    {
        var sent = new OrderedDictionary<string, AiReviewQuery>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (sent.Count >= max)
            {
                break;
            }

            string text = QueryScrubber.Mask(item.Text).Trim();
            if (text.Length > 0)
            {
                sent.TryAdd(text, item);
            }
        }

        return sent;
    }

    /// <summary>Sends the instructions and the data as JSON, asking for an answer of <paramref name="schema"/>.</summary>
    /// <param name="chat">The chat client.</param>
    /// <param name="instructions">The system prompt.</param>
    /// <param name="data">The data, serialized as the user message.</param>
    /// <param name="schema">The answer's JSON schema.</param>
    /// <param name="schemaName">The schema's name.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The parsed answer; the caller disposes it.</returns>
    /// <exception cref="JsonException">When the answer is not JSON.</exception>
    private static async Task<JsonDocument> AskAsync(IChatClient chat, string instructions, object data, JsonElement schema, string schemaName, CancellationToken cancellationToken)
    {
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.System, instructions), new ChatMessage(ChatRole.User, JsonSerializer.Serialize(data))],
            new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, schemaName) },
            cancellationToken);
        return JsonDocument.Parse(response.Text);
    }

    /// <summary>A JSON schema of an object with the given array properties, all required.</summary>
    /// <param name="properties">The properties.</param>
    /// <returns>The schema.</returns>
    private static JsonElement Schema(Dictionary<string, object> properties) => JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = properties.Keys,
        ["additionalProperties"] = false,
    });

    /// <summary>A JSON schema of an array of objects with <paramref name="properties"/>.</summary>
    /// <param name="properties">The objects' properties.</param>
    /// <param name="required">The required property names.</param>
    /// <returns>The schema, as an object to embed.</returns>
    private static object Array(Dictionary<string, object> properties, params string[] required) =>
        new { type = "array", items = new { type = "object", properties, required, additionalProperties = false } };

    /// <summary>The objects of <paramref name="root"/>'s array property <paramref name="name"/>; none when it is missing or not an array.</summary>
    private static IEnumerable<JsonElement> Items(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
            : [];

    /// <summary>The string property <paramref name="name"/> of <paramref name="item"/>; null when missing or not a string.</summary>
    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The strings of <paramref name="item"/>'s array property <paramref name="name"/>; other values skipped.</summary>
    private static IEnumerable<string> Strings(JsonElement item, string name) =>
        item.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!)
            : [];

    /// <summary>The whole-number property <paramref name="name"/> of <paramref name="item"/>; null when missing or not a 32-bit integer.</summary>
    private static int? Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    /// <summary>A summary trimmed and cut to <see cref="MaxSummaryLength"/>; null when blank.</summary>
    private static string? Capped(string? text) =>
        text?.Trim() is { Length: > 0 } trimmed ? trimmed[..Math.Min(trimmed.Length, MaxSummaryLength)] : null;

    /// <summary>A suggestion trimmed and cut to <see cref="MaxSuggestionLength"/>; null when there is none (see <see cref="Given"/>).</summary>
    private static string? Suggestion(string? text) =>
        Given(text) is { } trimmed ? trimmed[..Math.Min(trimmed.Length, MaxSuggestionLength)] : null;

    /// <summary>
    /// A text the model gave, trimmed; null when it gave none: missing, blank, or a placeholder word such as <c>null</c> or <c>none</c>, which
    /// small models write instead of leaving a value out.
    /// </summary>
    private static string? Given(string? text) =>
        text?.Trim() is { Length: > 0 } trimmed && !trimmed.Equals("null", StringComparison.OrdinalIgnoreCase) && !trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : null;

    /// <summary>The stored name of a synonym kind.</summary>
    private static string KindName(SynonymKind kind) => kind == SynonymKind.OneWay ? SynonymSerializer.OneWay : SynonymSerializer.TwoWay;
}
