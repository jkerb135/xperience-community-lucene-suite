using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using Kentico.Xperience.Lucene.Core;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.ContentTypes;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Events;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets;

/// <summary>Maps managed JSON search endpoints: one route per <see cref="SuiteSearchDefinition{TDocument}"/>, with the request contract owned by the Suite.</summary>
public static class SuiteSearchEndpoints
{
    /// <summary>
    /// Maps <c>GET {pattern}</c>, a JSON search over <paramref name="definition"/>. The query string holds the declared filter names and the
    /// reserved names <c>q</c>, <c>page</c>, <c>sid</c>, <c>seq</c>, <c>submit</c>, <c>dym</c>, <c>sr</c> and <c>lang</c>; any other key, or a value that
    /// does not bind, gives 400 problem details naming the keys (never the values). On an index with several languages (see
    /// <see cref="SuiteWidgetsOptions.ScopeToLanguage"/>), <c>lang</c> names the page's language as a BCP 47 tag and the search shows only the index
    /// language it matches; a tag that matches none searches every language, and one that matches several without one being Kentico's preferred
    /// language, or a <c>lang</c> that is repeated, empty, too long or holds other than letters, digits and hyphens, gives 400. Without it the
    /// search shows Kentico's preferred language of the request. Because any visitor can widen the search to every language this way, the
    /// language is not an access restriction; restrict what a search may return with <see cref="SuiteSearchRequest.AccessFilter"/>. Over <see cref="SuiteWidgetsOptions.SearchesPerMinute"/> per client
    /// IP (<see cref="SuiteWidgetsOptions.TypeAheadPerMinute"/> with <see cref="SuiteSearchEndpointOptions.UseTypeAhead"/>) the endpoint answers 429 with
    /// <c>Retry-After</c> and <c>Lucene-Suite-Limit</c>. Every response is <c>no-store</c> and refuses output cache storage. Requires AddLuceneSuite and AddLuceneSuiteWidgets.
    /// Each hit's <c>data</c> comes from its projector: the endpoint's own (<see cref="SuiteSearchEndpointOptions.UseProjector{TProjector}"/>), else the
    /// one registered for the hit's content type on the index, else the index's, else the default title, URL and summary.
    /// Analytics record each search under the endpoint's name (its <c>WithName</c>, else <paramref name="pattern"/>) as its source. A request with
    /// the header <c>Lucene-Suite-Record: off</c> is never recorded and its response carries no search id, sequence or result references.
    /// With <see cref="SuiteSearchEndpointOptions.UseTypeAhead"/>, the last typed word also matches as a prefix, and a request is recorded only
    /// as a non-submit step of a search the browser tracks (with <c>sid</c> and <c>seq</c>); one without them is not recorded.
    /// </summary>
    /// <typeparam name="TDocument">The index's document type.</typeparam>
    /// <param name="endpoints">The route builder, after the application's services are built.</param>
    /// <param name="pattern">The route pattern, for example <c>/api/store</c>.</param>
    /// <param name="definition">The search: its index and declared filters.</param>
    /// <param name="configure">Sets this endpoint's <see cref="SuiteSearchEndpointOptions"/>; null keeps the defaults.</param>
    /// <returns>The endpoint, for host conventions such as RequireAuthorization, RequireCors and WithName.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="endpoints"/> or <paramref name="definition"/> is null.</exception>
    /// <exception cref="ArgumentException">When <paramref name="pattern"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">
    /// When <typeparamref name="TDocument"/> or the definition is invalid, the index has no searched fields (in the admin's Index settings or
    /// <c>LuceneSuite:SearchFields</c>, unless the site registered its own query factory), an option is out of range, a projector for the index projects another
    /// document type or shares a content type or schema with another, a schema projector's schema is unknown or ambiguous for a content type, or
    /// the Suite's services are not registered; the message names the problem, so the
    /// application fails at startup rather than on the first request. Also when the type-ahead field is blank or is declared on
    /// <typeparamref name="TDocument"/> as anything but a string text or keyword field. Also when the endpoints are built, if the endpoint's name (after
    /// <c>WithName</c>) or its pattern without a name is longer than 100 characters.
    /// </exception>
    public static RouteHandlerBuilder MapLuceneSuiteSearch<TDocument>(this IEndpointRouteBuilder endpoints, string pattern, SuiteSearchDefinition<TDocument> definition,
        Action<SuiteSearchEndpointOptions>? configure = null)
        where TDocument : SuiteDocument, new()
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(definition);

        var endpoint = Create(endpoints.ServiceProvider, pattern, null, definition, configure);
        if (MissingSearchFields(endpoints.ServiceProvider, definition.IndexName) is { } problem)
        {
            throw new InvalidOperationException($"Lucene Suite search endpoint '{pattern}': {problem}");
        }

        // Typed as a Delegate so minimal APIs write the returned IResult; a bare lambda over HttpContext would bind as a RequestDelegate and discard it.
        Func<HttpContext, Task<IResult>> handler = endpoint.HandleAsync;
        var builder = endpoints.MapGet(pattern, handler);

