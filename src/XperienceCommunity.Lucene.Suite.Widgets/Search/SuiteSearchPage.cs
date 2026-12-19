using System.Globalization;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Outcome of a declared search on a page.</summary>
public enum SuiteSearchPageStatus
{
    /// <summary>Nothing to search for: no text and no filter, and the search does not browse all.</summary>
    NotSearched,

    /// <summary>The search ran.</summary>
    Ok,

    /// <summary>The URL held a value the search rejects, such as a malformed page or filter value; nothing was searched.</summary>
    Invalid,

    /// <summary>The search or a projector failed (the error was logged), or the client IP was over <see cref="SuiteWidgetsOptions.SearchesPerMinute"/> and nothing was searched.</summary>
    Unavailable,
}

/// <summary>
/// A declared search as it ran for one page request: what Razor components render. Read it with <see cref="SuiteSearchPages.GetAsync"/>; every
/// component that asks for the same search on one request gets this same instance.
/// </summary>
public sealed class SuiteSearchPage
{
    /// <summary>Internal: built by the declared search.</summary>
    internal SuiteSearchPage()
    {
    }

    /// <summary>Outcome of the search.</summary>
    public SuiteSearchPageStatus Status { get; internal init; }

    /// <summary>
    /// The query text as the Suite records it (trimmed, lower-cased, whitespace collapsed, emails and long digit runs replaced); empty without query
    /// text. Safe to echo into the page, for example as a search box's value or <c>data-lucene-suite-query</c>.
    /// </summary>
    public string Query { get; internal init; } = string.Empty;

    /// <summary>
    /// The request values of each filter that took effect, by filter name in declaration order: the values to keep when building links. They are
    /// visitor input, so encode them when writing them into URLs or markup.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> State { get; internal init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The 1-based page asked for.</summary>
    public int Page { get; internal init; }

    /// <summary>Results per page.</summary>
    public int PageSize { get; internal init; }

    /// <summary>Pages inside the result window; 0 unless <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.</summary>
    public int TotalPages { get; internal init; }

    /// <summary>Hits matching the search across all pages; 0 unless <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.</summary>
    public int TotalHits { get; internal init; }

    /// <summary>The correction the search suggests (text and source), as the search endpoint sends it; null when there is none or <see cref="Status"/> is not <see cref="SuiteSearchPageStatus.Ok"/>.</summary>
    public SuiteDidYouMean? DidYouMean { get; internal init; }

    /// <summary>
    /// The filters the site's chat client read from the visitor's sentence and the words searched instead, as the search endpoint's
    /// <c>interpretation</c> sends them; null when the search ran as typed or <see cref="Status"/> is not <see cref="SuiteSearchPageStatus.Ok"/>.
    /// </summary>
    public SuiteInterpretation? Interpretation { get; internal init; }

    /// <summary>Whether the page's links carry <c>nl=off</c>: the request had it, or the search was turned into filters.</summary>
    internal bool NaturalLanguageOff { get; init; }

    /// <summary>The search ID the search was recorded under; null when it is not tracked (preview, tracking off) or did not run.</summary>
    public Guid? SearchId { get; internal init; }

    /// <summary>The sequence the search was recorded under; null when <see cref="SearchId"/> is null.</summary>
    public int? Sequence { get; internal init; }

    /// <summary>The hits on this page in rank order; empty unless <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>. A hit a projector left out is absent.</summary>
    public IReadOnlyList<SuiteSearchPageHit> Hits { get; internal init; } = [];

    /// <summary>
    /// Every declared filter, in declaration order, as the search endpoint lists them for the same request: described from the results (options
    /// with counts and selection, visibility) when <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>, otherwise as bound, without options.
    /// </summary>
    public IReadOnlyList<SuiteFilterManifestEntry> Filters { get; internal init; } = [];

    /// <summary>
    /// The query text as the visitor typed it, trimmed, for display (such as the result count line) and links; empty without query text. It is
    /// visitor input: HTML-encode it when rendering, and never record it in analytics (use <see cref="Query"/>, which is scrubbed).
    /// </summary>
    public string RawQuery { get; internal init; } = string.Empty;

    /// <summary>
    /// The words synonyms added to the search, each once (ignoring case), as the search endpoint's <c>rules.synonyms</c> lists them; empty unless
    /// <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.
    /// </summary>
    public IReadOnlyList<string> Synonyms { get; internal init; } = [];

