using System.Globalization;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;
using Lucene.Net.Util;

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
internal sealed class SearchExecutor(
    ISearchQueryFactory queryFactory,
    EffectiveIndexSettings settings,
    RuleOutcome? outcome = null,
    SynonymExpansion? synonyms = null,
    string? searchText = null,
    Func<SuggestionLists>? didYouMeanLists = null,
    StopwordSet? stopwords = null)
{
    internal const int MaxPageSize = 100;
    internal const int MaxResultWindow = 1000;
    internal const int MaxTextLength = 256;
    internal const int MaxFacetDimensions = 20;
    internal const int MaxFacetValues = 50;
    internal const int MaxContexts = 50;
    internal const int MaxContextLength = 100;

    /// <summary>Most boosts applied to one query; each adds a nesting level, so the strongest are kept.</summary>
    internal const int MaxBoosts = 200;

    private TypoCorrection corrections = TypoCorrection.None;

    /// <summary>True when more than <see cref="MaxBoosts"/> boosts fired and the weakest were left out.</summary>
    public bool BoostsTruncated => outcome?.Boosts.Count > MaxBoosts;

    /// <summary>The typo-corrected text searched besides the original, or null when typo tolerance did not apply or corrected nothing; set by a search.</summary>
    public string? TypoVariant => corrections.VariantText;

    /// <summary>Why building typo corrections failed during the last search, or null; that search ran without a corrected variant.</summary>
    public Exception? TypoFailure { get; private set; }

    /// <summary>Why proposing a Did-you-mean correction failed during the last search, or null; that search's response has none.</summary>
    public Exception? DidYouMeanFailure { get; private set; }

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
        if (request.Facets is null)
        {
            throw new ArgumentException("Facets must not be null.", nameof(request));
        }
        if (request.Facets.Count > MaxFacetDimensions)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Facets.Count, $"At most {MaxFacetDimensions} facet dimensions are allowed.");
        }

        if (request.Contexts is null)
        {
            throw new ArgumentException("Contexts must not be null.", nameof(request));
        }
        if (request.Contexts.Count > MaxContexts)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Contexts.Count, $"At most {MaxContexts} contexts are allowed.");
        }
        foreach (string context in request.Contexts)
        {
            if (string.IsNullOrWhiteSpace(context))
            {
                throw new ArgumentException("Contexts must not be empty.", nameof(request));
            }
            if (context.Length > MaxContextLength)
            {
                throw new ArgumentOutOfRangeException(nameof(request), context.Length, $"Contexts must not exceed {MaxContextLength} characters.");
            }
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

        Correct(request, analyzer, searcher.IndexReader);
        var topDocs = searcher.Search(CreateQuery(request, analyzer), FetchCount(request));
        return WithDidYouMean(request, WithCorrections(ToResponse(request, searcher, topDocs, [], facetFilter: null)), analyzer, searcher);
    }

    public SuiteSearchResponse Search(SuiteSearchRequest request, Analyzer analyzer, IndexSearcher searcher, DrillSideways drillSideways, FacetsConfig facetsConfig)
    {
        Validate(request);

        Correct(request, analyzer, searcher.IndexReader);
        var result = drillSideways.Search(DrillDown(facetsConfig, CreateQuery(request, analyzer), request), FetchCount(request));
        var facets = result.Facets.GetAllDims(settings.FacetValuesPerDimension)
            .Where(facet => facet is not null)
            .Select(facet => new SuiteFacet(
                facet.Dim,
                facet.LabelValues.Select(lv => new SuiteFacetValue(lv.Label, (int)lv.Value)).ToArray()))
            .ToArray();

        Func<Query, Query>? facetFilter = request.Facets.Count > 0 ? pinned => DrillDown(facetsConfig, pinned, request) : null;
        return WithDidYouMean(request, WithCorrections(ToResponse(request, searcher, result.Hits, facets, facetFilter)), analyzer, searcher);
    }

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
            corrections = TypoEngine.Correct(searchText ?? request.Query, settings.Typos, [.. settings.FieldWeights.Select(field => field.Key)], reader, analyzer);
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
            var findsMore = FindsMore(queryFactory, request.IndexName, analyzer, searcher, stopwords ?? StopwordSet.Empty, text);
            return response with { DidYouMean = DidYouMeanEngine.Suggest(request.Query, text, didYouMeanLists(), settings, searcher.IndexReader, analyzer, findsMore) };
        }
        catch (Exception exception)
        {
            DidYouMeanFailure = exception;
            return response;
        }
    }

    /// <summary>
    /// The Did-you-mean result check: whether a suggestion finds more documents than the search text. Both are counted the way a search for
    /// them alone would match: the query factory's query of the text with the index's stopwords removed, without synonyms, typo variants,
    /// rules or facet filters.
    /// </summary>
    /// <param name="queryFactory">Builds the Lucene query of each text.</param>
    /// <param name="indexName">The searched index.</param>
    /// <param name="analyzer">The index analyzer.</param>
    /// <param name="searcher">Searcher of the index; documents are counted, never loaded.</param>
    /// <param name="stopwords">The stopwords a search for the suggestion would remove.</param>
    /// <param name="searchText">The visitor's text as searched (its stopwords already removed).</param>
    /// <returns>
    /// The check; each call runs one count-only query, and the first call one more for the search text, which is then reused. Index read
    /// failures propagate.
    /// </returns>
    internal static Func<string, bool> FindsMore(ISearchQueryFactory queryFactory, string indexName, Analyzer analyzer, IndexSearcher searcher, StopwordSet stopwords, string searchText)
    {
        int? typed = null;

        int Count(string text)
        {
            var collector = new TotalHitCountCollector();
            searcher.Search(queryFactory.Create(indexName, text, analyzer), collector);
            return collector.TotalHits;
        }

        // The suggestion is counted first, so the search text is counted only once a suggestion was picked.
        return suggestion => Count(StopwordEngine.Remove(stopwords, suggestion).Text) > (typed ??= Count(searchText));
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

    private Query CreateQuery(SuiteSearchRequest request, Analyzer analyzer)
    {
        var query = string.IsNullOrWhiteSpace(request.Query)
            ? new MatchAllDocsQuery()
            : TextQuery(request.IndexName, searchText ?? request.Query, analyzer);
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

        // Boosts arrive ordered by field and value; nesting multiplies, so every matching boost's factor applies.
        var builder = new QueryBuilder(analyzer);
        foreach (var boost in outcome.Boosts.OrderByDescending(boost => Math.Abs(boost.Strength)).Take(MaxBoosts))
        {
            float factor = (float)Math.Pow(settings.RuleMaxBoostFactor, boost.Strength / 100.0);
            query = new BoostingQuery(query, BoostMatch(boost, builder), factor);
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

        // Every document of every pinned item (several per item in multilingual indexes), and those passing the facet filters.
        var pinnedQuery = new ConstantScoreQuery(PinnedFilter());
        var existing = AllDocs(searcher, pinnedQuery, Pins.Count);
        var passing = facetFilter is null ? existing : AllDocs(searcher, facetFilter(pinnedQuery), Pins.Count);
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
