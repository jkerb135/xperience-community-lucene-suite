using Kentico.Xperience.Lucene.Core;

using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets;

/// <summary>Settings of one search endpoint mapped with <see cref="SuiteSearchEndpoints.MapLuceneSuiteSearch{TDocument}"/>; they apply to that endpoint only.</summary>
public sealed class SuiteSearchEndpointOptions
{
    /// <summary>Results per page (1–100); null uses <see cref="SuiteWidgetsOptions.PageSize"/>.</summary>
    public int? PageSize { get; set; }

    /// <summary>
    /// Whether searches are recorded in Search reports and responses carry a search ID, sequence and result references. Default true. Turn it off
    /// for requests that are not visitor searches, such as listing saved items.
    /// </summary>
    public bool Track { get; set; } = true;

    /// <summary>Whether the endpoint searches when the request has no text and no filter (browse all); null uses <see cref="SuiteWidgetsOptions.SearchOnEmptyQuery"/>.</summary>
    public bool? SearchOnEmptyQuery { get; set; }

    /// <summary>Whether the current contact's contact groups are sent as search contexts for rules; null uses <see cref="SuiteWidgetsOptions.ContactGroupContexts"/>.</summary>
    public bool? ContactGroupContexts { get; set; }

    /// <summary>Stored field read for each hit's <c>title</c> by the default projection. Default <c>Title</c>, as on the results component.</summary>
    public string TitleField { get; set; } = SuiteHitFields.DefaultTitleField;

    /// <summary>
    /// Stored field read for each hit's <c>url</c> by the default projection. Default <c>Url</c>, the field Kentico stores page URLs in. Result
    /// references (<c>sr</c>) are always built from this field, whichever projector runs.
    /// </summary>
    public string UrlField { get; set; } = BaseDocumentProperties.URL;

    /// <summary>Stored field read for each hit's <c>summary</c> by the default projection; null (the default) sends no summary.</summary>
    public string? SummaryField { get; set; }

    /// <summary>
    /// Whether responses list the custom data of the fired rules under <c>rules.data</c>. Default false, which sends an empty list. Rule custom data
    /// is authored by marketers in the admin and may hold notes never meant for visitors: turning this on sends every fired rule's custom data to
    /// any browser or client that can call the endpoint.
    /// </summary>
    public bool IncludeRuleData { get; set; }

    /// <summary>The search service type set by <see cref="UseSearch{TService}"/>; null for the site-wide service.</summary>
    internal Type? SearchServiceType { get; private set; }

    /// <summary>The projector set by <see cref="UseProjector{TProjector}"/>; null to resolve projectors by content type and index.</summary>
    internal Type? ProjectorType { get; private set; }

    /// <summary>Whether <see cref="UseTypeAhead"/> was called.</summary>
    private bool typeAhead;

    /// <summary>The field given to <see cref="UseTypeAhead"/>; null uses <see cref="TitleField"/>.</summary>
    private string? typeAheadField;

    /// <summary>The field the last typed word matches as a prefix, or null when the endpoint is not a type-ahead endpoint.</summary>
    internal string? TypeAheadField => typeAhead ? typeAheadField ?? TitleField : null;

    /// <summary>The show-only restriction set by <see cref="ShowOnly"/>, one row per call.</summary>
    internal List<SuiteShowOnlyRow> ShowOnlyRows { get; } = [];

    /// <summary>
    /// Shows only documents whose <paramref name="field"/> holds one of <paramref name="values"/>, on every request of this search: pages, widgets,
    /// the endpoint and its type-ahead. Pins, the total, filter counts and Did you mean respect it, and an <c>OnSearching</c> hook cannot remove
    /// it. Visitors never see it: it is not a filter, so it stays out of the filters, links, the JSON envelope, the query string and the recorded
    /// filter count. Each call adds one field; a result must match every field. Query suggestions stay per index and are not restricted.
    /// </summary>
    /// <param name="field">
    /// A Keyword string field of the document type, or <c>ContentTypeName</c>. Mapping or declaring the search rejects any other field, a field
    /// given twice, and more than 5 fields.
    /// </param>
    /// <param name="values">1 to 20 values, each 1 to 256 characters, matched exactly and case-sensitively; any one matches.</param>
    /// <returns>These options.</returns>
    public SuiteSearchEndpointOptions ShowOnly(string field, params string[] values)
    {
        ShowOnlyRows.Add(new SuiteShowOnlyRow(field, [.. values ?? []]));
        return this;
    }