    /// <summary>
    /// The words the search ignored as stopwords, each once (ignoring case), as the search endpoint's <c>rules.stopwords</c> lists them; empty unless
    /// <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.
    /// </summary>
    public IReadOnlyList<string> Stopwords { get; internal init; } = [];

    /// <summary>
    /// The fired rules' custom data in run order; empty unless <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>. It is set whatever
    /// <see cref="SuiteSearchEndpointOptions.IncludeRuleData"/> says (the page's data block still follows that option), so it reaches the browser
    /// only through a view that writes it. It is marketer-authored: encode it when rendering.
    /// </summary>
    public IReadOnlyList<SuiteRuleUserData> RuleData { get; internal init; } = [];

    /// <summary>The bound search, whose state builders keep the filters' order and name rules.</summary>
    internal SuiteBoundSearch Bound { get; init; } = null!;

    /// <summary>
    /// The JSON of the page's data block: the search endpoint's body for this request, or <c>{"status":"invalid"}</c>, safe inside a script element.
    /// Its argument says Page Builder edit mode, which gives the notSearched body.
    /// </summary>
    internal Func<bool, string> PageData { get; init; } = null!;

    /// <summary>
    /// A same-page link (<c>?…</c>) to this search with filter <paramref name="name"/> set to <paramref name="values"/>: the visitor's query text and
    /// the other filters kept, back on page 1, continuing the search (<c>sid</c> and the next <c>seq</c>) when it is tracked.
    /// </summary>
    /// <param name="name">A declared filter's name, matched ignoring case.</param>
    /// <param name="values">The filter's new raw values; null or empty removes the filter.</param>
    /// <returns>The encoded query string, starting with <c>?</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a declared filter; the message names it.</exception>
    public string LinkWith(string name, IEnumerable<string>? values) => Link(Bound.StateWith(name, values));

    /// <summary>
    /// A same-page link to this search with <paramref name="value"/> removed from filter <paramref name="name"/> when selected, otherwise added;
    /// otherwise as <see cref="LinkWith"/>.
    /// </summary>
    /// <param name="name">A declared filter's name, matched ignoring case.</param>
    /// <param name="value">The raw value to toggle.</param>
    /// <returns>The encoded query string, starting with <c>?</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a declared filter; the message names it.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public string LinkToggled(string name, string value) => Link(Bound.StateToggled(name, value));

    /// <summary>A same-page link to this search without any filter: the visitor's query text kept, back on page 1, continued when tracked.</summary>
    /// <returns>The encoded query string, starting with <c>?</c>.</returns>
    public string LinkWithoutFilters() => Link([]);