        // The host applies WithName after this method returns, so the effective name is only known when the endpoint is built.
        builder.Finally(built =>
        {
            string name = SuiteSearchEndpoint.EndpointName(built.Metadata, pattern);
            if (name.Length > SearchEventInfo.EndpointMaxLength)
            {
                throw new InvalidOperationException(
                    $"Lucene Suite search endpoint name '{name}' is longer than {SearchEventInfo.EndpointMaxLength} characters; give the endpoint a shorter name with WithName.");
            }
        });
        return builder;
    }

    /// <summary>
    /// Maps <c>GET {pattern}</c>, a JSON search over the search declared as <paramref name="searchName"/> with
    /// <see cref="LuceneSuiteWidgetsServiceCollectionExtensions.AddLuceneSuiteSearch{TDocument}"/>: the same request contract, envelope, rate
    /// limits and tracking as <see cref="MapLuceneSuiteSearch{TDocument}"/> with that definition and those options. Analytics record each search
    /// under the declared name as its source, and projectors receive it, whatever <c>WithName</c> the route carries, so the declared search's
    /// pages and its endpoint count as one source. One declared search may be mapped at several patterns.
    /// <para>
    /// When <paramref name="searchName"/> names a federated search
    /// (<see cref="LuceneSuiteWidgetsServiceCollectionExtensions.AddLuceneSuiteFederatedSearch"/>), the endpoint runs each of its searches with
    /// the same <c>q</c> (and <c>lang</c>, resolved per index) for the same visitor and answers <c>{"query", "groups": [{"name", "result"}]}</c>:
    /// one group per search in declaration order, each <c>result</c> the envelope that search's own endpoint would answer for page 1, with its
    /// own rules, filters, access, page size and status, so one failing search answers unavailable in its group only. Any other key gives 400.
    /// Hits are not merged across groups, since scores from different indexes are not comparable. Each group's search is recorded in its own
    /// index's analytics under its own search id, with the federated name as its source, so a click on a hit counts for the index that holds it.
    /// One request takes one permit of <see cref="SuiteWidgetsOptions.SearchesPerMinute"/> per search it runs; responses are <c>no-store</c> like a single search's.
    /// </para>
    /// </summary>
    /// <param name="endpoints">The route builder, after the application's services are built.</param>
    /// <param name="pattern">The route pattern, for example <c>/api/store</c>.</param>
    /// <param name="searchName">The declared search's name, matched ignoring case.</param>
    /// <returns>The endpoint, for host conventions such as RequireAuthorization and RequireCors.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="endpoints"/> is null.</exception>
    /// <exception cref="ArgumentException">When <paramref name="pattern"/> or <paramref name="searchName"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">
    /// When no search or federated search is declared in code as <paramref name="searchName"/> (a search stored in the admin is served by pages and
    /// widgets only), or the declaration is invalid (the same checks as <see cref="MapLuceneSuiteSearch{TDocument}"/>); the message names the search.
    /// </exception>
    public static RouteHandlerBuilder MapLuceneSuiteSearch(this IEndpointRouteBuilder endpoints, string pattern, string searchName)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentException.ThrowIfNullOrWhiteSpace(searchName);

        // The declaration is built once; startup validation and every mapping share that instance. Stored searches change at run time,
        // so a mapped route never captures one.
        var registry = endpoints.ServiceProvider.GetRequiredService<SuiteSearchRegistry>();
        Func<HttpContext, Task<IResult>> handler = registry.GetFederated(searchName) is { } federated ? federated.HandleAsync : registry.GetDeclared(searchName).HandleAsync;
        return endpoints.MapGet(pattern, handler);
    }

    /// <summary>
    /// Says why every search of <paramref name="indexName"/> would fail with the Suite's own query factory: no searched fields in the admin's
    /// Index settings or in <c>LuceneSuite:SearchFields</c>. Null when it has fields, or when the site registered its own query factory, which
    /// chooses the fields itself. Reads the index settings, which may read the database.
    /// </summary>
    /// <param name="services">The application's root services.</param>
    /// <param name="indexName">The searched index.</param>
    internal static string? MissingSearchFields(IServiceProvider services, string indexName) =>
        services.GetService<ISearchQueryFactory>() is DefaultSearchQueryFactory factory && factory.Fields(indexName).Count == 0
            ? DefaultSearchQueryFactory.NoFields(indexName)
            : null;

    /// <summary>Checks a search and builds what runs it: the search service, the projection and the endpoint around them.</summary>
    /// <typeparam name="TDocument">The index's document type.</typeparam>
    /// <param name="services">The application's root services.</param>
    /// <param name="label">The route pattern, or the declared name; it names the search in messages and logs.</param>
    /// <param name="name">The declared name, which analytics and projectors receive whatever the route's name; null for an endpoint mapped with its own definition.</param>
    /// <param name="definition">The search: its index and declared filters.</param>
    /// <param name="configure">Sets the search's <see cref="SuiteSearchEndpointOptions"/>; null keeps the defaults.</param>
    /// <param name="search">A search service already created for this search, used instead of the one the options name; null to take it from the options.</param>
    /// <returns>The search, ready to answer requests and render pages.</returns>
    /// <exception cref="InvalidOperationException">When the document type, the definition, an option or a projector is invalid, or the Suite's services are not registered.</exception>
    internal static SuiteSearchEndpoint Create<TDocument>(IServiceProvider services, string label, string? name, SuiteSearchDefinition<TDocument> definition,
        Action<SuiteSearchEndpointOptions>? configure, ISuiteSearchService? search = null)
        where TDocument : SuiteDocument, new()
    {
        // The document type's own checks (the same the index writer runs), then the definition's: both throw InvalidOperationException.
        _ = SuiteDocumentMap<TDocument>.Fields;
        var binder = services.GetRequiredService<ISuiteSearchBinder>();
        binder.Bind(definition, []);

        var options = new SuiteSearchEndpointOptions();
        configure?.Invoke(options);
        options.Validate(label, SuiteDocumentCatalog<TDocument>.Instance);
        CheckTypeAheadField<TDocument>(label, options.TypeAheadField);

        // A per-endpoint service is wrapped like the site-wide one, so its searches are recorded too.
        search ??= options.SearchServiceType is { } type ? SearchCaptureService.Create(services, type) : services.GetRequiredService<ISuiteSearchService>();
        var timeProvider = services.GetRequiredService<TimeProvider>();
        var logger = services.GetRequiredService<ILogger<SuiteSearchEndpoint>>();

        // Projected data is serialized with the host's JSON settings, the same Results.Json writes the envelope with.
        var json = services.GetService<IOptions<JsonOptions>>()?.Value.SerializerOptions ?? JsonSerializerOptions.Web;
        var projection = new SuiteHitProjection<TDocument>(definition.IndexName, label, options, services.GetServices<SuiteProjectorRegistration>(),
            services.GetRequiredService<ReusableSchemaMap>(), json, timeProvider, logger);
        return new SuiteSearchEndpoint(
            label,
            name,
            definition,
            options,
            search,
            binder,
            services.GetRequiredService<SuitePreviewReader>(),
            services.GetRequiredService<AnalyticsRequestFilter>(),
            // Type-ahead keystrokes have their own budget, so typing never uses up the search page's.
            options.TypeAheadField is null ? services.GetRequiredService<SuiteSearchRateLimiter>() : services.GetRequiredService<SuiteTypeAheadRateLimiter>(),
            services.GetRequiredService<SuiteSearchRateLimiter>(),
            services.GetRequiredService<IOptions<SuiteWidgetsOptions>>(),
            services.GetRequiredService<SuiteSearchLanguage>(),
            projection,
            json,
            timeProvider,
            logger);
    }

    /// <summary>
    /// Checks that a type-ahead field can match a text prefix: a field <typeparamref name="TDocument"/> declares must hold strings indexed as
    /// text or keyword. A field it does not declare (a Kentico base field or one the indexing strategy writes) is accepted.
    /// </summary>
    /// <typeparam name="TDocument">The index's document type.</typeparam>
    /// <param name="label">The route pattern or declared name, for the message.</param>
    /// <param name="field">The type-ahead field, or null when the endpoint is not a type-ahead endpoint.</param>
    /// <exception cref="InvalidOperationException">When the declared field is a number, date, boolean, GUID or stored-only field.</exception>
    private static void CheckTypeAheadField<TDocument>(string label, string? field)
        where TDocument : SuiteDocument, new()
    {
        var declared = field is null ? null : SuiteDocumentMap<TDocument>.Fields.FirstOrDefault(candidate => string.Equals(candidate.Name, field, StringComparison.Ordinal));
        if (declared is not null && (declared.ValueType != SuiteValueType.String || declared.Kind is not (SuiteFieldKind.Text or SuiteFieldKind.Keyword)))
        {
            throw new InvalidOperationException(
                $"Lucene Suite search endpoint {label} cannot use type-ahead on field '{field}': {typeof(TDocument).Name} indexes it as {declared.Kind} {declared.ValueType}, not as text.");
        }
    }
}

/// <summary>
/// One search, mapped as an endpoint or declared by name: validates the query string, runs the search with tracking rules, and shapes the JSON
/// envelope or the page model.
/// </summary>
internal sealed class SuiteSearchEndpoint
{
    /// <summary>Most keys a 400 response names.</summary>
    internal const int MaxErrorKeys = 10;

    /// <summary>Longest undeclared key a 400 response names; longer ones are only counted.</summary>
    internal const int MaxKeyLength = 64;

    /// <summary>The 400 entry that counts undeclared keys beyond <see cref="MaxErrorKeys"/>.</summary>
    internal const string UnknownKey = "unknown";

    /// <summary>Suffix of a range filter's lower-bound key on a page (<c>price.min</c>), as a range form's number or date input submits it.</summary>
    internal const string RangeMinSuffix = ".min";

    /// <summary>Suffix of a range filter's upper-bound key on a page (<c>price.max</c>).</summary>
    internal const string RangeMaxSuffix = ".max";

