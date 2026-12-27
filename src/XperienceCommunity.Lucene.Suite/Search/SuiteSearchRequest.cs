using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>A search request against one Kentico Lucene index.</summary>
public sealed record SuiteSearchRequest
{
    /// <summary>Name of the Kentico Lucene index to search.</summary>
    public required string IndexName { get; init; }

    /// <summary>Query text; null, empty or whitespace matches every document.</summary>
    public string? Query { get; init; }

    /// <summary>
    /// The ItemGuid of an item to find related items for, or null for an ordinary search. A related search ranks by the item's stored embedding
    /// (its nearest documents) or, without one, by the words of its stored searched fields, and never returns the item itself. It runs no typo
    /// tolerance, synonyms, stopwords, ranking method, rule boosts or Did you mean, and is never recorded in analytics; filters, facets, access,
    /// hides, pins and paging apply as usual. It needs an empty <see cref="Query"/>. When no document the visitor may see in the requested
    /// language has this ItemGuid, the response is empty.
    /// </summary>
    public Guid? RelatedTo { get; init; }

    /// <summary>Facet filters: dimension → values; values within a dimension are OR'd, dimensions are AND'd.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Facets { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// Typed filters (at most 20), AND'd with each other and with <see cref="Facets"/>; they narrow results without changing scores.
    /// A pin outside them is dropped unless its rule turns off "Pinned items must match the applied filters". Each field must be indexed in the searched index.
    /// </summary>
    public IReadOnlyList<SuiteFilter> Filters { get; init; } = [];

    /// <summary>
    /// A raw Lucene filter, treated like <see cref="Filters"/>: AND'd with them, never scored, and dropping pins outside it unless their rule
    /// turns off "Pinned items must match the applied filters". Null for none.
    /// </summary>
    public Query? FilterQuery { get; init; }

    /// <summary>
    /// Code name of the Kentico language (for example <c>de</c>) the search is limited to, matched exactly against the documents' language as
    /// Kentico indexes it; null searches every language. It binds hits, every pin whatever the rule's
    /// "Pinned items must match the applied filters" option says, the total, facet counts and the Did you mean result check. A language the index does not hold finds nothing.
    /// It is a relevance choice the caller makes, not an access restriction: the Suite's search endpoints derive it from a tag the visitor sends,
    /// so content a visitor must not see needs an <see cref="ISuiteAccessFilter"/>.
    /// </summary>
    public string? LanguageName { get; init; }

    /// <summary>Order of the results, for example by price; null orders by relevance. Pins keep their positions, and hits still carry their scores. Each sort field must be indexed in the searched index.</summary>
    public Sort? Sort { get; init; }

    /// <summary>1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Hits per page (1–100).</summary>
    public int PageSize { get; init; } = 10;

    /// <summary>Browser-minted id of the logical search; null lets the server mint one (server-rendered / no-JS request).</summary>
    public Guid? SearchId { get; init; }

    /// <summary>1-based position of this request within <see cref="SearchId"/>; ignored when <see cref="SearchId"/> is null.</summary>
    public int? Sequence { get; init; }

    /// <summary>Whether the visitor explicitly submitted (Enter / button) rather than typed, paged or filtered.</summary>
    public bool IsSubmit { get; init; }

    /// <summary>
    /// The <see cref="SuiteSearchResponse.SearchId"/> of the search whose "Did you mean" suggestion the visitor followed to start this search, or null.
    /// Analytics count that search's suggestion as accepted; this search is otherwise an ordinary search with its own id.
    /// </summary>
    public Guid? DidYouMeanOf { get; init; }

    /// <summary>Whether to record this search in analytics; false for admin tools, previews and probes.</summary>
    public bool TrackAnalytics { get; init; } = true;

    /// <summary>Whether search rules apply; false shows the unruled results (for example in a preview).</summary>
    public bool ApplyRules { get; init; } = true;

    /// <summary>Whether the index's synonyms expand the query text. Default true.</summary>
    public bool ApplySynonyms { get; init; } = true;

    /// <summary>Whether the index's stopword sets are removed from the query text before it is searched. Default true.</summary>
    public bool ApplyStopwords { get; init; } = true;

    /// <summary>Whether misspelled words are also searched as the closest term the index holds, below exact matches, where the index has typo tolerance on. Default true.</summary>
    public bool ApplyTypoTolerance { get; init; } = true;