    /// <summary>
    /// The fields a GET form on this page carries as hidden inputs so that, with its own inputs added, it continues this search: the query text,
    /// every filter, and <c>sid</c> with the next <c>seq</c> when the search is tracked, each left out when <paramref name="except"/> names it.
    /// Values are raw visitor input; encode them when writing them into markup.
    /// </summary>
    /// <param name="except">
    /// The fields the form sets itself or must not carry, matched ignoring case: declared filter names, <c>q</c> (a search box's own text),
    /// <c>sid</c> and <c>seq</c> (a form that starts a new search instead of continuing this one), and <c>nl</c> (a form whose text may be turned
    /// into filters again). None keeps every field.
    /// </param>
    /// <returns>The name and value pairs, in link order.</returns>
    /// <exception cref="ArgumentException">A name in <paramref name="except"/> is neither a declared filter nor <c>q</c>, <c>sid</c> or <c>seq</c>; the message names it.</exception>
    public IReadOnlyList<KeyValuePair<string, string>> FormFields(params string[] except)
    {
        ArgumentNullException.ThrowIfNull(except);
        string[] parameters = [SuiteSearchUrl.QueryParameter, SuiteSearchUrl.SearchIdParameter, SuiteSearchUrl.SequenceParameter, SuiteSearchUrl.NaturalLanguageParameter];
        foreach (string name in except.Where(name => !parameters.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Where(name => !Bound.Filters.Any(filter => string.Equals(filter.Name, name, StringComparison.OrdinalIgnoreCase))))
        {
            throw new ArgumentException($"\"{name}\" is not a declared filter of this search, nor q, sid, seq or nl.", nameof(except));
        }

        return [.. Fields(CurrentState()).Where(field => !except.Contains(field.Key, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// A same-page link to page <paramref name="page"/> of this search: the visitor's query text and every filter kept, continuing the search
    /// (<c>sid</c> and the next <c>seq</c>) when it is tracked. Page 1 carries no <c>page</c>.
    /// </summary>
    /// <param name="page">The 1-based page, from 1 to <see cref="TotalPages"/> (or 1 when there are no pages).</param>
    /// <returns>The encoded query string, starting with <c>?</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> is outside 1 to <see cref="TotalPages"/>; page 1 is always allowed.</exception>
    public string LinkToPage(int page)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(page, Math.Max(TotalPages, 1));
        return Link(CurrentState(), page);
    }

    /// <summary>
    /// The link that starts a new search for <see cref="DidYouMean"/>'s text, the one the search endpoint sends: no filters, page or continuation,
    /// and <c>dym</c> naming this search when it is tracked, so following it same-origin is recorded as accepting the suggestion.
    /// </summary>
    /// <returns>The encoded query string, starting with <c>?</c>; null when there is no suggestion.</returns>
    public string? DidYouMeanLink() => DidYouMean is { } suggestion ? SuiteSearchUrl.NewSearchLink(suggestion.Text, SearchId) : null;

    /// <summary>
    /// The link that searches the visitor's text as typed when it was turned into filters: <c>q</c> with the text and <c>nl=off</c>, no filters,
    /// page or continuation.
    /// </summary>
    /// <returns>The encoded query string, starting with <c>?</c>; null when the search ran as typed.</returns>
    public string? SearchWordsLink() => Interpretation is null
        ? null
        : new QueryBuilder { { SuiteSearchUrl.QueryParameter, RawQuery }, { SuiteSearchUrl.NaturalLanguageParameter, SuiteSearchUrl.NaturalLanguageOff } }.ToString();

    /// <summary>Every applied filter value as a pair, in declaration order.</summary>
    /// <returns>The filter pairs.</returns>
    private IEnumerable<KeyValuePair<string, string?>> CurrentState() =>
        Bound.State.SelectMany(filter => filter.Value.Select(value => new KeyValuePair<string, string?>(filter.Key, value)));

    /// <summary>A same-page link carrying <paramref name="state"/> with the query text and continuation.</summary>
    /// <param name="state">The filter pairs, in declaration order.</param>
    /// <param name="page">The page to link to; 1 writes no <c>page</c>.</param>
    /// <returns>The query string; <c>?</c> alone when it carries nothing.</returns>
    private string Link(IEnumerable<KeyValuePair<string, string?>> state, int page = 1)
    {
        // QueryString.Create encodes every key and value, so no visitor value can make the link leave the page; the "?" keeps it relative.
        string query = QueryString.Create(Fields(state, page).Select(field => new KeyValuePair<string, string?>(field.Key, field.Value))).Value ?? string.Empty;
        return query.Length > 0 ? query : "?";
    }

    /// <summary>
    /// The query text, <paramref name="state"/>, <c>nl=off</c> when the search runs without natural-language filters by request or after an
    /// interpretation, <c>page</c> when <paramref name="page"/> is past 1, and <c>sid</c> with the next <c>seq</c> when tracked: the order the
    /// search's own page links use.
    /// </summary>
    /// <param name="state">The filter pairs, in declaration order.</param>
    /// <param name="page">The page to carry; 1, the default, carries none, so a filter change lands on page 1.</param>
    /// <returns>The pairs, raw.</returns>
    private IEnumerable<KeyValuePair<string, string>> Fields(IEnumerable<KeyValuePair<string, string?>> state, int page = 1)
    {
        // After an interpretation the links continue the interpreted search: the words left over with the applied filters, never the sentence.
        string query = Interpretation?.Text ?? RawQuery;
        if (query.Length > 0)
        {
            yield return new(SuiteSearchUrl.QueryParameter, query);
        }

        foreach (var (name, value) in state)
        {
            yield return new(name, value ?? string.Empty);
        }

        if (NaturalLanguageOff)
        {
            yield return new(SuiteSearchUrl.NaturalLanguageParameter, SuiteSearchUrl.NaturalLanguageOff);
        }

        if (page > 1)
        {
            yield return new(SuiteSearchUrl.PageParameter, page.ToString(CultureInfo.InvariantCulture));
        }

        // The sid format every Suite link writes; the next step of a tracked search continues it instead of starting another.
        if (SearchId is { } searchId && Sequence is { } sequence)
        {
            yield return new(SuiteSearchUrl.SearchIdParameter, searchId.ToString("N"));
            yield return new(SuiteSearchUrl.SequenceParameter, (sequence + 1).ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>One hit of a <see cref="SuiteSearchPage"/>.</summary>
public sealed class SuiteSearchPageHit
{
    /// <summary>Internal: built by the declared search.</summary>
    internal SuiteSearchPageHit()
    {
    }

    /// <summary>The item GUID, or null.</summary>
    public Guid? ItemGuid { get; internal init; }

    /// <summary>1-based position across pages; a hit a projector left out keeps the others' positions.</summary>
    public int Position { get; internal init; }

    /// <summary>
    /// The link to render: <see cref="Url"/>, with the result reference (<c>sr</c>) added when <see cref="Tracked"/>. Null when the stored URL is
    /// missing or unsafe.
    /// </summary>
    public string? Href { get; internal init; }

    /// <summary>Whether <see cref="Href"/> carries a result reference: the search is tracked, the hit has an item GUID and the link stays on the site.</summary>
    public bool Tracked { get; internal init; }

    /// <summary>The hit's projected data, as the projector returned it (the same object the search endpoint sends as JSON).</summary>
    public object Data { get; internal init; } = null!;

    /// <summary>The title field, or null.</summary>
    public string? Title { get; internal init; }

    /// <summary>The stored URL as a site path or http(s) URL, without a result reference; null when missing or unsafe.</summary>
    public string? Url { get; internal init; }

    /// <summary>The summary field, or null when the search reads none or the hit has none.</summary>
    public string? Summary { get; internal init; }
}

/// <summary>
/// Runs declared searches (<see cref="LuceneSuiteWidgetsServiceCollectionExtensions.AddLuceneSuiteSearch{TDocument}"/>) and searches stored in the admin for pages. Shipped
/// components and a site's own components read the same <see cref="SuiteSearchPage"/> through it.
/// </summary>
public sealed class SuiteSearchPages
{
    private readonly SuiteSearchRegistry registry;
    private readonly SuiteEventsPath eventsPath;
    private readonly SuiteSuggestPath suggestPath;

    /// <summary>Creates the accessor over the declared searches.</summary>
    /// <param name="registry">The declared searches.</param>
    /// <param name="eventsPath">Where MapLuceneSuiteEvents mapped the events endpoint, if it was called.</param>
    /// <param name="suggestPath">Where MapLuceneSuiteSuggestions mapped the suggest endpoint, if it was called.</param>
    internal SuiteSearchPages(SuiteSearchRegistry registry, SuiteEventsPath eventsPath, SuiteSuggestPath suggestPath) =>
        (this.registry, this.eventsPath, this.suggestPath) = (registry, eventsPath, suggestPath);

    /// <summary>
    /// The name of every search a page can ask for, each once, with its case as declared or stored: the searches declared in code and the stored
    /// searches that can be served (none shadowed by a code search, duplicated or skipped for a problem); the order is not promised.
    /// </summary>
    public IReadOnlyList<string> Names => [.. registry.Names];

    /// <summary>Where click beacons go, for a custom result list's <c>data-lucene-suite-events</c>.</summary>
    /// <param name="context">The page request, whose path base the URL starts with.</param>
    /// <returns>The path base plus the events endpoint's path; null when MapLuceneSuiteEvents was not called.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="context"/> is null.</exception>
    public string? EventsUrl(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return eventsPath.Value is { } path ? context.Request.PathBase + path : null;
    }

    /// <summary>Where query suggestions are fetched, for a custom search box's <c>data-lucene-suite-suggest</c>.</summary>
    /// <param name="context">The page request, whose path base the URL starts with.</param>
    /// <returns>The path base plus the suggest endpoint's path; null when MapLuceneSuiteSuggestions was not called.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="context"/> is null.</exception>
    public string? SuggestUrl(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return suggestPath.Value is { } path ? context.Request.PathBase + path : null;
    }

    /// <summary>
    /// Runs the declared search <paramref name="name"/> for the request once; later calls on the same request, with the name in any case, get the
    /// same result, so several components on one page record one search. The query string is read leniently: keys the search does not own
    /// (<c>utm_*</c>, preview keys) are ignored, and rejected values give <see cref="SuiteSearchPageStatus.Invalid"/>, never an exception.
    /// </summary>
    /// <param name="context">The page request.</param>
    /// <param name="name">The declared search's name, matched ignoring case.</param>
    /// <returns>The page's search.</returns>
    /// <remarks>
    /// Marks the response no-store whenever the query string asks for a search, and takes one permit of
    /// <see cref="SuiteWidgetsOptions.SearchesPerMinute"/> for it outside Page Builder edit mode. Records the search in analytics unless the request is a Kentico
    /// preview or the search's tracking is off; a link with <c>sid</c> continues its search only from a same-origin request.
    /// </remarks>
    /// <exception cref="ArgumentNullException">When <paramref name="context"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="InvalidOperationException">When no search declared in code or stored in the admin can be served as <paramref name="name"/>; the message names it.</exception>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    public Task<SuiteSearchPage> GetAsync(HttpContext context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(name);
        // Resolved once per request by name, so every component gets the same search even if a stored one changes meanwhile.
        var search = registry.Get(context, name);

        // Keyed by the search itself, so names differing only in case share one run.
        var key = (typeof(SuiteSearchPages), search);
        if (context.Items.TryGetValue(key, out var cached))
        {
            return (Task<SuiteSearchPage>)cached!;
        }

        var page = search.PageAsync(context);
        context.Items[key] = page;
        return page;
    }

    /// <summary>
    /// The filters of the search <paramref name="name"/> a chat bot or agent may set, with the values it may set them to: the list text-to-filters
    /// offers the site's chat client. Facet, Boolean, Range and Sort filters are listed in declaration order; facet values come only from documents a
    /// visitor who is not signed in may see, whoever calls, at most <see cref="SuiteChatOptions.MaxFilterValues"/> and the index's values per filter
    /// each. Bind the chosen values by passing them in the query string to <see cref="GetAsync"/>.
    /// </summary>
    /// <param name="context">The request, which keeps the resolved search.</param>
    /// <param name="name">The search's name, declared in code or stored in the admin, matched ignoring case.</param>
    /// <param name="languageName">
    /// The language whose facet values are listed, one of the index's languages (matched ignoring case); null for every language. Check a
    /// language that comes from a request against the site's languages first.
    /// </param>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The filters; empty when the search has none of those kinds.</returns>
    /// <remarks>Runs an untracked search of the index for its facet values, cached per index and language for 10 minutes.</remarks>
    /// <exception cref="ArgumentNullException">When <paramref name="context"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">When <paramref name="languageName"/> is not null and the search's index does not list it; nothing is searched or cached.</exception>
    /// <exception cref="InvalidOperationException">When no search declared in code or stored in the admin can be served as <paramref name="name"/>; the message names it.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<IReadOnlyList<SuiteFilterVocabularyEntry>> FilterVocabularyAsync(HttpContext context, string name, string? languageName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(name);
        return context.RequestServices.GetRequiredService<SuiteFilterVocabularyBuilder>().BuildAsync(registry.Get(context, name).Definition, languageName, cancellationToken);
    }

    /// <summary>
    /// Runs the declared search <paramref name="name"/> for the items related to <paramref name="item"/>, untracked and without the page's query
    /// string; every call searches again.
    /// </summary>
    /// <param name="context">The page request; its response gets no-store.</param>
    /// <param name="name">The declared search's name, matched ignoring case.</param>
    /// <param name="item">The ItemGuid of the item whose related items are found; never among them.</param>
    /// <param name="count">How many related items to find, from 1 to the largest page size.</param>
    /// <returns>The related items as the first page of a search.</returns>
    /// <exception cref="InvalidOperationException">When no search can be served as <paramref name="name"/>.</exception>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    internal Task<SuiteSearchPage> RelatedAsync(HttpContext context, string name, Guid item, int count) => registry.Get(context, name).RelatedAsync(context, item, count);
}