    /// <summary>The <c>sr</c> parameter: accepted and ignored, since it belongs to the landing page of a result link.</summary>
    private const string ResultReferenceParameter = SuiteResultReference.QueryParameter;

    /// <summary>The <c>relatedTo</c> parameter of the JSON endpoint: the ItemGuid of an item whose related items are searched instead of text.</summary>
    internal const string RelatedToParameter = "relatedTo";

    private readonly string label;
    private readonly string? name;
    private readonly SuiteSearchDefinition definition;
    private readonly SuiteSearchEndpointOptions options;
    private readonly ISuiteSearchService search;
    private readonly ISuiteSearchBinder binder;
    private readonly SuitePreviewReader previewReader;
    private readonly AnalyticsRequestFilter requestFilter;
    private readonly SuitePerIpRateLimiter limiter;
    private readonly SuiteSearchRateLimiter pageLimiter;
    private readonly IOptions<SuiteWidgetsOptions> widgets;

    /// <summary>Decides the language each search is limited to.</summary>
    private readonly SuiteSearchLanguage language;
    private readonly ISuiteHitProjection projection;
    private readonly JsonSerializerOptions json;

    /// <summary>The host's JSON settings with an encoder that escapes HTML-sensitive characters, for the envelope a page writes into its markup.</summary>
    private readonly JsonSerializerOptions pageJson;
    private readonly ILogger<SuiteSearchEndpoint> logger;
    private readonly LogThrottle failures;
    private readonly Dictionary<string, string> declared;

    /// <summary>The search's show-only restriction, built once from its options; null for none.</summary>
    private readonly global::Lucene.Net.Search.Query? showOnly;

    /// <summary>Creates the search.</summary>
    /// <param name="label">The route pattern, or the declared name, for log messages.</param>
    /// <param name="name">The declared name, recorded as the analytics source and given to projectors; null to use the routed endpoint's name.</param>
    /// <param name="definition">The search, already validated.</param>
    /// <param name="options">This search's settings, already validated.</param>
    /// <param name="search">The search service, wrapped in analytics capture.</param>
    /// <param name="binder">Binds the filter values.</param>
    /// <param name="previewReader">Reads the request's preview state, shared with the components and widgets.</param>
    /// <param name="requestFilter">Tells bots, prefetches and disabled analytics apart from visitor searches.</param>
    /// <param name="limiter">The per-IP search or type-ahead limit of the endpoint.</param>
    /// <param name="pageLimiter">The per-IP search limit a page's search shares with the search endpoints.</param>
    /// <param name="widgets">Site-wide defaults of the settings left null.</param>
    /// <param name="language">Decides the language each search is limited to.</param>
    /// <param name="projection">Projects each page of hits; it logs its own failures.</param>
    /// <param name="json">The host's JSON settings, the same the envelope is written with.</param>
    /// <param name="timeProvider">Times the failure log throttle.</param>
    /// <param name="logger">Receives search failures, at most one a minute.</param>
    public SuiteSearchEndpoint(string label, string? name, SuiteSearchDefinition definition, SuiteSearchEndpointOptions options, ISuiteSearchService search,
        ISuiteSearchBinder binder, SuitePreviewReader previewReader, AnalyticsRequestFilter requestFilter,
        SuitePerIpRateLimiter limiter, SuiteSearchRateLimiter pageLimiter, IOptions<SuiteWidgetsOptions> widgets, SuiteSearchLanguage language, ISuiteHitProjection projection, JsonSerializerOptions json, TimeProvider timeProvider,
        ILogger<SuiteSearchEndpoint> logger)
    {
        (this.label, this.name, this.definition, this.options, this.search, this.binder) = (label, name, definition, options, search, binder);
        (this.previewReader, this.requestFilter, this.limiter, this.pageLimiter, this.widgets, this.language, this.projection, this.json, this.logger) =
            (previewReader, requestFilter, limiter, pageLimiter, widgets, language, projection, json, logger);
        // Hosts often relax escaping (UnsafeRelaxedJsonEscaping), which would let "</script>" in a query or hit close the page's data block.
        pageJson = new JsonSerializerOptions(json) { Encoder = JavaScriptEncoder.Default };
        failures = new LogThrottle(timeProvider, TimeSpan.FromMinutes(1));
        declared = definition.Filters.ToDictionary(filter => filter.Name, filter => filter.Name, StringComparer.OrdinalIgnoreCase);
        showOnly = SuiteShowOnly.Query(options.ShowOnlyRows);
    }

    /// <summary>The index the search runs on.</summary>
    internal string IndexName => definition.IndexName;

    /// <summary>The search's definition.</summary>
    internal SuiteSearchDefinition Definition => definition;

    /// <summary>Who runs a search: the JSON endpoint, strict about its query string, or a server-rendered page, which ignores keys it does not own.</summary>
    internal enum Mode
    {
        /// <summary>The JSON endpoint: the endpoint's tracking rules, type-ahead and serialized projections.</summary>
        Endpoint,

        /// <summary>A page: the page's tracking rules (<see cref="SuiteSearchHttp.PageStep"/>), no type-ahead, and projected objects kept as they are.</summary>
        Page,
    }

    /// <summary>Answers one request.</summary>
    /// <param name="context">The request; its response gets no-store and refuses output caching.</param>
    /// <returns>
    /// 200 with the envelope (status ok, notSearched, or unavailable when the search or a projector failed); 400 problem details naming the
    /// offending keys; 429 over the rate limit, with <c>Retry-After</c> and <c>Lucene-Suite-Limit</c>.
    /// </returns>
    /// <remarks>May record the search in analytics, read the contact's groups and run projectors with the request's services.</remarks>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    public async Task<IResult> HandleAsync(HttpContext context)
    {
        // Results vary by contact group and preview state, so no response may be stored by the host's output cache or a browser.
        SuiteSearchHttp.DisableCaching(context);
        if (!limiter.TryAcquire(context))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var run = await RunAsync(context, Mode.Endpoint);
        return Envelope(run, context.Request) is { } envelope
            ? Results.Json(envelope)
            : Results.ValidationProblem(Problems(run.Input.Errors, run.Input.UnknownKeys), detail: "The query string does not fit this search.");
    }

    /// <summary>
    /// Runs the search as one group of a federated search: the endpoint's rules on <paramref name="query"/> instead of the request's query string,
    /// recorded under <paramref name="source"/>. The caller has already taken the rate limit permit and set no-store.
    /// </summary>
    /// <param name="context">The federated request.</param>
    /// <param name="query">The group's parameters: the query text and the page's language.</param>
    /// <param name="source">The federated search's name, recorded in analytics as the search's source.</param>
    /// <returns>The group's envelope, or the problems that make the request invalid (never both).</returns>
    /// <remarks>May record the search in analytics, read the contact's groups and run projectors with the request's services.</remarks>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    internal async Task<(SearchEndpointResponse? Envelope, Dictionary<string, string[]>? Problems)> GroupAsync(HttpContext context, IQueryCollection query, string source)
    {
        var run = await RunAsync(context, Mode.Endpoint, query, source);
        return Envelope(run, context.Request) is { } envelope ? (envelope, null) : (null, Problems(run.Input.Errors, run.Input.UnknownKeys));
    }

    /// <summary>Runs the search for a page and builds its public model.</summary>
    /// <param name="context">The page request; its response gets no-store whenever the query string asks for a search.</param>
    /// <returns>
    /// The page's search; rejected values, search or projector failures and a search over <see cref="SuiteWidgetsOptions.SearchesPerMinute"/> become
    /// statuses, never exceptions.
    /// </returns>
    /// <remarks>Takes a permit of the per-IP search limit when it searches outside edit mode. May record the search in analytics, read the contact's groups and run projectors with the request's services.</remarks>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    public async Task<SuiteSearchPage> PageAsync(HttpContext context) => ToPage(context, await RunAsync(context, Mode.Page));

