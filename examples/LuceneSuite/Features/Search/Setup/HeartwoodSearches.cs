using System.Globalization;

using Heartwood.Indexing;
using Heartwood.Models;
using Heartwood.Resources;

using Microsoft.Extensions.Localization;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Filters.SearchFilterCondition;

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// The registered-filter searches of the store: shop category pages, the journal, and the filter search over both.
/// Each definition is created once; the binder validates it on first use.
/// </summary>
public static class HeartwoodSearches
{
    /// <summary>Filter name of the page's own category on shop category pages.</summary>
    public const string CategoryFilter = "category";

    /// <summary>
    /// Path of the store's JSON search endpoint. The wishlist view uses this constant rather than a link built from an endpoint name: the
    /// Management API maps its endpoint names more than once in this host, so any lookup by name throws.
    /// </summary>
    public const string StoreApiPath = "/api/store";

    /// <summary>Path of the JavaScript search page's endpoint: the declared store search, tracked as "Store".</summary>
    public const string SearchApiPath = "/api/search";

    /// <summary>Path of the header's type-ahead endpoint, which the header search script reads from the layout.</summary>
    public const string HeaderApiPath = "/api/autocomplete";

    /// <summary>Path of the header's type-ahead endpoint on British English pages, over the British store search.</summary>
    public const string BritishHeaderApiPath = "/api/autocomplete/en-gb";

    /// <summary>Path of the sections page's main search: products only, over the <see cref="Shop"/> filters, tracked as "Shop sections".</summary>
    public const string ShopApiPath = "/api/search/shop";

    /// <summary>
    /// Path of the sections page's journal section: articles only, over the <see cref="Journal"/> filters. Tracked like any endpoint, so the
    /// section's requests show that a root following the main search is never recorded.
    /// </summary>
    public const string JournalApiPath = "/api/search/journal";

    /// <summary>Filter name of the SKU filter; the wishlist page asks the store endpoint for one value per saved product.</summary>
    public const string SkuFilter = "sku";

    /// <summary>How far back "New arrivals" reaches, in days.</summary>
    public const int NewArrivalDays = 90;

    /// <summary>Label of relevance order in every sort filter of the store.</summary>
    private const string BestMatch = "Best match";

    /// <summary>Category pages: the page's category, brand, price, stock, new arrivals, sort, and a project filter for turning tools and blanks.</summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> Shop = ShopOver(HeartwoodIndexingStrategy.IndexName);

    /// <summary>The category pages' search over the British English pages' index, with prices in pounds: the same filters as <see cref="Shop"/>.</summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> ShopBritish = ShopOver(HeartwoodMarket.BritishIndexName);

    /// <summary>The category pages' search for a page language: a search always runs on its definition's index, so each market has its own definition.</summary>
    /// <param name="languageName">The page's language code name.</param>
    /// <returns><see cref="ShopBritish"/> on British English pages, <see cref="Shop"/> on every other.</returns>
    public static SuiteSearchDefinition<HeartwoodDocument> ShopFor(string? languageName) =>
        HeartwoodMarket.For(languageName) == HeartwoodMarket.UnitedKingdom ? ShopBritish : Shop;

