---
title: How the pieces fit
parent: Developers
nav_order: 15
---

# How the pieces fit

A search built on the Suite passes through these layers, each one building on the layer before it:

1. [Typed document](#typed-document): the fields one index document holds.
2. [Writer](#writer): the indexing strategy that turns content items into those documents.
3. [Registered filters](#registered-filters): the filters and sort a search offers, named on the document's properties.
4. [Declared search](#declared-search): that definition registered once by name, with its settings.
5. [Endpoint and projectors](#endpoint-and-projectors): the search as JSON, with each hit shaped for the browser.
6. [Server components](#server-components): the search rendered on the server by tag helpers, Page Builder widgets or the HTML helper.
7. [JavaScript core and plugins](#javascript-core-and-plugins): the search run in the browser against an endpoint.

Heartwood, the [example store](example-store), has each layer; its files are under `examples/LuceneSuite/`. A [search created in the admin](#searches-created-in-the-admin) is the no-code branch: a marketer sets up in the admin what layers 3 and 4 do in code.

## Typed document

A document class names the fields of one index document once. The writer writes it, search hits bind back to it, filters name its properties, and the admin's search editor reads its fields from it.

`Indexing/HeartwoodDocument.cs`, reduced to five of its fourteen properties and without its comments:

```csharp
using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Indexing;

public sealed class HeartwoodDocument : SuiteDocument
{
    [SuiteTextField(Display = true, Semantic = true)]
    public string? Title { get; init; }

    [SuiteStoredField(Display = true)]
    public string? Summary { get; init; }

    public decimal? Price { get; init; }

    [SuiteKeywordField(Facet = true)]
    public string? Brand { get; init; }

    [SuiteKeywordField(Facet = true)]
    public string[] Category { get; init; } = [];
}
```

Field kinds, attributes and what each one indexes: [Typed documents › Declare a document class](typed-documents#declare-a-document-class).

## Writer

The writer is your Kentico Lucene indexing strategy. It maps each content item to a document instance and hands it to a `SuiteDocumentWriter<TDocument>`, which writes the Lucene fields and facets the class declares.

`Indexing/HeartwoodIndexingStrategy.cs`, reduced: the product page branch, the reindexing of pages when a linked product changes, and the mapping helpers are left out:

```csharp
public sealed class HeartwoodIndexingStrategy(
    IContentRetriever contentRetriever,
    IContentQueryExecutor executor,
    ITaxonomyRetriever taxonomy,
    SuiteDocumentEmbeddings embeddings) : DefaultLuceneIndexingStrategy
{
    private readonly SuiteDocumentWriter<HeartwoodDocument> writer = new() { IncludeContentTypeFacet = true, Embeddings = embeddings };

    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    public override async Task<Document?> MapToLuceneDocumentOrNull(
        IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventWebPageItemModel page)
        {
            return null;
        }

        return page.ContentTypeName switch
        {
            ArticlePage.CONTENT_TYPE_NAME => await GetPage<ArticlePage>(page, cancellationToken) is { } article
                ? await writer.WriteAsync(await MapArticle(article, page.LanguageName, cancellationToken), item, context, cancellationToken)
                : null,
            _ => null
        };
    }
}
```

The strategy is registered with Kentico Lucene as usual, in `Features/Search/Setup/HeartwoodSearchRegistration.cs`:

```csharp
services.AddKenticoLucene(builder => builder
        .RegisterStrategy<HeartwoodIndexingStrategy>(HeartwoodIndexingStrategy.StrategyName)
        .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
    configuration);
```

The writer's options and the errors it raises: [Typed documents › Write documents in your indexing strategy](typed-documents#write-documents-in-your-indexing-strategy). The embeddings of the `Semantic` fields, written when the site registers an embedding generator, for documents a visitor who is not signed in may see: [Semantic search](semantic-search).

## Registered filters

A search definition declares, on the document's properties, the filters and sort visitors can use. The same definition serves the server pages, the endpoints and your own code.

`Features/Search/Setup/HeartwoodSearches.cs`, the `Store` definition:

```csharp
public static readonly SuiteSearchDefinition<HeartwoodDocument> Store = SuiteSearchDefinition<HeartwoodDocument>.Create(HeartwoodIndexingStrategy.IndexName, b => b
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
```

`SkuFilter` and `BestMatch` are constants of the same class, and `YearFilter` is Heartwood's own filter type, in `Features/Search/Setup/YearFilter.cs` ([Registered filters › Write your own filter type](registered-filters#write-your-own-filter-type)).

The declaration rules, labels, content type groups and the shipped filter types: [Registered filters › Declare a search](registered-filters#declare-a-search).

## Declared search

Declaring the definition under a name makes it one search for the whole site: every endpoint, server component and widget that names it runs the same search.

`Features/Search/Setup/HeartwoodSearchRegistration.cs`, reduced to the declaration and the constant it uses:

```csharp
public const string StoreSearchName = "Store";

services.AddLuceneSuiteSearch(StoreSearchName, HeartwoodSearches.Store, o =>
{
    o.PageSize = 12;
    o.IncludeRuleData = true;
    o.SummaryField = nameof(HeartwoodDocument.Summary);
});
```

Where the call goes, the rules for the name and what the search reads from the URL: [Server components › Declare a search](components#declare-a-search).

## Endpoint and projectors

An endpoint serves a search as JSON to a front end that renders it in the browser. A projector registered for a content type chooses the data each of its hits sends.

`Program.cs` maps the declared search, so the endpoint runs and records the same search as the server pages:

```csharp
app.MapLuceneSuiteSearch(HeartwoodSearches.SearchApiPath, HeartwoodSearchRegistration.StoreSearchName);
```

It registers a projector for product page hits of the Heartwood index:

```csharp
builder.Services.AddLuceneSuiteProjector<ProductProjector, Heartwood.Models.ProductPage>(HeartwoodIndexingStrategy.IndexName);
```

The projector, `Features/Search/Setup/ProductProjector.cs`, reduced: the comments and the `Culture` method, which picks the culture of each product's price, are left out:

```csharp
public sealed record ProductCard(string? Title, string? Url, string? Image, string? Price, string? Brand, bool InStock, string? Category);

public sealed class ProductProjector(IInfoProvider<ContentLanguageInfo> languages) : SuiteHitProjector<HeartwoodDocument, ProductCard>
{
    public override ValueTask<IReadOnlyList<ProductCard?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<HeartwoodDocument>> hits, SuiteProjectionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<ProductCard?>>([.. hits.Select(hit => Card(hit.Document, context))]);

    private ProductCard Card(HeartwoodDocument document, SuiteProjectionContext context) => new(
        document.Title,
        context.Link(document.Url),
        context.Link(document.Image),
        document.Price is { } price ? HeartwoodFormat.FormatPrice(price, Culture(document)) : null,
        document.Brand,
        document.InStock == true,
        document.Category.FirstOrDefault());
}
```

The query string, the response and the endpoint options: [Search endpoint › Map a declared search](search-endpoint#map-a-declared-search). Writing and registering projectors: [Search endpoint › Projectors](search-endpoint#projectors).

## Server components

The server components render a declared search in Razor, with no search code in the page: a search box, filters, Did you mean, the result count, hits and pagination. They come in three forms: tag helpers, Page Builder widgets and the HTML helper.

**Tag helpers.** `Views/_ViewImports.cshtml` makes them available to every view:

```cshtml
@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets
```

`Views/Search/TagHelpers.cshtml`, the `/search/tag-helpers` page, reduced: the page layout, the filter disclosure, the empty-search message and the rule output plugin's element are left out:

```cshtml
@using Heartwood.Features.Search.Setup
<lucene-suite-search search="@HeartwoodSearchRegistration.StoreSearchName">
<lucene-suite-search-box search="@HeartwoodSearchRegistration.StoreSearchName" action="/search/tag-helpers" placeholder="Gouges, chucks, bowl blanks" />
<lucene-suite-filters search="@HeartwoodSearchRegistration.StoreSearchName" />
<lucene-suite-did-you-mean search="@HeartwoodSearchRegistration.StoreSearchName" />
<lucene-suite-stats search="@HeartwoodSearchRegistration.StoreSearchName" />
<lucene-suite-hits search="@HeartwoodSearchRegistration.StoreSearchName" />
<lucene-suite-pagination search="@HeartwoodSearchRegistration.StoreSearchName" />
</lucene-suite-search>
```

The layout, `Views/Shared/_Layout.cshtml`, loads the components' styles in `<head>` and their scripts before `</body>`:

```cshtml
<lucene-suite-styles />
```

```cshtml
<lucene-suite-scripts />
```

Product hits render with Heartwood's own hit template, `Views/Shared/LuceneSuite/Hits/ProductCard.cshtml` ([Server components › Hit templates](components#hit-templates)).

**Page Builder widgets.** Heartwood's `/search` page has no code of its own: an editor placed the Suite's search box, filters and results widgets on it in the Page Builder and set each one's **Search** to `Store` ([Example store › The widgets interface](example-store#the-widgets-interface)). The widgets, their properties and how to put a page together: [Widgets › Page Builder widgets](widgets#page-builder-widgets).

**HTML helper.** Heartwood's htmx page renders the same components with `Html.LuceneSuite()`. `Views/Search/_HtmxRegion.cshtml`, reduced: the page model lookup, the grid, the filter disclosure, the empty-search message and the `hx-boost` wrapper around the hits are left out:

```cshtml
@using Heartwood.Features.Search.Setup
@using XperienceCommunity.Lucene.Suite.Widgets.Assets
@{
    var suite = Html.LuceneSuite();
}
<div id="hw-region" class="hw-region">
@using (await suite.BeginSearchAsync(HeartwoodSearchRegistration.StoreSearchName))
{
@await suite.SearchBoxAsync(HeartwoodSearchRegistration.StoreSearchName, action: "/search/htmx", placeholder: "Gouges, chucks, bowl blanks")
@await suite.FiltersAsync(HeartwoodSearchRegistration.StoreSearchName)
@await suite.RuleOutputAsync(HeartwoodSearchRegistration.StoreSearchName)
@await suite.DidYouMeanAsync(HeartwoodSearchRegistration.StoreSearchName)
@await suite.StatsAsync(HeartwoodSearchRegistration.StoreSearchName)
@await suite.HitsAsync(HeartwoodSearchRegistration.StoreSearchName)
@await suite.PaginationAsync(HeartwoodSearchRegistration.StoreSearchName)
}
</div>
```

The search root is a disposable: the `using` block closes it. Each component's `Html.LuceneSuite()` form is documented with its tag, starting at [Server components › Search box and hits](components#search-box-and-hits).

Every component, its attributes, the search root and overriding the markup: [Server components](components).

## JavaScript core and plugins

The Suite's JavaScript core runs a search page in the browser against an endpoint: it reads the search from the URL, sends it with the analytics IDs, keeps the history in step and calls your plugins to render each answer. You write the plugins; the Suite ships the hit list plugin.

`Views/Search/JavaScript.cshtml`, the `/search/js` page, reduced: the wrappers around the hits, the filter elements, the status, layout, summary and page plugins' elements and the noscript message are left out:

```cshtml
@using Heartwood.Features.Search.Setup
@inject SuiteSearchPages SearchPages
@{
    var filters = HeartwoodSearches.Store.Filters.Where(filter => filter.Name != "sort").ToList();
}
<div id="hw-js-search"
     data-lucene-suite-endpoint="@(Context.Request.PathBase + HeartwoodSearches.SearchApiPath)"
     data-lucene-suite-filters="@string.Join(' ', filters.Select(filter => filter.Name))"
     data-lucene-suite-events="@SearchPages.EventsUrl(Context)"
     data-lucene-suite-initial="none"
     data-suggest="@SearchPages.SuggestUrl(Context)">
    <form class="hw-form" role="search" method="get" action="/search/js">
        <label class="hw-form__label" for="hw-js-q">Search</label>
        <div class="hw-form__field">
            <input class="hw-form__input" id="hw-js-q" type="search" name="q" maxlength="256" placeholder="Gouges, chucks, bowl blanks" list="hw-js-suggestions" autocomplete="off" data-lucene-suite-plugin="heartwood-query" />
            <datalist id="hw-js-suggestions"></datalist>
            <button class="hw-form__submit" type="submit">Search</button>
        </div>
    </form>
    <div data-lucene-suite-plugin="heartwood-hits"></div>
</div>
<script type="module" src="~/js/heartwood-search-page.js" asp-append-version="true"></script>
```

`wwwroot/js/heartwood-search-page.js`, reduced to the two plugins those elements name; importing the core is all it takes to start the page:

```js
import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { articleCard, PRODUCT_TYPE, productCard } from "./heartwood-cards.js";

// The search box shows the searched text, also after Back and Forward.
definePlugin("heartwood-query", {
  render(element, view) {
    /** @type {HTMLInputElement} */ (element).value = view.state.q;
  },
});

// The hits, through the Suite's hits plugin: product cards for product pages, journal cards for the rest. The plugin builds the list and the
// links the Suite's click script records.
definePlugin("heartwood-hits", createHitsPlugin({
  renderers: { [PRODUCT_TYPE]: productCard },
  render: articleCard,
  empty: () => el("p", "hw-empty", "Nothing matched. Check the spelling or use fewer words."),
  listClass: "hw-panels hw-panels--results",
}));
```

`productCard` renders the `ProductCard` data of the [projector](#endpoint-and-projectors); `el` is a small element helper in the same file.

The root's attributes, the store, plugins and the hit list: [JavaScript search › Attach a search](javascript#attach-a-search). The same plugins on a page the server renders: [JavaScript on server-rendered pages](javascript-server-pages).

## Searches created in the admin

A search created in the admin takes the place of registered filters and a declared search: a marketer picks its result fields, show only conditions, filters and sort in **Site search → Indexes → (index) → Searches**, and places it with the Page Builder widgets. It builds on the typed document and the writer: registering the document for the indexing strategy that writes it is how the editor knows the fields.

`Program.cs`:

```csharp
builder.Services.AddLuceneSuiteStrategyDocument<HeartwoodIndexingStrategy, HeartwoodDocument>();
```

With that line, Heartwood's *Journal finder* search and its `/find-an-article` page were made without code ([Example store scenarios › Admin-defined search](example-store-scenarios#admin-defined-search)).

Creating a search in the admin: [Searches](searches). Registering the document and the fields the editor offers: [Typed documents › Register the document for its indexing strategy](typed-documents#register-the-document-for-its-indexing-strategy). How pages and widgets serve stored searches: [Widgets › Searches stored in the admin](widgets#searches-stored-in-the-admin).

### Related pages

- [Getting started](getting-started)
- [Example store](example-store)
- [Typed documents](typed-documents)
- [Registered filters](registered-filters)
- [Search endpoint](search-endpoint)
- [Server components](components)
- [Widgets](widgets)
- [JavaScript search](javascript)
- [Searches](searches)