    /// <summary>
    /// Runs the search for the items related to <paramref name="item"/> on a page: the page's language, preview state, show-only restriction and
    /// search limit, but none of the page's query string, and never tracked.
    /// </summary>
    /// <param name="context">The page request; its response gets no-store.</param>
    /// <param name="item">The ItemGuid of the item whose related items are found.</param>
    /// <param name="count">How many related items to find, from 1 to <see cref="SearchExecutor.MaxPageSize"/>.</param>
    /// <returns>The related items as the first page; failures and a search over the limit become statuses, never exceptions.</returns>
    /// <remarks>Takes a permit of the per-IP search limit outside edit mode. May read the contact's groups and run projectors with the request's services.</remarks>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    internal async Task<SuiteSearchPage> RelatedAsync(HttpContext context, Guid item, int count) =>
        ToPage(context, await RunAsync(context, Mode.Page, QueryCollection.Empty, related: (item, count)));

    /// <summary>Builds a page's public model from its run.</summary>
    /// <param name="context">The page request.</param>
    /// <param name="run">The page's run.</param>
    /// <returns>The page's search.</returns>
    private SuiteSearchPage ToPage(HttpContext context, Run run)
    {
        var hits = new List<SuiteSearchPageHit>();
        if (run.Status == SuiteSearchPageStatus.Ok)
        {
            int first = ((run.Input.Page - 1) * run.PageSize) + 1;
            foreach (var (hit, index) in run.Response!.Hits.Select((hit, index) => (hit, index)))
            {
                // A hit a projector leaves out is skipped, and the others keep their positions.
                if (run.Data![index] is not { } data)
                {
                    continue;
                }

                int position = first + index;
                var fields = options.DefaultData(hit, context.Request);
                string? reference = Reference(hit, position, run.SearchId, run.Sequence, context.Request);
                hits.Add(new SuiteSearchPageHit
                {
                    ItemGuid = hit.ItemGuid,
                    Position = position,
                    Href = reference is null ? fields.Url : QueryHelpers.AddQueryString(fields.Url!, SuiteResultReference.QueryParameter, reference),
                    Tracked = reference is not null,
                    Data = data,
                    Title = fields.Title,
                    Url = fields.Url,
                    Summary = fields.Summary,
                });
            }
        }

        // The page model keeps the rules' data whatever IncludeRuleData says: it reaches the browser only through a view that writes it.
        var rules = run.Status == SuiteSearchPageStatus.Ok ? SearchEndpointRules.From(run.Response!, includeData: true) : null;
        return new SuiteSearchPage
        {
            Status = run.Status,
            Query = QueryScrubber.Normalize(run.Input.Query),
            RawQuery = run.Input.Query,
            Bound = run.Bound,
            Filters = Manifest(run, context),
            State = run.Bound.State,
            Page = run.Input.Page,
            PageSize = run.PageSize,
            TotalPages = run.TotalPages,
            TotalHits = run.Status == SuiteSearchPageStatus.Ok ? run.Response!.TotalHits : 0,
            DidYouMean = run.Status == SuiteSearchPageStatus.Ok ? run.Response!.DidYouMean : null,
            Interpretation = run.Status == SuiteSearchPageStatus.Ok ? run.Response!.Interpretation : null,
            NaturalLanguageOff = run.Input.NaturalLanguageOff || (run.Status == SuiteSearchPageStatus.Ok && run.Response!.Interpretation is not null),
            SearchId = run.SearchId,
            Sequence = run.Sequence,
            Hits = hits,
            Synonyms = rules?.Synonyms ?? [],
            Stopwords = rules?.Stopwords ?? [],
            RuleData = rules?.Data ?? [],
            // Edit mode shows no results, so the page's data says nothing was searched.
            PageData = editMode => SerializePageData(editMode ? run with { Status = SuiteSearchPageStatus.NotSearched } : run, context.Request),
        };
    }

    /// <summary>
    /// The JSON a page writes into its data block: the envelope the endpoint sends for <paramref name="run"/>, or <c>{"status":"invalid"}</c>,
    /// serialized with the host's JSON settings but with HTML-sensitive characters always escaped, so no value can close a script element. When the
    /// projected data cannot be serialized, the failure is logged (at most once a minute) and the envelope says unavailable, as the endpoint's would.
    /// </summary>
    /// <param name="run">The page's run.</param>
    /// <param name="request">The page request, for the path base and host of same-site links.</param>
    /// <returns>The JSON text.</returns>
    private string SerializePageData(Run run, HttpRequest request)
    {
        try
        {
            return Envelope(run, request) is { } envelope ? JsonSerializer.Serialize(envelope, pageJson) : """{"status":"invalid"}""";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (failures.ShouldLog())
            {
                // The serializer's or host data's exception message may quote the search text or hit data, so only its type is logged.
                logger.LogWithoutText(LogLevel.Error, exception, "Lucene Suite search {Endpoint} on index {Index} could not serialize its page data; the page's data says unavailable.", label, definition.IndexName);
            }

            return JsonSerializer.Serialize(Envelope(run with { Status = SuiteSearchPageStatus.Unavailable }, request), pageJson);
        }
    }

    /// <summary>
    /// The endpoint's JSON body for a run: the results with hits, filters, Did you mean and rule output when it is ok, otherwise an envelope without
    /// results or tracking. The endpoint and a page's data block both use it, so they always agree.
    /// </summary>
    /// <param name="run">The outcome of <see cref="RunAsync"/>; a page's projected objects are serialized with the host's JSON settings.</param>
    /// <param name="request">The request, for the path base and host of same-site links.</param>
    /// <returns>The envelope; null when the run is invalid, which the endpoint answers with problem details instead.</returns>
    /// <remarks>Serializing a page's projected objects throws whatever their serialization throws; <see cref="SerializePageData"/> catches it.</remarks>
    private SearchEndpointResponse? Envelope(Run run, HttpRequest request)
    {
        var input = run.Input;
        switch (run.Status)
        {
            case SuiteSearchPageStatus.Invalid:
                return null;
            case SuiteSearchPageStatus.NotSearched or SuiteSearchPageStatus.Unavailable:
                return new SearchEndpointResponse(run.Status == SuiteSearchPageStatus.NotSearched ? "notSearched" : "unavailable", input.Query, 0, input.Page,
                    run.PageSize, 0, input.Page > 1, false, null, null, null,
                    [.. Manifest(run, request.HttpContext).Select(entry => new SearchEndpointFilter(entry.Name, entry.Identifier, entry.Label, entry.Active, entry.Visible, null, entry.Data, null))],
                    [], null);
            case SuiteSearchPageStatus.Ok:
            default:
                break;
        }

        var response = run.Response!;
        int first = ((input.Page - 1) * run.PageSize) + 1;

        // Positions count every hit, so a hit a projector leaves out keeps the others' positions and the total unchanged. The endpoint's data is
        // already serialized; a page's is serialized here with the same settings.
        var hits = response.Hits.Select((hit, index) => run.Data![index] is { } data
                ? Hit(hit, first + index, run.SearchId, run.Sequence, request, data as JsonElement? ?? JsonSerializer.SerializeToElement(data, data.GetType(), json))
                : null)
            .OfType<SearchEndpointHit>().ToList();
        var didYouMean = response.DidYouMean is { } suggestion
            ? new SearchEndpointDidYouMean(suggestion.Text, SuiteSearchUrl.NewSearchLink(suggestion.Text, run.SearchId))
            : null;
        // Rule custom data is marketer-authored, so it reaches the browser only when the endpoint opts in.
        var rules = SearchEndpointRules.From(response, options.IncludeRuleData);
        return new SearchEndpointResponse("ok", input.Query, response.TotalHits, input.Page, run.PageSize, run.TotalPages, input.Page > 1,
            input.Page < run.TotalPages, didYouMean, run.SearchId, run.Sequence, Filters(Manifest(run, request.HttpContext), run.Bound), hits, rules)
        {
            Interpretation = response.Interpretation,
        };
    }