    /// <summary>The category pages' filters over one market's index.</summary>
    /// <param name="indexName">The market's index.</param>
    /// <returns>The definition.</returns>
    private static SuiteSearchDefinition<HeartwoodDocument> ShopOver(string indexName) => SuiteSearchDefinition<HeartwoodDocument>.Create(indexName, b => b
        .Filter<FacetFilter>(CategoryFilter, d => d.Category)
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price, new RangeFilterProperties { Min = 0, Max = 5000 })
        .Filter<BooleanFilter>("in-stock", d => d.InStock)
        .Filter<CustomFilter>("new", new CustomFilterProperties { Apply = NewArrivals })
        .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
            .Option("price", nameof(HeartwoodDocument.Price), label: "Price: low to high")
            .Option("price-desc", nameof(HeartwoodDocument.Price), descending: true, label: "Price: high to low"))
        // Project types (bowls, pens…) only help where products are made for a project.
        .AppliesWhen(AnyOf(CategoryFilter, "Turning Tools", "Turning Blanks"), tools => tools
            .Filter<FacetFilter>("project", d => d.Projects))
        .Label(CategoryFilter, "Category")
        .Label("brand", "Brand")
        .Label("price", "Price")
        .Label("in-stock", "Availability")
        .Label("new", "New arrivals")
        .Label("sort", "Sort")
        .Label("project", "Project"));

    /// <summary>
    /// The journal: publication date range, year, project and newest/oldest sort; the page limits it to articles on its base request. The project
    /// facet applies to the types with the Listing card schema, which are every type in the index, so it shows wherever there are results.
    /// </summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> Journal = JournalOver(HeartwoodIndexingStrategy.IndexName);

    /// <summary>The journal's search over the British English pages' index: the same filters as <see cref="Journal"/>.</summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> JournalBritish = JournalOver(HeartwoodMarket.BritishIndexName);

    /// <summary>The journal's search for a page language.</summary>
    /// <param name="languageName">The page's language code name.</param>
    /// <returns><see cref="JournalBritish"/> on British English pages, <see cref="Journal"/> on every other.</returns>
    public static SuiteSearchDefinition<HeartwoodDocument> JournalFor(string? languageName) =>
        HeartwoodMarket.For(languageName) == HeartwoodMarket.UnitedKingdom ? JournalBritish : Journal;

    /// <summary>The journal's filters over one market's index.</summary>
    /// <param name="indexName">The market's index.</param>
    /// <returns>The definition.</returns>
    private static SuiteSearchDefinition<HeartwoodDocument> JournalOver(string indexName) => SuiteSearchDefinition<HeartwoodDocument>.Create(indexName, b => b
        .Filter<RangeFilter>("published", d => d.Published)
        .Filter<YearFilter>("year", d => d.Published)
        .ForSchema(IListingCard.REUSABLE_FIELD_SCHEMA_NAME, cards => cards
            .Filter<FacetFilter>("project", d => d.Projects))
        .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
            .Option("newest", nameof(HeartwoodDocument.Published), descending: true, label: "Newest first")
            .Option("oldest", nameof(HeartwoodDocument.Published), label: "Oldest first"))
        .Label("published", "Published")
        .Label("year", "Year")
        .Label("project", "Project")
        .Label("sort", "Sort"));

    /// <summary>
    /// The filter search over products and articles, and the store endpoints behind the wishlist, the header and the JavaScript search page:
    /// product-only and article-only filters in content type groups, and a price sort.
    /// </summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> Store = StoreOver(HeartwoodIndexingStrategy.IndexName);

    /// <summary>The store search over the British English pages' index, with prices in pounds: the same filters as <see cref="Store"/>.</summary>
    public static readonly SuiteSearchDefinition<HeartwoodDocument> StoreBritish = StoreOver(HeartwoodMarket.BritishIndexName);

    /// <summary>The header's type-ahead endpoint for a page language: the British one on British English pages, the store's on every other.</summary>
    /// <param name="languageName">The page's language code name.</param>
    /// <returns>The endpoint's path.</returns>
    public static string HeaderApiPathFor(string? languageName) =>
        HeartwoodMarket.For(languageName) == HeartwoodMarket.UnitedKingdom ? BritishHeaderApiPath : HeaderApiPath;

    /// <summary>The store search's filters over one market's index.</summary>
    /// <param name="indexName">The market's index.</param>
    /// <returns>The definition.</returns>
    private static SuiteSearchDefinition<HeartwoodDocument> StoreOver(string indexName) => SuiteSearchDefinition<HeartwoodDocument>.Create(indexName, b => b
        .Filter<FacetFilter>("section", d => d.Type)
        .ForContentTypes([ProductPage.CONTENT_TYPE_NAME], products => products
            .Filter<RangeFilter>("price", d => d.Price, new RangeFilterProperties { Min = 0, Max = 5000 })
            .Filter<FacetFilter>("brand", d => d.Brand)
            .Filter<TermFilter>(SkuFilter, d => d.Sku))
        .ForContentTypes([ArticlePage.CONTENT_TYPE_NAME], articles => articles
            .Filter<YearFilter>("year", d => d.Published))
        .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
            .Option("price", nameof(HeartwoodDocument.Price), label: "Price: low to high")
            .Option("price-desc", nameof(HeartwoodDocument.Price), descending: true, label: "Price: high to low"))
        .Label("section", "Section")
        .Label("price", "Price")
        .Label("brand", "Brand")
        .Label(SkuFilter, "Wishlist")
        .Label("year", "Year")
        .Label("sort", "Sort"));

    /// <summary>
    /// Choices the panel offers as links, by filter name: (label, request value). They take the place of the filter's own options, so the
    /// stock filter reads "In stock only" rather than its heading. Each label is the store's resource string whose key is the English text, in
    /// the current UI culture, with prices in the current culture's format and the market's currency and buckets; the English text as written
    /// when the resource has none. The request values are the same in every language.
    /// </summary>
    /// <param name="localizer">The store's strings.</param>
    /// <param name="market">The market whose prices the search holds; null for the United States.</param>
    /// <returns>The choices of each filter that has them, keyed case-insensitively.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<(string Label, string Value)>> Presets(IStringLocalizer<HeartwoodSearchStrings> localizer, HeartwoodMarket? market = null)
    {
        market ??= HeartwoodMarket.UnitedStates;
        string Price(decimal price) => HeartwoodFormat.FormatPrice(price, CultureInfo.CurrentCulture, market.Symbol);
        int[] bounds = market.Buckets;
        return new Dictionary<string, IReadOnlyList<(string Label, string Value)>>(StringComparer.OrdinalIgnoreCase)
        {
            ["price"] =
            [
                (localizer["Under {0}", Price(bounds[0])].Value, $"..{bounds[0]}"),
                .. bounds.Zip(bounds.Skip(1), (low, high) => (localizer["{0} – {1}", Price(low), Price(high)].Value, $"{low}..{high}")),
                (localizer["{0} and up", Price(bounds[^1])].Value, $"{bounds[^1]}.."),
            ],
            ["published"] = [(localizer["Summer 2026"].Value, "2026-06-01..2026-08-31"), (localizer["Autumn 2026"].Value, "2026-09-01..2026-11-30")],
            ["year"] = [("2026", "2026"), ("2025", "2025")],
            ["in-stock"] = [(localizer["In stock only"].Value, "true")],
            ["new"] = [(localizer["Added in the last {0} days", NewArrivalDays].Value, "1")],
        };
    }

    /// <summary>
    /// The "New arrivals" filter: for the value <c>1</c>, products added on or after the UTC day <see cref="NewArrivalDays"/> days ago.
    /// A range filter takes fixed bounds from the URL; this cutoff moves with today's date, so it is computed here on every search.
    /// </summary>
    /// <param name="context">The filter's raw URL values and the application's clock.</param>
    /// <returns>The range on <see cref="HeartwoodDocument.AddedOn"/>, or null (no filter) for any other value.</returns>
    private static SearchFilterContribution? NewArrivals(CustomFilterContext context)
    {
        if (context.Values is not ["1"])
        {
            return null;
        }

        long cutoff = context.TimeProvider.GetUtcNow().UtcDateTime.Date.AddDays(-NewArrivalDays).Ticks;
        return new SearchFilterContribution { Filters = [SuiteFilter.LongRange(nameof(HeartwoodDocument.AddedOn), cutoff, null)] };
    }
}