    /// <summary>
    /// Makes this a type-ahead endpoint: the last typed word also matches <paramref name="field"/> as a prefix, analyzed with the index's
    /// analyzer, when it analyzes to at least 2 characters; filters, rules, pins, hides and projectors apply as on a search endpoint. A request is
    /// recorded only as a step of a search the browser is tracking (it carries <c>sid</c> and <c>seq</c>), never as a submit; without them
    /// nothing is recorded and the response carries no search ID.
    /// </summary>
    /// <param name="field">The indexed text field to match prefixes in; null uses <see cref="TitleField"/>. Mapping the endpoint rejects a blank
    /// name and a field the document type declares as a number, date, boolean or other non-text field.</param>
    /// <returns>These options.</returns>
    public SuiteSearchEndpointOptions UseTypeAhead(string? field = null)
    {
        (typeAhead, typeAheadField) = (true, field);
        return this;
    }

    /// <summary>
    /// Projects every hit of this endpoint with <typeparamref name="TProjector"/>, instead of the projectors registered for content types or the
    /// index. The projector is resolved from the request's services, or created from them when it is not registered. Its document type must be
    /// the endpoint's; mapping the endpoint checks that.
    /// </summary>
    /// <typeparam name="TProjector">A <see cref="SuiteHitProjector{TDocument, THit}"/>.</typeparam>
    /// <returns>These options.</returns>
    /// <exception cref="ArgumentException">When <typeparamref name="TProjector"/> is abstract or not a <see cref="SuiteHitProjector{TDocument, THit}"/>.</exception>
    public SuiteSearchEndpointOptions UseProjector<TProjector>()
        where TProjector : class
    {
        _ = SuiteProjectorRegistration.DocumentType(typeof(TProjector));
        ProjectorType = typeof(TProjector);
        return this;
    }

    /// <summary>
    /// Runs this endpoint's searches through <typeparamref name="TService"/> instead of the site-wide search service, so its hooks apply to this
    /// endpoint only. The endpoint creates one instance when it is mapped, from the application's services (its constructor takes
    /// <see cref="SuiteSearchServiceDependencies"/> like any subclass); it does not need to be registered. Its searches are still recorded.
    /// </summary>
    /// <typeparam name="TService">A subclass of <see cref="SuiteSearchService"/>.</typeparam>
    /// <returns>These options.</returns>
    public SuiteSearchEndpointOptions UseSearch<TService>()
        where TService : SuiteSearchService
    {
        SearchServiceType = typeof(TService);
        return this;
    }

    /// <summary>The default projection of a hit: the configured title and summary fields and a safe link from the URL field.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="request">The request, for the path base and host.</param>
    /// <returns>The title, URL and summary; each null when the hit has no value (the URL also when it is unsafe).</returns>
    internal SearchEndpointHitData DefaultData(SuiteSearchHit hit, HttpRequest request) => new(
        SuiteHitFields.First(hit, TitleField),
        SuiteProjectionContext.SafeLink(SuiteHitFields.First(hit, UrlField), request).Href,
        SummaryField is null ? null : SuiteHitFields.First(hit, SummaryField));

    /// <summary>Checks the settings when the endpoint is mapped or the search is declared.</summary>
    /// <param name="pattern">The route pattern or declared name, for the message.</param>
    /// <param name="catalog">The catalog of the search's document type, for the show-only fields.</param>
    /// <exception cref="InvalidOperationException">When a setting is out of range, a field name is blank or a show-only field or value is not allowed; lists every problem.</exception>
    internal void Validate(string pattern, SuiteDocumentCatalog catalog)
    {
        var errors = new List<string>();
        if (PageSize is < 1 or > SearchExecutor.MaxPageSize)
        {
            errors.Add($"PageSize must be between 1 and {SearchExecutor.MaxPageSize}.");
        }

        if (string.IsNullOrWhiteSpace(TitleField))
        {
            errors.Add("TitleField must not be blank.");
        }

        if (string.IsNullOrWhiteSpace(UrlField))
        {
            errors.Add("UrlField must not be blank.");
        }

        if (SummaryField is not null && string.IsNullOrWhiteSpace(SummaryField))
        {
            errors.Add("SummaryField must be null or a field name.");
        }

        if (typeAhead && string.IsNullOrWhiteSpace(TypeAheadField))
        {
            errors.Add("The UseTypeAhead field must not be blank.");
        }

        errors.AddRange(SuiteShowOnly.Problems(catalog, ShowOnlyRows).Select(problem => problem.Message));

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Lucene Suite search endpoint {pattern} has invalid settings:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }
    }
}