    /// <summary>
    /// The filters to show for a run, in the request's language (<see cref="LuceneSuiteText.Filters"/>): described from the results (options,
    /// counts, visibility) when the search ran, otherwise as bound, without options. The endpoint's envelope and the page model both use it, so
    /// they always agree.
    /// </summary>
    /// <param name="run">The outcome of <see cref="RunAsync"/>.</param>
    /// <param name="context">The request, whose language the labels follow.</param>
    /// <returns>One entry per declared filter, in declaration order.</returns>
    private IReadOnlyList<SuiteFilterManifestEntry> Manifest(Run run, HttpContext context) =>
        context.RequestServices.GetRequiredService<LuceneSuiteText>()
            .Filters(run.Bound, run.Status == SuiteSearchPageStatus.Ok ? binder.Describe(run.Bound, run.Response!) : run.Bound.Filters);

    /// <summary>
    /// Reads the request, decides tracking, binds, searches and projects: the steps the endpoint and a page share. The endpoint answers rejected
    /// keys and values with 400; a page ignores keys it does not own and shows rejected values as <see cref="SuiteSearchPageStatus.Invalid"/>.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="mode">The endpoint's rules or a page's.</param>
    /// <param name="query">The parameters to read instead of the request's query string; null reads the request's.</param>
    /// <param name="source">The analytics source to record instead of the search's own name; null records the search's name.</param>
    /// <returns>The outcome; never null.</returns>
    /// <remarks>
    /// On a page, sets no-store unless the outcome is <see cref="SuiteSearchPageStatus.NotSearched"/>, and a search outside edit mode takes a
    /// permit of the per-IP search limit the endpoints share; over it, the outcome is <see cref="SuiteSearchPageStatus.Unavailable"/>. May record the search in analytics, read
    /// the contact's groups and run projectors with the request's services.
    /// </remarks>
    /// <param name="related">On a page, the item whose related items are searched and how many, instead of a text search.</param>
    /// <exception cref="OperationCanceledException">When the client aborts while a projector runs.</exception>
    private async Task<Run> RunAsync(HttpContext context, Mode mode, IQueryCollection? query = null, string? source = null, (Guid Item, int Count)? related = null)
    {
        query ??= context.Request.Query;
        bool page = mode == Mode.Page;
        var site = widgets.Value;
        int pageSize = related?.Count ?? options.PageSize ?? site.PageSize;
        int maxPage = SearchExecutor.MaxResultWindow / pageSize;
        var input = Read(query, maxPage, strict: !page);
        input.RelatedTo ??= related?.Item;
        var previewState = previewReader.Get(context);
        // Fail-closed: an unreadable state counts as preview, so it is never tracked and never gets contact-group results.
        bool preview = previewState.IsPreview;
        // The same name the analytics source and the projectors see: a declared search's name, whichever route or page runs it.
        string endpointName = name ?? EndpointName(context.GetEndpoint()?.Metadata ?? [], label);

        bool tracked;
        bool continues;
        bool isSubmit;
        Guid? didYouMeanOf;
        // Type-ahead is an endpoint feature: a page always runs the full search.
        string? typeAheadField = page ? null : options.TypeAheadField;
        if (page)
        {
            // A page is never tracked in preview or edit mode or for related items, and a cross-site link with sid starts a new search.
            tracked = options.Track && !preview && input.RelatedTo is null;
            (continues, isSubmit, didYouMeanOf) = SuiteSearchHttp.PageStep(context.Request, input.SearchId, input.IsSubmit, input.DidYouMeanOf, input.Query);
            continues &= tracked;
            didYouMeanOf = tracked ? didYouMeanOf : null;
        }
        else
        {
            // Tracking: never in preview, for bots or prefetches, or from another site, or for related items; continuation only with sid and seq.
            // The record-off header (sent by sections that follow a page's main search) can only turn recording off, so a search is never counted twice.
            // A type-ahead keystroke is recorded only as a step of a search the browser already tracks, so typing never counts as new searches.
            tracked = options.Track && input.RelatedTo is null && (typeAheadField is null || input.SearchId is not null) && !preview && SuiteSearchHttp.IsSameOrigin(context.Request)
                && !SuiteSearchHttp.IsRecordOff(context.Request) && requestFilter.ShouldCapture();
            continues = tracked && input.SearchId is not null;
            // A new search is the visitor's submit; a continued one is a page or filter change unless the client says it was submitted.
            // A type-ahead request is never the submit: the search the visitor submits is the one the browser sends on Enter.
            isSubmit = typeAheadField is null && input.Query.Length > 0 && (!continues || input.IsSubmit);
            didYouMeanOf = tracked ? input.DidYouMeanOf : null;
        }

        var bound = binder.Bind(definition, page ? PageValues(query) : WithoutEmptyFilterValues(query), new SuiteSearchRequest
        {
            IndexName = definition.IndexName,
            Query = input.Query,
            RelatedTo = input.RelatedTo,
            Page = input.Page,
            PageSize = pageSize,
            SearchId = continues ? input.SearchId : null,
            Sequence = continues ? input.Sequence : null,
            IsSubmit = isSubmit,
            DidYouMeanOf = didYouMeanOf,
            TrackAnalytics = tracked,
            Endpoint = source ?? endpointName,
            TypeAheadField = typeAheadField,
        });

        var run = new Run(input, pageSize, bound);
        input.Errors.AddRange(bound.Rejected.Select(rejected => (rejected, "One or more values do not fit this filter.")));

        // A page searches in its own language (its URL's); an endpoint request may name the page's language with lang.
        var (languageName, languageProblem) = language.Resolve(context, definition.IndexName,
            !page && query.TryGetValue(SuiteSearchUrl.LanguageParameter, out var tag) ? tag : (StringValues?)null);
        if (languageProblem is not null)
        {
            input.Errors.Add((SuiteSearchUrl.LanguageParameter, languageProblem));
        }
        if (input.Errors.Count > 0 || input.UnknownKeys.Count > 0)
        {
            if (page)
            {
                SuiteSearchHttp.DisableCaching(context);
            }

            return run with { Status = SuiteSearchPageStatus.Invalid };
        }

        if (input.Query.Length == 0 && input.RelatedTo is null && bound.State.Count == 0 && !(options.SearchOnEmptyQuery ?? site.SearchOnEmptyQuery))
        {
            return run with { Status = SuiteSearchPageStatus.NotSearched };
        }

        if (page)
        {
            // Results vary by contact group and preview state and carry search ids, so the page must not be cached.
            SuiteSearchHttp.DisableCaching(context);

            // Pages share the endpoints' per-IP search budget, so rendering pages cannot bypass it; editors in edit mode see no results and take none.
            if (!previewState.IsEditMode && !pageLimiter.TryAcquire(context))
            {
                return run with { Status = SuiteSearchPageStatus.Unavailable };
            }
        }

        // A submitted sentence may become filters plus the words left over; the visitor's text stays the run's query and the recorded one.
        // Editors in edit mode see no results, so their searches never call the chat client.
        SuiteInterpretation? interpretation = null;
        var typed = bound;
        if (!input.NaturalLanguageOff && !previewState.IsEditMode
            && await context.RequestServices.GetRequiredService<NaturalLanguageFilters>().InterpretAsync(bound, languageName, context.RequestAborted) is { } interpreted)
        {
            (bound, interpretation) = interpreted;
            run = run with { Bound = bound };
        }

        // The request as the search runs it.
        SuiteSearchRequest Final(SuiteSearchRequest request) => request with
        {
            // An editor's preview is not the visitor contact group and member rules target; otherwise the search service reads the visitor's.
            IsPreview = preview,
            // Applied after binding, so no query-string value can reach or remove it.
            ShowOnly = showOnly,
            LanguageName = languageName,
        };

        SuiteSearchResponse response;
        try
        {
            response = await search.SearchAsync(Final(bound.Request) with
            {
                // An interpretation that finds nothing gives way to the sentence as typed.
                AsTyped = interpretation is null ? null : Final(typed.Request),
            }, context.RequestAborted);
            if (response.RanAsTyped)
            {
                (bound, interpretation) = (typed, null);
                run = run with { Bound = bound };
            }

            response = response with { Interpretation = interpretation };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (failures.ShouldLog())
            {
                // A host hook's exception message may quote the search text, so only its type is logged.
                logger.LogWithoutText(LogLevel.Error, exception, "Lucene Suite search endpoint {Endpoint} on index {Index} failed; it answered with the status unavailable.", label, definition.IndexName);
            }

            return run with { Status = SuiteSearchPageStatus.Unavailable };
        }

        // The search is already recorded; a failed projection still answers unavailable without changing that.
        // Projectors may load drafts in preview, so they get Kentico's own state, never the fail-closed one.
        var data = await projection.ProjectAsync(context, response, bound, previewState.KenticoPreview, endpointName, serialize: !page, context.RequestAborted);
        if (data is null)
        {
            return run with { Status = SuiteSearchPageStatus.Unavailable };
        }

        return run with
        {
            Status = SuiteSearchPageStatus.Ok,
            Response = response,
            Data = data,
            SearchId = tracked ? response.SearchId : null,
            // The sequence the search was recorded under: a reused sequence for another state got a fresh one, which the answer and every sr carry.
            Sequence = tracked ? response.RecordedSequence ?? (continues ? input.Sequence : 1) : null,
            TotalPages = Math.Min((response.TotalHits + pageSize - 1) / pageSize, maxPage),
        };
    }

