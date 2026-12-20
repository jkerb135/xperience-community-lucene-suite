using System.Globalization;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;
using XperienceCommunity.Lucene.Suite.Typos;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// Runs one search; <paramref name="outcome"/> (fired rules) adds hides and boosts to the query, <paramref name="synonyms"/> adds weighted query variants,
/// and typo tolerance (when the index has it on) adds one weighted variant with misspelled words corrected from the index's terms.
/// A search with fewer hits than the index's "Did you mean below" threshold gets a proposed correction when it finds more results than the
/// search's own text; it never changes the hits.
/// </summary>
/// <param name="queryFactory">Builds the Lucene query of each text.</param>
/// <param name="settings">Effective settings of the searched index (facet values per dimension, rule max boost factor, synonym weight, typo tolerance).</param>
/// <param name="outcome">Fired rules, or null to search without rules.</param>
/// <param name="synonyms">Synonym variants searched besides the text, or null for none.</param>
/// <param name="searchText">Text the query is built from instead of the request's (stopwords removed), or null for the request's text; pins, hides and the response still follow the request.</param>
/// <param name="didYouMeanLists">Loads the index's suggestion candidates and blocklist for a Did-you-mean correction, or null to propose none.</param>
/// <param name="stopwords">The index's stopwords this search removes, removed from a Did-you-mean correction before its results are counted; null for none.</param>
/// <param name="buildQuery">Wraps the scored query (text, variants and boosts) before pins, hides, filters and the access filter are added, or null to keep it.</param>
/// <param name="finishRules">
/// Finishes <paramref name="outcome"/> against the searched index's reader and analyzer, and the documents the search may return (null for all),
/// when rules hold custom conditions or actions, or null when the outcome is final.
/// </param>
/// <param name="rank">
/// Replaces the scored query with an A/B test variant's ranking method's, given the scored query, the request, the analyzer and the index reader;
/// null keeps the standard ranking. Runs before <paramref name="buildQuery"/>.
/// </param>
/// <param name="related">
/// Builds the scored query of a related-items request instead of the text query and <paramref name="rank"/>, given the source's ItemGuid, the
/// search's access, show-only and language restriction, the analyzer and the index reader; required when the request sets
/// <see cref="SuiteSearchRequest.RelatedTo"/>.
/// </param>
internal sealed class SearchExecutor(
    ISearchQueryFactory queryFactory,
    EffectiveIndexSettings settings,
    RuleOutcome? outcome = null,
    SynonymExpansion? synonyms = null,
    string? searchText = null,
    Func<SuggestionLists>? didYouMeanLists = null,
    StopwordSet? stopwords = null,
    Func<Query, SuiteSearchRequest, Query>? buildQuery = null,
    Func<IndexReader, Analyzer, Query?, RuleOutcome>? finishRules = null,
    Func<Query, SuiteSearchRequest, Analyzer, IndexReader, Query>? rank = null,
    Func<Guid, Query?, Analyzer, IndexReader, Query>? related = null)
{
    internal const int MaxPageSize = 100;
    internal const int MaxResultWindow = 1000;
    internal const int MaxTextLength = 256;
    internal const int MaxFacetDimensions = 20;
    internal const int MaxFacetValues = 50;

    /// <summary>Most boosts applied to one query; each adds a nesting level, so the strongest are kept.</summary>
    internal const int MaxBoosts = 200;

    /// <summary>Most typed filters one request may carry.</summary>
    internal const int MaxFilters = 20;

    /// <summary>Shortest analyzed last word that is matched as a prefix; shorter prefixes match too much of the index to help.</summary>
    internal const int MinPrefixLength = 2;

    private TypoCorrection corrections = TypoCorrection.None;

    // The request's typed filters and FilterQuery (pins outside them drop only when their rule respects filters), and what the visitor may see AND-ed with its show-only restriction and language (applied to pins always).
    private Query? restrict;
    private Query? access;

    // The documents whose words corrections and Did you mean may use; null for every document.
    private VisibleDocuments? visible;

    /// <summary>The rules this search applies, finished against the searched index once a search ran; null when it searches without rules.</summary>
    public RuleOutcome? Outcome => outcome;

    /// <summary>True when more than <see cref="MaxBoosts"/> boosts fired and the weakest were left out.</summary>
    public bool BoostsTruncated => outcome?.Boosts.Count > MaxBoosts;

    /// <summary>The typo-corrected text searched besides the original, or null when typo tolerance did not apply or corrected nothing; set by a search.</summary>
    public string? TypoVariant => corrections.VariantText;

    /// <summary>Why building typo corrections failed during the last search, or null; that search ran without a corrected variant.</summary>
    public Exception? TypoFailure { get; private set; }

    /// <summary>Why proposing a Did-you-mean correction failed during the last search, or null; that search's response has none.</summary>
    public Exception? DidYouMeanFailure { get; private set; }

    /// <summary>What the query hook threw (or why its result was refused) during the last search, or null; the exception was rethrown.</summary>
    public Exception? HookFailure { get; private set; }

    /// <summary>Why analyzing the last word for the type-ahead prefix failed during the last search, or null; that search ran without the prefix.</summary>
    public Exception? TypeAheadFailure { get; private set; }

    /// <summary>
    /// True when the last search's index has no access field while secured items are indexed, so it returned nothing until the index is rebuilt.
    /// </summary>
    public bool MissingAccessField { get; private set; }

    /// <summary>The site's registered access filters as the last search applied them; empty when the index has none.</summary>
    public IReadOnlyList<SiteAccessRule> SiteAccess { get; private set; } = [];

    public static void Validate(SuiteSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.IndexName))
        {
            throw new ArgumentException("IndexName is required.", nameof(request));
        }
        if (request.Page < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Page, "Page must be 1 or greater.");
        }
        if (request.PageSize is < 1 or > MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.PageSize, $"PageSize must be between 1 and {MaxPageSize}.");
        }
        if ((long)request.Page * request.PageSize > MaxResultWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Page, $"Page × PageSize must not exceed {MaxResultWindow}.");
        }
        if (request.RelatedTo is { } relatedTo && (relatedTo == Guid.Empty || !string.IsNullOrWhiteSpace(request.Query)))
        {
            throw new ArgumentException("RelatedTo must be a non-empty GUID and needs an empty Query.", nameof(request));
        }
        if (request.Query?.Length > MaxTextLength)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Query.Length, $"Query must not exceed {MaxTextLength} characters.");
        }
        if (request.SearchId == Guid.Empty)
        {
            throw new ArgumentException("SearchId must not be an empty GUID.", nameof(request));
        }
        if (request.Sequence < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Sequence, "Sequence must be 1 or greater.");
        }
        if (request.LanguageName is not null && string.IsNullOrWhiteSpace(request.LanguageName))
        {
            throw new ArgumentException("LanguageName must not be blank; use null to search every language.", nameof(request));
        }
        if (request.Facets is null)
        {
            throw new ArgumentException("Facets must not be null.", nameof(request));
        }
        if (request.Facets.Count > MaxFacetDimensions)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Facets.Count, $"At most {MaxFacetDimensions} facet dimensions are allowed.");
        }

        if (request.Filters is null)
        {
            throw new ArgumentException("Filters must not be null.", nameof(request));
        }
        if (request.Filters.Count > MaxFilters)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Filters.Count, $"At most {MaxFilters} filters are allowed.");
        }
        if (request.Filters.Any(filter => filter is null))
        {
            throw new ArgumentException("Filters must not contain null.", nameof(request));
        }

        int valueCount = 0;
        foreach (var (dimension, values) in request.Facets)
        {
            if (string.IsNullOrWhiteSpace(dimension))
            {
                throw new ArgumentException("Facet dimensions must not be empty.", nameof(request));
            }
            if (values is null || values.Count == 0)
            {
                throw new ArgumentException($"Facet dimension '{dimension}' needs at least one value.", nameof(request));
            }
            valueCount += values.Count;
            if (valueCount > MaxFacetValues)
            {
                throw new ArgumentOutOfRangeException(nameof(request), valueCount, $"At most {MaxFacetValues} facet values are allowed.");
            }
            foreach (string value in values)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException($"Facet dimension '{dimension}' has an empty value.", nameof(request));
                }
                if (value.Length > MaxTextLength)
                {
                    throw new ArgumentOutOfRangeException(nameof(request), value.Length, $"Facet values must not exceed {MaxTextLength} characters.");
                }
            }
        }
    }

    public SuiteSearchResponse Search(SuiteSearchRequest request, Analyzer analyzer, IndexSearcher searcher)
    {
        Validate(request);
        if (request.Facets.Count > 0)
        {
            throw new ArgumentException($"Index '{request.IndexName}' has no facets, so facet filters cannot be applied.", nameof(request));
        }

        Prepare(request, analyzer, searcher.IndexReader);
        Correct(request, analyzer, searcher.IndexReader);
        var query = CreateQuery(request, analyzer, searcher.IndexReader);
        var topDocs = request.Sort is { } sort
            ? searcher.Search(query, null, FetchCount(request), sort, doDocScores: true, doMaxScore: false)
            : searcher.Search(query, FetchCount(request));
        return WithDidYouMean(request, WithCorrections(ToResponse(request, searcher, topDocs, [], facetFilter: null)), analyzer, searcher);
    }

    public SuiteSearchResponse Search(SuiteSearchRequest request, Analyzer analyzer, IndexSearcher searcher, DrillSideways drillSideways, FacetsConfig facetsConfig)
    {
        Validate(request);

        Prepare(request, analyzer, searcher.IndexReader);
        Correct(request, analyzer, searcher.IndexReader);
        var drillDown = DrillDown(facetsConfig, CreateQuery(request, analyzer, searcher.IndexReader), request);
        var result = request.Sort is { } sort
            ? drillSideways.Search(drillDown, null, null, FetchCount(request), sort, doDocScores: true, doMaxScore: false)
            : drillSideways.Search(drillDown, FetchCount(request));
        var facets = result.Facets.GetAllDims(settings.FacetValuesPerDimension)
            .Where(facet => facet is not null)
            .Select(facet => new SuiteFacet(
                facet.Dim,
                facet.LabelValues.Select(lv => new SuiteFacetValue(lv.Label, (int)lv.Value)).ToArray()))
            .ToArray();

        Func<Query, Query>? facetFilter = request.Facets.Count > 0 ? pinned => DrillDown(facetsConfig, pinned, request) : null;
        return WithDidYouMean(request, WithCorrections(ToResponse(request, searcher, result.Hits, facets, facetFilter)), analyzer, searcher);
    }

    /// <summary>
    /// Checks that every filter and sort field is indexed in the searched index, finishes the rules against it, then builds the request's and
    /// the rules' filter queries once.
    /// </summary>
    /// <param name="request">The validated request.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="reader">Reader of the searched index.</param>
    /// <exception cref="ArgumentException">When a filter or sort field is not an indexed field of the index.</exception>
    private void Prepare(SuiteSearchRequest request, Analyzer analyzer, IndexReader reader)
    {
        var fields = MultiFields.GetMergedFieldInfos(reader);
        var named = request.Filters.Select(filter => filter.Field)
            .Concat(request.Sort?.GetSort().Select(sortField => sortField.Field).OfType<string>() ?? []);
        foreach (string field in named)
        {
            if (fields.FieldInfo(field) is not { IsIndexed: true })
            {
                throw new ArgumentException($"Field '{field}' is not an indexed field of index '{request.IndexName}'.", nameof(request));
            }
        }

        // The visitor's access, the show-only restriction and the language bind every pin, the total, facet counts and Did you mean's result
        // check.
        var decision = request.VisitorAccess?.Decide(fields) ?? SiteAccessDecision.None;
        SiteAccess = decision.Rules;
        MissingAccessField = request.VisitorAccess?.MissesField(fields) == true;
        access = AllOf(decision.Filter, request.ShowOnly, LanguageFilter(request.LanguageName));

        // Corrections and Did you mean use only words of documents the visitor may see. Without a restriction (an index without the access field
        // while secured items are not indexed, and no registered access filter) they use every word.
        visible = decision.Filter is { } shown ? new VisibleDocuments(reader, shown) : null;

        // Custom rule code runs once, after the request is known to be valid, against the reader this search uses; rules that look up index
        // values see only the documents the search may return.
        if (finishRules is not null)
        {
            outcome = finishRules(reader, analyzer, access);
            finishRules = null;
        }

        // Rule filters restrict like the request's typed filters, so a pin whose rule respects filters drops outside them too.
        var ruleFilters = outcome?.Filters ?? [];
        Query? typed = null;
        if (request.Filters.Count > 0 || request.FilterQuery is not null || ruleFilters.Count > 0)
        {
            var all = new BooleanQuery();
            foreach (var filter in request.Filters)
            {
                all.Add(filter.ToQuery(), Occur.MUST);
            }
            foreach (var filter in ruleFilters)
            {
                all.Add(new TermQuery(new Term(filter.Field, filter.Value)), Occur.MUST);
            }
            if (request.FilterQuery is { } filterQuery)
            {
                all.Add(filterQuery, Occur.MUST);
            }

            typed = all;
        }

        restrict = typed;
    }

    /// <summary>The documents of one content language, matched exactly against the language Kentico indexes on each document.</summary>
    /// <param name="languageName">The language's code name; null for every language.</param>
    /// <returns>The filter; null when <paramref name="languageName"/> is null.</returns>
    internal static Query? LanguageFilter(string? languageName) =>
        languageName is null ? null : new TermQuery(new Term(BaseDocumentProperties.LANGUAGE_NAME, languageName));

    /// <summary>The documents matching every given restriction.</summary>
    /// <param name="restrictions">The restrictions; null entries are skipped.</param>
    /// <returns>Null when none is given, the restriction itself when one is, else a Boolean query requiring all of them.</returns>
    private static Query? AllOf(params Query?[] restrictions)
    {
        Query[] given = [.. restrictions.OfType<Query>()];
        if (given.Length <= 1)
        {
            return given.FirstOrDefault();
        }

        var all = new BooleanQuery();
        foreach (var restriction in given)
        {
            all.Add(restriction, Occur.MUST);
        }

        return all;
    }

    /// <summary>
    /// <paramref name="query"/> limited to documents matching <paramref name="filter"/>, scored exactly as <paramref name="query"/>: the filter is a
    /// zero-weight clause without coord.
    /// </summary>
    /// <param name="query">The scoring query.</param>
    /// <param name="filter">Documents to keep, or null for all.</param>
    /// <returns><paramref name="query"/> itself when there is no filter.</returns>
    internal static Query Restricted(Query query, Query? filter) => filter is null
        ? query
        : new BooleanQuery(disableCoord: true)
        {
            { query, Occur.MUST },
            { new ConstantScoreQuery(filter) { Boost = 0 }, Occur.MUST },
        };

    /// <summary>Builds the typo corrections of this search once, from the index's term dictionary, before its query is created.</summary>
    /// <param name="request">The validated request; nothing is built when its text is blank or it opts out of typo tolerance.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="reader">Reader of the searched index.</param>
    /// <remarks>A failure leaves no corrected variant and is kept in <see cref="TypoFailure"/>, so the search goes on with the original text.</remarks>
    private void Correct(SuiteSearchRequest request, Analyzer analyzer, IndexReader reader)
    {
        corrections = TypoCorrection.None;
        TypoFailure = null;
        if (!settings.Typos.Enabled || !request.ApplyTypoTolerance || string.IsNullOrWhiteSpace(request.Query))
        {
            return;
        }

        try
        {
            // Corrected from the stopword-free text the query is built from; synonym variants get no corrected variants.
            corrections = TypoEngine.Correct(searchText ?? request.Query, settings.Typos, [.. settings.FieldWeights.Select(field => field.Key)], reader, analyzer, visible);
        }
        catch (Exception exception)
        {
            TypoFailure = exception;
        }
    }

    /// <summary>Adds this search's typo corrections and failure flag to its response.</summary>
    /// <param name="response">The response built from the hits.</param>
    /// <returns>The response with <see cref="SuiteSearchResponse.AppliedCorrections"/> and <see cref="SuiteSearchResponse.TypoToleranceFailed"/> set.</returns>
    private SuiteSearchResponse WithCorrections(SuiteSearchResponse response) => response with
    {
        AppliedCorrections = [.. corrections.Corrections.Select(correction => new SuiteAppliedCorrection(correction.Word, correction.Correction))],
        TypoToleranceFailed = TypoFailure is not null,
    };

    /// <summary>Adds a Did-you-mean correction to a response whose hits (typo matches included) are below the index's threshold.</summary>
    /// <param name="request">The validated request; blank text gets no correction.</param>
    /// <param name="response">The response built from the hits.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="searcher">Searcher of the searched index, whose terms the correction may come from and which counts the result check.</param>
    /// <returns>The response with <see cref="SuiteSearchResponse.DidYouMean"/> set when a correction was found.</returns>
    /// <remarks>
    /// Runs nothing at or above the threshold. Below it, each picked correction costs one count-only query, and the search text one more
    /// (at most three). A failure, cancellation included, leaves no correction and is kept in <see cref="DidYouMeanFailure"/>; the hits are
    /// unchanged either way.
    /// </remarks>
    private SuiteSearchResponse WithDidYouMean(SuiteSearchRequest request, SuiteSearchResponse response, Analyzer analyzer, IndexSearcher searcher)
    {
        DidYouMeanFailure = null;
        if (didYouMeanLists is null || string.IsNullOrWhiteSpace(request.Query) || response.TotalHits >= settings.SuggestionDidYouMeanBelow)
        {
            return response;
        }

        try
        {
            // Only words the search used (stopwords removed) are corrected; the proposal is the visitor's text with those words replaced.
            // The result check compares plain counts, never TotalHits, which facet filters, variants and rules change.
            string text = searchText ?? request.Query;
            var findsMore = FindsMore(queryFactory, request.IndexName, analyzer, searcher, stopwords ?? StopwordSet.Empty, text, access,
                visible, [.. settings.FieldWeights.Select(field => field.Key)]);
            return response with { DidYouMean = DidYouMeanEngine.Suggest(request.Query, text, didYouMeanLists(), settings, searcher.IndexReader, analyzer, findsMore, visible) };
        }
        catch (Exception exception)
        {
            DidYouMeanFailure = exception;
            return response;
        }
    }

    /// <summary>
    /// The Did-you-mean result check: whether every word a suggestion changes occurs in a document the visitor may see, and the suggestion finds
    /// more documents than the search text. Both are counted the way a search for
    /// them alone would match: the query factory's query of the text with the index's stopwords removed, without synonyms, typo variants,
    /// rules or facet filters.
    /// </summary>
    /// <param name="queryFactory">Builds the Lucene query of each text.</param>
    /// <param name="indexName">The searched index.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="searcher">Searcher of the index; documents are counted, never loaded.</param>
    /// <param name="stopwords">The stopwords a search for the suggestion would remove.</param>
    /// <param name="searchText">The visitor's text as searched (its stopwords already removed).</param>
    /// <param name="access">The request's access filter, so documents the visitor may not see are never counted; null for none.</param>
    /// <param name="visible">The documents whose words a suggestion may bring in, checked word by word; null for every document.</param>
    /// <param name="fields">The searched fields the changed words are looked up in; used only with <paramref name="visible"/>.</param>
    /// <returns>
    /// The check; each call runs one count-only query, and the first call one more for the search text, which is then reused. Index read
    /// failures propagate.
    /// </returns>
    internal static Func<string, bool> FindsMore(ISearchQueryFactory queryFactory, string indexName, Analyzer analyzer, IndexSearcher searcher, StopwordSet stopwords, string searchText, Query? access = null,
        VisibleDocuments? visible = null, IReadOnlyList<string>? fields = null)
    {
        int? typed = null;
        var searched = searchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(SynonymEngine.TrimWord).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // A word the visitor typed reveals nothing; every other word of the suggestion must be in a document they may see, so a hidden word
        // never rides along with one that makes the suggestion find more.
        bool Visible(string text) => visible is null || text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !searched.Contains(SynonymEngine.TrimWord(word)))
            .All(word => visible.ContainsWord(word, fields ?? [], analyzer));

        int Count(string text)
        {
            var collector = new TotalHitCountCollector();
            searcher.Search(Restricted(queryFactory.Create(indexName, text, analyzer), access), collector);
            return collector.TotalHits;
        }

        // The suggestion is counted first, so the search text is counted only once a suggestion was picked.
        return suggestion =>
        {
            string text = StopwordEngine.Remove(stopwords, suggestion).Text;
            return Visible(text) && Count(text) > (typed ??= Count(searchText));
        };
    }

    private static DrillDownQuery DrillDown(FacetsConfig facetsConfig, Query baseQuery, SuiteSearchRequest request)
    {
        var query = new DrillDownQuery(facetsConfig, baseQuery);
        foreach (var (dimension, values) in request.Facets)
        {
            foreach (string value in values)
            {
                query.Add(dimension, value);
            }
        }

        return query;
    }

    private IReadOnlyList<ResolvedPin> Pins => outcome?.Pins ?? [];

    // Pinned documents in the window are dropped from the organic list, so fetch enough to fill the page without them.
    private int FetchCount(SuiteSearchRequest request) => (request.Page * request.PageSize) + Pins.Count;

    private TermsFilter PinnedFilter() =>
        new(Pins.Select(pin => new Term(BaseDocumentProperties.ITEM_GUID, pin.ItemGuid.ToString())).ToList());

    // Order: scored query (or a related-items query) → ranking method → hook → pins join → hides → filters → access. Everything after the hook
    // is applied to its result, so a custom query changes scores but cannot drop pins, show hidden items or widen past the filters and access filter.
    private Query CreateQuery(SuiteSearchRequest request, Analyzer analyzer, IndexReader reader)
    {
        Query scored;
        if (request.RelatedTo is { } source)
        {
            // The source is looked up through the same restriction as the results, so its relations never show a visitor what they may not see.
            scored = (related ?? throw new InvalidOperationException("A related-items request needs the related query builder."))(source, access, analyzer, reader);
        }
        else
        {
            var ranked = CreateRankedQuery(request, analyzer);
            scored = rank is null ? ranked : rank(ranked, request, analyzer, reader);
        }

        return Restricted(Restricted(WithPinsAndHides(Hooked(scored, request)), restrict), access);
    }

    /// <summary>Runs the query hook on <paramref name="ranked"/>, recording in <see cref="HookFailure"/> anything it throws before rethrowing.</summary>
    /// <param name="ranked">The scored query.</param>
    /// <param name="request">The request being searched.</param>
    /// <returns>The hook's query, or <paramref name="ranked"/> when there is no hook.</returns>
    /// <exception cref="InvalidOperationException">When the hook returns null.</exception>
    private Query Hooked(Query ranked, SuiteSearchRequest request)
    {
        if (buildQuery is null)
        {
            return ranked;
        }

        try
        {
            return buildQuery(ranked, request)
                ?? throw new InvalidOperationException("BuildQuery returned null; return the query to search.");
        }
        catch (Exception exception)
        {
            HookFailure = exception;
            throw;
        }
    }

    /// <summary>
    /// The text query (with its synonym and typo variants, and in type-ahead the last word's prefix) with the fired boosts applied;
    /// MatchAllDocsQuery for an empty query.
    /// </summary>
    /// <param name="request">The request being searched.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    private Query CreateRankedQuery(SuiteSearchRequest request, Analyzer analyzer)
    {
        var query = string.IsNullOrWhiteSpace(request.Query)
            ? new MatchAllDocsQuery()
            : TextQuery(request.IndexName, searchText ?? request.Query, analyzer);

        // The prefix widens the text query before boosts, so rules boost prefix matches too and the hook sees both.
        if (TypeAheadPrefix(request, analyzer) is { } prefix)
        {
            query = new BooleanQuery
            {
                { query, Occur.SHOULD },
                { prefix, Occur.SHOULD },
            };
        }

        if (outcome is null)
        {
            return query;
        }

        // Boosts arrive ordered by field and value; nesting multiplies, so every matching boost's factor applies.
        var builder = new QueryBuilder(analyzer);
        foreach (var boost in outcome.Boosts.OrderByDescending(boost => Math.Abs(boost.Strength)).Take(MaxBoosts))
        {
            float factor = (float)Math.Pow(settings.RuleMaxBoostFactor, boost.Strength / 100.0);
            query = new BoostingQuery(query, BoostMatch(boost, builder), factor);
        }

        return query;
    }

    /// <summary>
    /// The type-ahead prefix: the last whitespace-separated word as typed, analyzed with the index analyzer for the prefix field, matched as a
    /// prefix of that field when its last token has at least <see cref="MinPrefixLength"/> characters.
    /// </summary>
    /// <param name="request">The request being searched; only a type-ahead request with text gets a prefix.</param>
    /// <param name="analyzer">The index's analyzer.</param>
    /// <returns>
    /// The prefix query, or null when the request is not type-ahead, the word analyzes to nothing or to a too-short token, or analysis threw
    /// (kept in <see cref="TypeAheadFailure"/>).
    /// </returns>
    private Query? TypeAheadPrefix(SuiteSearchRequest request, Analyzer analyzer)
    {
        TypeAheadFailure = null;
        if (request.TypeAheadField is not { } field || string.IsNullOrWhiteSpace(request.Query))
        {
            return null;
        }

        string lastWord = request.Query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[^1];
        try
        {
            // The analyzer reuses its components per thread, so the stream is consumed to its end and disposed on every path.
            string? token = null;
            using (var stream = analyzer.GetTokenStream(field, lastWord))
            {
                var term = stream.AddAttribute<ICharTermAttribute>();
                stream.Reset();
                while (stream.IncrementToken())
                {
                    token = term.ToString();
                }

                stream.End();
            }

            // The default constant-score rewrite: prefix matches score alike and a short prefix never exceeds the Boolean clause limit.
            return token?.Length >= MinPrefixLength ? new PrefixQuery(new Term(field, token)) : null;
        }
        catch (Exception exception)
        {
            TypeAheadFailure = exception;
            return null;
        }
    }

    /// <summary><paramref name="query"/> with the pinned items joined to its match set and the hidden items removed.</summary>
    /// <param name="query">The scored query.</param>
    private Query WithPinsAndHides(Query query)
    {
        if (outcome is null)
        {
            return query;
        }

        // Pinned items join the match set (so they count in totals and facets) with zero weight and no coord, leaving other scores unchanged.
        if (Pins.Count > 0)
        {
            query = new BooleanQuery(disableCoord: true)
            {
                { query, Occur.SHOULD },
                { new ConstantScoreQuery(PinnedFilter()) { Boost = 0 }, Occur.SHOULD },
            };
        }

        if (outcome.Hides.Count == 0)
        {
            return query;
        }

        var hidden = new TermsFilter(outcome.Hides.Select(guid => new Term(BaseDocumentProperties.ITEM_GUID, guid.ToString())).ToList());
        return new BooleanQuery
        {
            { query, Occur.MUST },
            { new ConstantScoreQuery(hidden), Occur.MUST_NOT },
        };
    }

    // Each document scores by its best variant, so one matching the original and a synonym or typo variant is not counted twice.
    private Query TextQuery(string indexName, string queryText, Analyzer analyzer)
    {
        var original = queryFactory.Create(indexName, queryText, analyzer);
        var synonymVariants = synonyms?.Variants ?? [];
        if (synonymVariants.Count == 0 && corrections.VariantText is null)
        {
            return original;
        }

        var query = new DisjunctionMaxQuery(0f) { original };
        foreach (string variant in synonymVariants)
        {
            var variantQuery = queryFactory.Create(indexName, variant, analyzer);
            variantQuery.Boost *= (float)settings.SynonymWeight;
            query.Add(variantQuery);
        }

        // A weight below 1 ranks a document matching the text as typed above one matching only through a correction.
        if (corrections.VariantText is { } corrected)
        {
            var correctedQuery = queryFactory.Create(indexName, corrected, analyzer);
            correctedQuery.Boost *= (float)settings.Typos.Weight;
            query.Add(correctedQuery);
        }

        return query;
    }

    // A document matches a boost when the field holds the exact value or the analyzed value as a phrase.
    private static BooleanQuery BoostMatch(RuleBoost boost, QueryBuilder builder)
    {
        var match = new BooleanQuery { { new TermQuery(new Term(boost.Field, boost.Value)), Occur.SHOULD } };
        if (builder.CreatePhraseQuery(boost.Field, boost.Value) is { } phrase)
        {
            match.Add(phrase, Occur.SHOULD);
        }

        return match;
    }

    private SuiteSearchResponse ToResponse(SuiteSearchRequest request, IndexSearcher searcher, TopDocs topDocs, IReadOnlyList<SuiteFacet> facets, Func<Query, Query>? facetFilter)
    {
        if (Pins.Count == 0)
        {
            var hits = topDocs.ScoreDocs
                .Skip((request.Page - 1) * request.PageSize)
                .Take(request.PageSize)
                .Select(scoreDoc => ToHit(searcher.Doc(scoreDoc.Doc), scoreDoc.Score))
                .ToArray();

            return new SuiteSearchResponse(hits, topDocs.TotalHits, facets, TimeSpan.Zero) { IndexDocumentCount = searcher.IndexReader.NumDocs };
        }

        // ItemGuid via the per-segment field cache: loaded once per segment, far cheaper than reading stored documents.
        var leaves = searcher.IndexReader.Leaves;
        string GuidOf(int doc)
        {
            var leaf = leaves[ReaderUtil.SubIndex(doc, leaves)];
            var term = new BytesRef();
            FieldCache.DEFAULT.GetTerms(leaf.AtomicReader, BaseDocumentProperties.ITEM_GUID, false).Get(doc - leaf.DocBase, term);
            return term.Utf8ToString();
        }

        // Every document of every pinned item the visitor may see (several per item in multilingual indexes; the access filter binds every pin),
        // and those also passing the request's filters and facet filters, which bind only pins whose rule respects filters.
        var pinnedQuery = Restricted(new ConstantScoreQuery(PinnedFilter()), access);
        var existing = AllDocs(searcher, pinnedQuery, Pins.Count);
        var filtered = Restricted(pinnedQuery, restrict);
        if (facetFilter is not null)
        {
            filtered = facetFilter(filtered);
        }

        var passing = ReferenceEquals(filtered, pinnedQuery) ? existing : AllDocs(searcher, filtered, Pins.Count);
        var existingByGuid = existing.ToLookup(GuidOf, StringComparer.OrdinalIgnoreCase);
        var passingDocs = passing.ToHashSet();
        var windowScores = topDocs.ScoreDocs.ToDictionary(scoreDoc => scoreDoc.Doc, scoreDoc => scoreDoc.Score);

        var available = new List<(int Position, Slot Item)>();
        foreach (var pin in Pins)
        {
            int[] docs = [.. existingByGuid[pin.ItemGuid.ToString()].Order()];
            int[] passingForPin = [.. docs.Where(passingDocs.Contains)];
            if (docs.Length == 0 || (pin.RespectFilters && passingForPin.Length == 0))
            {
                continue;
            }

            int chosen = docs.Where(windowScores.ContainsKey).Cast<int?>().FirstOrDefault()
                ?? passingForPin.Cast<int?>().FirstOrDefault()
                ?? docs[0];
            available.Add((pin.Position, new Slot(chosen, windowScores.GetValueOrDefault(chosen), pin.RuleId)));
        }

        // Every document of a pinned item is in `existing`, so membership removes all its language variants.
        var pinnedDocs = existing.ToHashSet();
        var organic = topDocs.ScoreDocs
            .Where(scoreDoc => !pinnedDocs.Contains(scoreDoc.Doc))
            .Select(scoreDoc => new Slot(scoreDoc.Doc, scoreDoc.Score, null))
            .ToArray();

        var page = PinMerger.Merge(organic, available, request.Page, request.PageSize)
            .Select(slot => ToHit(searcher.Doc(slot.Doc), slot.Score) with { PinnedByRuleId = slot.RuleId })
            .ToArray();

        // Documents of pinned items in the match set are replaced by one hit per available pin, so the total equals the pageable length.
        int totalHits = topDocs.TotalHits - passing.Count + available.Count;
        return new SuiteSearchResponse(page, totalHits, facets, TimeSpan.Zero) { IndexDocumentCount = searcher.IndexReader.NumDocs };
    }

    // Sized for one document per item; repeated once when items have several (language) documents.
    private static List<int> AllDocs(IndexSearcher searcher, Query query, int expected)
    {
        var top = searcher.Search(query, Math.Max(expected, 1));
        if (top.TotalHits > top.ScoreDocs.Length)
        {
            top = searcher.Search(query, top.TotalHits);
        }

        return [.. top.ScoreDocs.Select(scoreDoc => scoreDoc.Doc)];
    }

    private sealed record Slot(int Doc, float Score, int? RuleId);

    private static SuiteSearchHit ToHit(Document document, float score)
    {
        var fields = document.Fields
            .Select(field => (field.Name, Value: field.GetStringValue(CultureInfo.InvariantCulture)))
            .Where(field => field.Value is not null)
            .GroupBy(field => field.Name)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)group.Select(field => field.Value!).ToArray());

        Guid? itemGuid = Guid.TryParse(document.Get(BaseDocumentProperties.ITEM_GUID), out var guid) ? guid : null;

        return new SuiteSearchHit(itemGuid, score, fields);
    }
}
