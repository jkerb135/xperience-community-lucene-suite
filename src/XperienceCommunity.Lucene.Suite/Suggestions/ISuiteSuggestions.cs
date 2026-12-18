namespace XperienceCommunity.Lucene.Suite.Suggestions;

/// <summary>
/// As-you-type query suggestions and "Did you mean" corrections for a Kentico Lucene index, built from the queries visitors already search successfully
/// (surfaced queries of the last <c>LuceneSuite:Suggestions:WindowDays</c> days, minus mostly-empty ones and the index's blocklist), preceded in
/// suggestions by the index's curated suggestions, and, for corrections, the index's own terms. Registered by AddLuceneSuite. Records no analytics and runs no Lucene search.
/// </summary>
/// <remarks>The returned strings are past visitor or marketer input: render them as text (for example with <c>textContent</c>), never as HTML.</remarks>
public interface ISuiteSuggestions
{
    /// <summary>Longest accepted input in characters; longer input gets no suggestions.</summary>
    public const int MaxInputLength = 100;

    /// <summary>Largest accepted <c>maxResults</c>.</summary>
    public const int MaxResultsLimit = 20;

    /// <summary>
    /// Returns suggestions for <paramref name="input"/>: matching curated suggestions first, in their order, then past queries starting with it,
    /// then past queries with a later word starting with it, each by searches. A past query with a curated suggestion's text is left out, and
    /// blocked texts are never returned. On an index that records who may see each document, a suggestion is returned only when its plain text
    /// query finds a document the current visitor may see, as their search would.
    /// </summary>
    /// <param name="indexName">Kentico Lucene index name. An unknown index yields an empty list.</param>
    /// <param name="input">What the visitor typed. Null, longer than <see cref="MaxInputLength"/> or shorter than the index's minimum input length (its Index settings value, else <c>LuceneSuite:Suggestions:MinInputLength</c>; after normalization) yields an empty list.</param>
    /// <param name="maxResults">Most suggestions to return (1–<see cref="MaxResultsLimit"/>); null uses the index's Index settings value, else <c>LuceneSuite:Suggestions:MaxResults</c>.</param>
    /// <param name="languageName">
    /// Code name of a content language the index lists (compared ignoring case): only searches recorded in that language are suggested, ranked
    /// and filtered by their counts in it, after the curated suggestions of that language and of every language. Null suggests from every search
    /// and every curated suggestion, whatever its language. Any other name yields an empty list.
    /// </param>
    /// <param name="cancellationToken">Cancels loading the candidates.</param>
    /// <returns>Distinct texts (by match key), best first.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is outside 1–<see cref="MaxResultsLimit"/>.</exception>
    Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, string? languageName = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Proposes one corrected query for <paramref name="queryText"/>, as a search with few results gets on <c>SuiteSearchResponse.DidYouMean</c>:
    /// the most searched close past search (each word within the index's typo edit limits, or with one missing or extra space), otherwise the text with
    /// misspelled words replaced, or one missing or extra space fixed, by terms of the index's searched fields whose analyzer keeps words as typed (words
    /// in the index's stopword sets are never changed). Blocked texts are never proposed, and neither is a text that finds no more documents than
    /// <paramref name="queryText"/>, both counted with their plain text query (stopwords removed; no synonyms, typo variants, rules or facet filters).
    /// The index's "Did you mean below" hit threshold is not checked: call it after a search that found too few results. On an index that records
    /// who may see each document, only documents the current visitor may see are counted, and every word a proposal changes must be in one of them.
    /// </summary>
    /// <param name="indexName">Kentico Lucene index name. An unknown index yields null.</param>
    /// <param name="queryText">What the visitor searched. Null, blank, punctuation only or longer than <see cref="MaxInputLength"/> yields null.</param>
    /// <param name="languageName">
    /// Code name of a content language the index lists (compared ignoring case): past searches come only from that language, and results are
    /// counted only among its documents. Null uses every search and document. Any other name yields null.
    /// </param>
    /// <param name="cancellationToken">Cancels loading the candidates and, before it starts, reading the index.</param>
    /// <returns>The correction and its source, or null when there is none.</returns>
    Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, string? languageName = null, CancellationToken cancellationToken = default);
}