    /// <summary>
    /// A page's filter values: the query string, with each shipped range filter's <c>{name}.min</c> and <c>{name}.max</c> (as a range form
    /// submits them) composed into <c>{name}=min..max</c>. When either key is present, even empty, the pair replaces any <c>{name}</c> value, so
    /// a form with both inputs empty clears the range; an empty side is open. Empty values of declared filters are dropped, as on the endpoint.
    /// </summary>
    /// <param name="query">The page's query string.</param>
    /// <returns>The values to bind.</returns>
    private List<KeyValuePair<string, StringValues>> PageValues(IQueryCollection query)
    {
        var ranges = definition.Filters
            .Where(filter => filter.FilterType == typeof(RangeFilter) && (query.ContainsKey(filter.Name + RangeMinSuffix) || query.ContainsKey(filter.Name + RangeMaxSuffix)))
            .Select(filter => filter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // A repeated key joins its values with commas, which no range side parses, so the page shows the value as rejected.
        return WithoutEmptyFilterValues(query.Where(pair => !ranges.Contains(pair.Key)))
            .Concat(ranges.Select(name => (Name: name, Min: query[name + RangeMinSuffix].ToString().Trim(), Max: query[name + RangeMaxSuffix].ToString().Trim()))
                .Where(range => range.Min.Length > 0 || range.Max.Length > 0)
                .Select(range => new KeyValuePair<string, StringValues>(range.Name, $"{range.Min}..{range.Max}")))
            .ToList();
    }

    /// <summary>
    /// The values with every empty value of a declared filter dropped, and a declared filter left with none dropped: an empty value means
    /// "no choice" (a form's relevance sort option, a cleared select, <c>brand=</c>), so it filters nothing rather than being rejected.
    /// </summary>
    /// <param name="values">The query string's pairs.</param>
    /// <returns>The pairs to bind.</returns>
    private IEnumerable<KeyValuePair<string, StringValues>> WithoutEmptyFilterValues(IEnumerable<KeyValuePair<string, StringValues>> values) =>
        values.Select(pair => declared.ContainsKey(pair.Key) ? new KeyValuePair<string, StringValues>(pair.Key, pair.Value.Where(value => !string.IsNullOrEmpty(value)).ToArray()) : pair)
            .Where(pair => pair.Value.Count > 0);

    /// <summary>The endpoint's name: its last <see cref="IEndpointNameMetadata"/> (set by <c>WithName</c>), else its route pattern.</summary>
    /// <param name="metadata">The endpoint's metadata, at build time or from the routed endpoint.</param>
    /// <param name="pattern">The route pattern mapped.</param>
    /// <returns>The name analytics record as the search's source and projectors receive.</returns>
    internal static string EndpointName(IEnumerable<object> metadata, string pattern) =>
        metadata.OfType<IEndpointNameMetadata>().LastOrDefault()?.EndpointName ?? pattern;

    /// <summary>Reads and checks the reserved parameters and sorts the other keys into declared filters and undeclared keys; never throws.</summary>
    /// <param name="query">The query string.</param>
    /// <param name="maxPage">The last page inside the result window.</param>
    /// <param name="strict">
    /// True for the endpoint: every problem is reported, undeclared keys included. False for a page: undeclared keys are ignored, and a malformed
    /// <c>sid</c>, <c>seq</c>, <c>submit</c> or <c>dym</c> only drops the continuation or credit; only <c>q</c> and <c>page</c> problems are reported.
    /// </param>
    /// <returns>The parsed values (defaults where a value was rejected) with the problems found.</returns>
    private EndpointInput Read(IQueryCollection query, int maxPage, bool strict)
    {
        var input = new EndpointInput();
        Guid? searchId = null;
        int? sequence = null;
        foreach (var (key, values) in query)
        {
            string name = key.ToLowerInvariant();

            // relatedTo belongs to the JSON endpoint alone: a page and a type-ahead endpoint treat it like any key they do not own.
            if (strict && options.TypeAheadField is null && string.Equals(key, RelatedToParameter, StringComparison.OrdinalIgnoreCase))
            {
                input.RelatedTo = values.Count == 1 && SuiteSearchHttp.TryParseSearchId(values[0], out var source) ? source : null;
                if (input.RelatedTo is null)
                {
                    input.Errors.Add((RelatedToParameter, "Use one item GUID other than the empty one."));
                }

                continue;
            }

            if (name is not (SuiteSearchUrl.QueryParameter or SuiteSearchUrl.PageParameter or SuiteSearchUrl.SearchIdParameter or SuiteSearchUrl.SequenceParameter
                or SuiteSearchUrl.SubmitParameter or SuiteSearchUrl.DidYouMeanParameter or SuiteSearchUrl.NaturalLanguageParameter))
            {
                // lang is read by the language scope, which ignores it where no scope applies.
                if (strict && name is not (ResultReferenceParameter or SuiteSearchUrl.LanguageParameter) && !declared.ContainsKey(key))
                {
                    input.UnknownKeys.Add(key);
                }

                continue;
            }

            // A page reports only the problems of the text and the page; the tracking parameters fall back to a new search.
            bool reported = strict || name is SuiteSearchUrl.QueryParameter or SuiteSearchUrl.PageParameter;
            if (values.Count != 1)
            {
                if (reported)
                {
                    input.Errors.Add((name, "Give this parameter once."));
                }

                continue;
            }

            string value = values[0] ?? string.Empty;
            string? problem = null;
            switch (name)
            {
                case SuiteSearchUrl.QueryParameter:
                    input.Query = value.Trim();
                    if (input.Query.Length > SearchExecutor.MaxTextLength)
                    {
                        problem = $"Use at most {SearchExecutor.MaxTextLength} characters.";
                    }

                    break;
                case SuiteSearchUrl.PageParameter:
                    int? page = SuiteSearchHttp.TryParseInt(value, 1, maxPage);
                    input.Page = page ?? 1;
                    problem = page is null ? $"Use a whole number from 1 to {maxPage}." : null;
                    break;
                case SuiteSearchUrl.SearchIdParameter:
                    searchId = SuiteSearchHttp.TryParseSearchId(value, out var id) ? id : null;
                    problem = searchId is null ? "Use a search ID: a GUID other than the empty one." : null;
                    break;
                case SuiteSearchUrl.SequenceParameter:
                    sequence = SuiteSearchHttp.TryParseInt(value, 1, SuiteSearchUrl.MaxSequence);
                    problem = sequence is null ? $"Use a whole number from 1 to {SuiteSearchUrl.MaxSequence}." : null;
                    break;
                case SuiteSearchUrl.SubmitParameter:
                    input.IsSubmit = value == "1";
                    problem = input.IsSubmit ? null : "Use 1, or leave the parameter out.";
                    break;
                case SuiteSearchUrl.NaturalLanguageParameter:
                    input.NaturalLanguageOff = value == SuiteSearchUrl.NaturalLanguageOff;
                    problem = input.NaturalLanguageOff ? null : "Use off, or leave the parameter out.";
                    break;
                default:
                    input.DidYouMeanOf = SuiteSearchHttp.TryParseSearchId(value, out var shownBy) ? shownBy : null;
                    problem = input.DidYouMeanOf is null ? "Use a search ID: a GUID other than the empty one." : null;
                    break;
            }

            if (problem is not null && reported)
            {
                input.Errors.Add((name, problem));
            }
        }

        // sid and seq continue a search together: to the endpoint one without the other is a client mistake; on a page it starts a new search.
        bool searchIdGiven = query.ContainsKey(SuiteSearchUrl.SearchIdParameter);
        bool sequenceGiven = query.ContainsKey(SuiteSearchUrl.SequenceParameter);
        if (strict && sequenceGiven && !searchIdGiven)
        {
            input.Errors.Add((SuiteSearchUrl.SequenceParameter, "Send seq together with sid."));
        }
        else if (strict && searchIdGiven && !sequenceGiven)
        {
            input.Errors.Add((SuiteSearchUrl.SearchIdParameter, "Send sid together with seq."));
        }

        if (input.RelatedTo is not null && input.Query.Length > 0)
        {
            input.Errors.Add((RelatedToParameter, "Send relatedTo without q."));
        }

        (input.SearchId, input.Sequence) = searchId is not null && sequence is not null ? (searchId, sequence) : (null, null);
        return input;
    }

    /// <summary>
    /// The 400 errors: at most <see cref="MaxErrorKeys"/> keys. Reserved and declared keys come first; undeclared keys fill the remaining room, and
    /// the rest (and any longer than <see cref="MaxKeyLength"/>) are counted under <see cref="UnknownKey"/>. Messages never contain request values.
    /// </summary>
    /// <param name="known">Problems of reserved and declared keys, by key.</param>
    /// <param name="unknown">Undeclared keys, as sent.</param>
    /// <returns>The errors for the problem details.</returns>
    internal static Dictionary<string, string[]> Problems(List<(string Key, string Message)> known, List<string> unknown)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (key, message) in known)
        {
            if (errors.Count == MaxErrorKeys)
            {
                break;
            }

            errors[key] = errors.TryGetValue(key, out var earlier) ? [.. earlier, message] : [message];
        }

