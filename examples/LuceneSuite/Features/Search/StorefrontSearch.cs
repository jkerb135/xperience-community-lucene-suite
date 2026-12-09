using LuceneSuiteExample.Search;

using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Events;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace LuceneSuiteExample.Features.Search;

/// <summary>One search hit as the storefront shows it, read from the hit's stored index fields.</summary>
/// <param name="Title">Product name or article title.</param>
/// <param name="Url">Link to the page; carries the click-tracking reference when <paramref name="Tracked"/>.</param>
/// <param name="Type">"Product" or "Journal": chooses the view.</param>
/// <param name="Summary">Short summary.</param>
/// <param name="Image">Image URL; null when the item has none.</param>
/// <param name="Price">Formatted price; null for articles.</param>
/// <param name="Category">Product category; null for articles.</param>
/// <param name="Position">1-based rank across all pages.</param>
/// <param name="ItemGuid">Indexed item, for click beacons; null when unknown.</param>
/// <param name="Tracked">Whether clicks on this hit are recorded.</param>
public sealed record HitView(string Title, string Url, string Type, string Summary, string? Image, string? Price, string? Category,
    int Position = 0, Guid? ItemGuid = null, bool Tracked = false)
{
    /// <summary>Whether this hit is a product (otherwise a journal page).</summary>
    public bool IsProduct => Type == HeartwoodIndexingStrategy.ProductType;

    /// <summary>Maps a hit; null when it has no title or URL.</summary>
    /// <param name="hit">The search hit.</param>
    /// <param name="url">Resolves Kentico's "~/" paths against PathBase.</param>
    /// <param name="position">1-based rank, 0 for autocomplete hits.</param>
    /// <param name="tracking">Search id and sequence when clicks are recorded; null otherwise.</param>
    public static HitView? From(SuiteSearchHit hit, IUrlHelper url, int position = 0, (Guid SearchId, int Sequence)? tracking = null)
    {
        string? Field(string name) => hit.Fields.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;

        string? path = Field("Url");
        string? title = Field(HeartwoodIndexingStrategy.TitleField);
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(title))
        {
            return null;
        }

        string href = url.Content(path);
        bool tracked = tracking is not null && hit.ItemGuid is not null;
        if (tracked)
        {
            // The same reference the Suite's results view adds, so the landing page can attribute the click.
            href = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(href, SuiteResultReference.QueryParameter,
                SuiteResultReference.Format(tracking!.Value.SearchId, tracking.Value.Sequence, position));
        }

        return new HitView(title, href, Field(HeartwoodIndexingStrategy.TypeField) ?? HeartwoodIndexingStrategy.ArticleType,
            Field(HeartwoodIndexingStrategy.SummaryField) ?? string.Empty, Field(HeartwoodIndexingStrategy.ImageField) is { } image ? url.Content(image) : null,
            Field(HeartwoodIndexingStrategy.PriceField), Field(HeartwoodIndexingStrategy.CategoryFacet), position, hit.ItemGuid, tracked);
    }
}

/// <summary>A facet value as a toggle link.</summary>
/// <param name="Label">Value shown.</param>
/// <param name="Count">Matching hits; 0 for a selected value the response no longer returns.</param>
/// <param name="Selected">Whether the filter is applied.</param>
/// <param name="Query">Query string that toggles it, starting with "?".</param>
public sealed record FacetOptionView(string Label, int Count, bool Selected, string Query);

/// <summary>A facet dimension with its values.</summary>
/// <param name="Dimension">Index facet dimension.</param>
/// <param name="Label">Heading shown.</param>
/// <param name="Options">Values in response order, then selected values without hits.</param>
public sealed record FacetGroupView(string Dimension, string Label, IReadOnlyList<FacetOptionView> Options);

/// <summary>A page link of the results.</summary>
/// <param name="Page">1-based page number.</param>
/// <param name="Query">Query string of that page, starting with "?".</param>
/// <param name="Current">Whether it is the page shown.</param>
public sealed record PageLinkView(int Page, string Query, bool Current);