    /// <summary>
    /// The source Search reports show this search under, for example a search endpoint's name or <c>Chat</c> for a chat assistant's searches;
    /// null for a page search. The Suite's search endpoints set their own name. It is recorded trimmed; a blank name, or one longer than 100
    /// characters, is recorded as a page search. Use a fixed name per caller, never anything about the visitor.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// The text recorded in analytics instead of <see cref="Query"/>, for example the visitor's own question when a chat assistant searches its
    /// keywords; null records <see cref="Query"/>. It is never searched, and it is normalized, masked and cut to length at capture exactly like
    /// <see cref="Query"/>. Natural-language filters set it to the visitor's sentence when they search only the words left over.
    /// </summary>
    public string? RecordedQuery { get; init; }

    /// <summary>
    /// The visitor's search as typed, run and recorded instead of this one when this search, built by natural-language filters, finds nothing;
    /// null for every other search.
    /// </summary>
    internal SuiteSearchRequest? AsTyped { get; init; }

    /// <summary>
    /// Field the last typed word also matches as a prefix (type-ahead), or null for an ordinary search. Set only by a type-ahead endpoint mapping.
    /// </summary>
    internal string? TypeAheadField { get; init; }

    /// <summary>
    /// The search's show-only restriction, which every result must match, or null for none. It binds like the visitor's access and is AND-ed
    /// with it, and the request <c>OnSearching</c> returns keeps the caller's. It is never a filter: filter counts, the bound state and analytics
    /// do not see it. Set only by a search with show-only values.
    /// </summary>
    internal Query? ShowOnly { get; init; }

    /// <summary>
    /// A running A/B test's variant whose changes this search applies without an assignment or the variant cookie, never counted in the test's
    /// metrics (the admin's "view as variant"); null for the visitor's own variant. The request <c>OnSearching</c> returns keeps the caller's.
    /// </summary>
    internal (Guid TestGuid, string VariantKey)? ViewAsVariant { get; init; }

    /// <summary>
    /// True for searches the admin runs (the query tester, rule and search previews, checks): they never read the visitor's variant cookie, so
    /// they search as the excluded control unless <see cref="ViewAsVariant"/> names a variant. The request <c>OnSearching</c> returns keeps the
    /// caller's.
    /// </summary>
    internal bool IsAdminSearch { get; init; }

    /// <summary>
    /// True for searches whose results are sent to an AI service: they see what a visitor who is not signed in may see, and a registered access
    /// filter that asks for a value the request lacks, such as the website channel in the admin, shows nothing. The request <c>OnSearching</c>
    /// returns keeps the caller's.
    /// </summary>
    internal bool IsForAiService { get; init; }

    /// <summary>
    /// The contact groups contact group rules see instead of the current contact's: the query tester's simulated visitor. Null reads the
    /// current contact's groups, except for an admin search (<see cref="IsAdminSearch"/>) or a preview (<see cref="IsPreview"/>), which then
    /// have none. The request <c>OnSearching</c> returns keeps the caller's.
    /// </summary>
    internal IReadOnlySet<string>? ContactGroups { get; init; }

    /// <summary>
    /// Conditions rules treat as met without evaluating them: the query tester's assumed visitor. Applied only to an admin search
    /// (<see cref="IsAdminSearch"/>); the request <c>OnSearching</c> returns keeps the caller's.
    /// </summary>
    internal IReadOnlyList<RuleTypedEntry>? AssumedConditions { get; init; }

    /// <summary>
    /// Values the registered access filters' conditions use instead of their own: the query tester's assumed visitor. Applied only to an admin
    /// search (<see cref="IsAdminSearch"/>), never to Kentico's member access; the request <c>OnSearching</c> returns keeps the caller's.
    /// </summary>
    internal IReadOnlyList<AssumedAccess>? AssumedAccess { get; init; }

    /// <summary>
    /// Whether the search is an editor's preview, so rules see no contact groups and no signed-in member. The request <c>OnSearching</c>
    /// returns keeps the caller's.
    /// </summary>
    internal bool IsPreview { get; init; }

    /// <summary>
    /// What the visitor may see; null shows every document. Set only by the search service after <c>OnSearching</c>, from the signed-in member
    /// (or the query tester's simulated one) and the registered access filters, so a hook cannot widen it.
    /// </summary>
    internal SuiteVisitorAccess? VisitorAccess { get; init; }
}