        var named = unknown.Where(key => key.Length <= MaxKeyLength).ToList();
        bool fits = errors.Count + unknown.Count <= MaxErrorKeys && named.Count == unknown.Count;
        int room = fits ? named.Count : Math.Max(0, MaxErrorKeys - errors.Count - 1);
        foreach (var key in named.Take(room))
        {
            errors[key] = ["This search has no such parameter."];
        }

        int counted = unknown.Count - Math.Min(room, named.Count);
        if (counted > 0 && errors.Count < MaxErrorKeys)
        {
            errors[UnknownKey] = [counted == 1 ? "1 more parameter is not part of this search." : $"{counted} more parameters are not part of this search."];
        }

        return errors;
    }

    /// <summary>One hit of the envelope: the library's position, result reference, pin and type around the projected data, never the raw stored fields.</summary>
    /// <param name="hit">The search hit.</param>
    /// <param name="position">1-based position across pages.</param>
    /// <param name="searchId">The recorded search ID, or null when untracked.</param>
    /// <param name="sequence">The recorded sequence, or null when untracked.</param>
    /// <param name="request">The request, for the path base and host of same-site links.</param>
    /// <param name="data">The hit's projected data.</param>
    /// <returns>The hit.</returns>
    private SearchEndpointHit Hit(SuiteSearchHit hit, int position, Guid? searchId, int? sequence, HttpRequest request, JsonElement data) =>
        new(hit.ItemGuid, position, Reference(hit, position, searchId, sequence, request), hit.PinnedByRuleId,
            SuiteHitFields.First(hit, BaseDocumentProperties.CONTENT_TYPE_NAME), data);

    /// <summary>
    /// The result reference (<c>sr</c>) of a hit: only for a tracked search, a hit with an item GUID, and a link that stays on the site. It follows
    /// the stored URL field, whichever projector runs, so a projector cannot attach it to a link that leaves the site.
    /// </summary>
    /// <param name="hit">The search hit.</param>
    /// <param name="position">1-based position across pages.</param>
    /// <param name="searchId">The recorded search ID, or null when untracked.</param>
    /// <param name="sequence">The recorded sequence, or null when untracked.</param>
    /// <param name="request">The request, for the path base and host of same-site links.</param>
    /// <returns>The reference, or null.</returns>
    private string? Reference(SuiteSearchHit hit, int position, Guid? searchId, int? sequence, HttpRequest request)
    {
        var (_, sameSite) = SuiteProjectionContext.SafeLink(SuiteHitFields.First(hit, options.UrlField), request);
        return searchId is { } id && sequence is { } recorded && sameSite && hit.ItemGuid is not null
            ? SuiteResultReference.Format(id, recorded, position)
            : null;
    }

    /// <summary>The envelope's filter entries.</summary>
    /// <param name="entries">The manifest entries.</param>
    /// <param name="bound">The bound search, for the values a custom filter took.</param>
    /// <returns>The entries, in declaration order.</returns>
    private static List<SearchEndpointFilter> Filters(IReadOnlyList<SuiteFilterManifestEntry> entries, SuiteBoundSearch bound) =>
        // A custom filter's bound value is its search contribution (Lucene queries), so the request values it took are sent instead.
        [.. entries.Select(entry => new SearchEndpointFilter(entry.Name, entry.Identifier, entry.Label, entry.Active, entry.Visible,
            entry.Value is SearchFilterContribution ? bound.State.GetValueOrDefault(entry.Name) : entry.Value, entry.Data, entry.Options))];

    /// <summary>The reserved parameters of one request and the problems found while reading them.</summary>
    private sealed class EndpointInput
    {
        /// <summary>Trimmed query text; empty when missing.</summary>
        public string Query { get; set; } = string.Empty;

        /// <summary>1-based page.</summary>
        public int Page { get; set; } = 1;

        /// <summary>The search ID to continue, set only together with <see cref="Sequence"/>.</summary>
        public Guid? SearchId { get; set; }

        /// <summary>The sequence to record, set only together with <see cref="SearchId"/>.</summary>
        public int? Sequence { get; set; }

        /// <summary>Whether the client marked the request as the visitor's submit.</summary>
        public bool IsSubmit { get; set; }

        /// <summary>The search whose Did you mean suggestion started this one.</summary>
        public Guid? DidYouMeanOf { get; set; }

        /// <summary>The ItemGuid of the item whose related items are searched, or null for a text search.</summary>
        public Guid? RelatedTo { get; set; }

        /// <summary>Whether <c>nl=off</c> asked to search the text as typed, without natural-language filters.</summary>
        public bool NaturalLanguageOff { get; set; }

        /// <summary>Problems of reserved and declared keys.</summary>
        public List<(string Key, string Message)> Errors { get; } = [];

        /// <summary>Keys that are neither reserved nor declared, as sent.</summary>
        public List<string> UnknownKeys { get; } = [];
    }

    /// <summary>The outcome of one run, for the endpoint's envelope or a page's model.</summary>
    /// <param name="Input">The parsed request and the problems found.</param>
    /// <param name="PageSize">Results per page.</param>
    /// <param name="Bound">The bound search.</param>
    private sealed record Run(EndpointInput Input, int PageSize, SuiteBoundSearch Bound)
    {
        /// <summary>Outcome of the run.</summary>
        public SuiteSearchPageStatus Status { get; init; }

        /// <summary>The search response when <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.</summary>
        public SuiteSearchResponse? Response { get; init; }

        /// <summary>One projected value per hit (null to leave the hit out) when <see cref="Status"/> is <see cref="SuiteSearchPageStatus.Ok"/>.</summary>
        public IReadOnlyList<object?>? Data { get; init; }

        /// <summary>The recorded search ID; null when untracked or the search did not run.</summary>
        public Guid? SearchId { get; init; }

        /// <summary>The recorded sequence; null when untracked or the search did not run.</summary>
        public int? Sequence { get; init; }

        /// <summary>Pages inside the result window; 0 when the search did not run.</summary>
        public int TotalPages { get; init; }
    }
}