/// <summary>Everything a search interface renders, built once per request from the Suite's page search.</summary>
/// <param name="Status">Searched, not searched, invalid or unavailable.</param>
/// <param name="Query">What was searched.</param>
/// <param name="TotalHits">Total matches.</param>
/// <param name="DidYouMean">Suggested query, or null.</param>
/// <param name="DidYouMeanQuery">Query string that searches the suggestion, or null.</param>
/// <param name="Hits">Hits of this page.</param>
/// <param name="Facets">Facet groups.</param>
/// <param name="Pages">Page links around the current page.</param>
/// <param name="SearchId">Search id for click beacons; null when nothing was searched.</param>
/// <param name="Sequence">Sequence of this search within the visit.</param>
/// <param name="EventsUrl">Click beacon endpoint; null in preview or when events are not mapped.</param>
public sealed record StorefrontSearchModel(SuitePageSearchStatus Status, string Query, long TotalHits, string? DidYouMean, string? DidYouMeanQuery,
    IReadOnlyList<HitView> Hits, IReadOnlyList<FacetGroupView> Facets, IReadOnlyList<PageLinkView> Pages, Guid? SearchId, int Sequence, string? EventsUrl);

/// <summary>Builds <see cref="StorefrontSearchModel"/> for the MVC, htmx and JavaScript interfaces from the Suite's URL-driven page search.</summary>
/// <param name="search">The Suite's per-request page search (URL state, analytics, Did you mean).</param>
public sealed class StorefrontSearch(SuitePageSearch search)
{
    /// <summary>Deepest hit the Suite returns; page links stop there.</summary>
    private const int MaxResultWindow = 1000;

    /// <summary>Facet headings for the index's dimensions.</summary>
    private static readonly Dictionary<string, string> Labels = new()
    {
        [HeartwoodIndexingStrategy.TypeField] = "Section",
        [HeartwoodIndexingStrategy.PriceRangeFacet] = "Price"
    };

    /// <summary>Runs (or reuses) the request's search and maps it; never throws for bad URL values or search failures.</summary>
    /// <param name="context">The request; its query string holds the search state.</param>
    /// <param name="url">Resolves hit URLs.</param>
    public StorefrontSearchModel Build(HttpContext context, IUrlHelper url)
    {
        var result = search.For(context, HeartwoodIndexingStrategy.IndexName);
        var response = result.Response;
        var state = result.Url;
        Guid? searchId = response?.SearchId;
        (Guid, int)? tracking = response is not null && !result.IsPreview ? (response.SearchId, result.Sequence) : null;
        int first = ((state.Page - 1) * result.PageSize) + 1;

        var hits = (response?.Hits ?? []).Select((hit, i) => HitView.From(hit, url, first + i, tracking)).OfType<HitView>().ToList();

        FacetOptionView Option(string dimension, string label, int count) =>
            new(label, count, state.IsSelected(dimension, label), state.ToggleFacetLink(dimension, label, searchId, result.NextSequence));
        var facets = (response?.Facets ?? [])
            .Select(facet => new FacetGroupView(facet.Dimension, Labels.GetValueOrDefault(facet.Dimension, facet.Dimension),
                [.. facet.Values.Select(v => Option(facet.Dimension, v.Label, v.Count)),
                 .. Selected(state, facet.Dimension).Where(v => facet.Values.All(f => f.Label != v)).Select(v => Option(facet.Dimension, v, 0))]))
            .ToList();

        // Filters the response did not return stay listed so they can be removed.
        facets.AddRange(state.Facets.Where(f => facets.TrueForAll(g => g.Dimension != f.Key))
            .Select(f => new FacetGroupView(f.Key, Labels.GetValueOrDefault(f.Key, f.Key), [.. f.Value.Select(v => Option(f.Key, v, 0))])));

        int totalPages = response is null ? 0 : (int)Math.Ceiling(Math.Min(response.TotalHits, MaxResultWindow) / (double)result.PageSize);
        var pages = Enumerable.Range(1, totalPages)
            .Where(p => Math.Abs(p - state.Page) <= 2)
            .Select(p => new PageLinkView(p, state.PageLink(p, searchId, result.NextSequence), p == state.Page))
            .ToList();

        string? didYouMean = response?.DidYouMean?.Text;
        return new StorefrontSearchModel(result.Status, state.Query, response?.TotalHits ?? 0, didYouMean,
            didYouMean is null ? null : QueryString.Create(SuiteSearchUrl.QueryParameter, didYouMean).Value,
            hits, facets, pages, searchId, result.Sequence, result.IsPreview ? null : search.EventsUrl(context));
    }

    /// <summary>Values of <paramref name="dimension"/> selected in the URL.</summary>
    private static IEnumerable<string> Selected(SuiteSearchUrl url, string dimension) =>
        url.Facets.TryGetValue(dimension, out var values) ? values : [];
}

/// <summary>Registers the storefront search.</summary>
public static class StorefrontSearchRegistration
{
    /// <summary>Adds <see cref="StorefrontSearch"/> as a scoped service.</summary>
    public static IServiceCollection AddStorefrontSearch(this IServiceCollection services) => services.AddScoped<StorefrontSearch>();
}