/// <summary>The JSON body of a search endpoint response.</summary>
/// <param name="Status">ok, notSearched (no text and no filter) or unavailable (the search or a projector failed; the error was logged).</param>
/// <param name="Query">The trimmed query text.</param>
/// <param name="TotalHits">Matching documents.</param>
/// <param name="Page">1-based page.</param>
/// <param name="PageSize">Results per page.</param>
/// <param name="TotalPages">Pages inside the result window.</param>
/// <param name="HasPrevious">Whether a previous page exists.</param>
/// <param name="HasNext">Whether a next page exists.</param>
/// <param name="DidYouMean">The suggested correction, or null.</param>
/// <param name="SearchId">The recorded search ID; null when untracked.</param>
/// <param name="Sequence">The recorded sequence; null when untracked.</param>
/// <param name="Filters">The declared filters.</param>
/// <param name="Hits">The hits on this page.</param>
/// <param name="Rules">What synonyms, stopwords and rules did to the search; null when it did not run or failed.</param>
internal sealed record SearchEndpointResponse(string Status, string Query, int TotalHits, int Page, int PageSize, int TotalPages, bool HasPrevious, bool HasNext,
    SearchEndpointDidYouMean? DidYouMean, Guid? SearchId, int? Sequence, IReadOnlyList<SearchEndpointFilter> Filters, IReadOnlyList<SearchEndpointHit> Hits,
    SearchEndpointRules? Rules)
{
    /// <summary>The filters read from the visitor's sentence and the words searched instead; left out of the JSON when the search ran as typed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SuiteInterpretation? Interpretation { get; init; }
}

/// <summary>The rule output of a search, derived from the visitor's own text and the fired rules.</summary>
/// <param name="Synonyms">Words synonyms added to the search, each once (case-insensitive).</param>
/// <param name="Stopwords">Words removed from the search as stopwords, each once (case-insensitive).</param>
/// <param name="Data">The fired rules' custom data in run order; empty unless <see cref="SuiteSearchEndpointOptions.IncludeRuleData"/> is set.</param>
internal sealed record SearchEndpointRules(IReadOnlyList<string> Synonyms, IReadOnlyList<string> Stopwords, IReadOnlyList<SuiteRuleUserData> Data)
{
    /// <summary>The rule output of a search that ran, as both the endpoint and the page model carry it.</summary>
    /// <param name="response">The search's response.</param>
    /// <param name="includeData">Whether to keep the fired rules' custom data; false leaves <see cref="Data"/> empty.</param>
    /// <returns>The distinct synonym replacements and removed stopwords (case-insensitive), and the rules' data when asked for.</returns>
    internal static SearchEndpointRules From(SuiteSearchResponse response, bool includeData) => new(
        [.. response.AppliedSynonyms.Select(synonym => synonym.Replacement).Distinct(StringComparer.OrdinalIgnoreCase)],
        [.. response.RemovedStopwords.Distinct(StringComparer.OrdinalIgnoreCase)],
        includeData ? response.UserData : []);
}

/// <summary>A Did you mean suggestion.</summary>
/// <param name="Text">The corrected query text.</param>
/// <param name="Query">The query string ("?q=…") of a new search for it, marked with dym when the search was tracked.</param>
internal sealed record SearchEndpointDidYouMean(string Text, string Query);

/// <summary>A declared filter in the response.</summary>
/// <param name="Name">The filter's query-string key.</param>
/// <param name="Identifier">The filter type's registered identifier.</param>
/// <param name="Label">The declared heading, else the filter name; plain text.</param>
/// <param name="Active">Whether its condition holds.</param>
/// <param name="Visible">Whether to show it.</param>
/// <param name="Value">The bound value (a custom filter's request values), or null.</param>
/// <param name="Data">The filter type's static data, or null.</param>
/// <param name="Options">The choices to offer, from the filter type, or null (inactive filters, types without options, and responses without results).</param>
internal sealed record SearchEndpointFilter(string Name, string Identifier, string Label, bool Active, bool Visible, object? Value, object? Data, IReadOnlyList<SuiteFilterOption>? Options);

/// <summary>A hit in the response.</summary>
/// <param name="ItemGuid">The item GUID, or null.</param>
/// <param name="Position">1-based position across pages.</param>
/// <param name="Sr">The result reference for links that convert, or null when untracked or the link leaves the site.</param>
/// <param name="PinnedBy">The rule that pinned the hit, or null.</param>
/// <param name="Type">The content type name, or null.</param>
/// <param name="Data">The hit's projected data: by default its title, URL and summary.</param>
internal sealed record SearchEndpointHit(Guid? ItemGuid, int Position, string? Sr, int? PinnedBy, string? Type, JsonElement Data);

/// <summary>The default projection of a hit.</summary>
/// <param name="Title">The title field, or null.</param>
/// <param name="Url">A site path or http(s) URL; null when missing or unsafe.</param>
/// <param name="Summary">The summary field, or null.</param>
internal sealed record SearchEndpointHitData(string? Title, string? Url, string? Summary);
