---
title: Example store
parent: Developers
nav_order: 20
---

# Example store

`examples/LuceneSuite` is a complete Xperience by Kentico site: Heartwood Supply, an invented woodturning supply shop with a journal. It shows working code for the features in the table below, and it is where the screenshots in these docs come from.

![The Heartwood Supply home page on a desktop: the header search box, a featured journal article and the shop index](assets/images/example-store/home-desktop.png)

![The home page on a phone: the header search box under the wordmark, and the featured article above the shop index](assets/images/example-store/home-mobile.png)

## What it shows

| Feature | Where to look |
|---|---|
| Suite registration, search fields and boosts | `Features/Search/Setup/HeartwoodSearchRegistration.cs` |
| An indexing strategy with facets (Section, Category, Brand, Price range, Project) | `Indexing/HeartwoodIndexingStrategy.cs` |
| Typed documents: one class written by `SuiteDocumentWriter<T>` and read back with `Hits.Bind<T>()`, with a numeric price | `Indexing/HeartwoodDocument.cs`, `Indexing/HeartwoodIndexingStrategy.cs`, `Features/Search/FilterSearch.cs` |
| Out-of-stock products ranked below in-stock ones, by overriding `SuiteSearchService.BuildQuery` ([how it works](custom-search-code#change-how-the-query-text-matches)) | `Features/Search/Setup/HeartwoodSearchService.cs`; see [Hiding future articles](example-store-scenarios#hiding-future-articles) |
| The search page from the Page Builder widgets, on the declared `Store` search | the `/search` page in the admin; see [The widgets interface](#the-widgets-interface) |
| A search set up in the admin, without code: journal articles only, with Project, Published and sort, on its own Page Builder page | **Site search → Indexes → Heartwood → Searches → Journal finder** and the `/find-an-article` page in the admin; see [Admin-defined search](example-store-scenarios#admin-defined-search) |
| The same search page built four more ways | `Features/Search/SearchController.cs` and `Views/Search/` |
| A global autocomplete on the Suite's autocomplete module: recent searches kept in the browser, past searches from the suggest endpoint, and product and journal previews from a type-ahead search endpoint, in two columns | `Program.cs` (`MapLuceneSuiteSearch` with `UseTypeAhead`), `Views/Shared/_Layout.cshtml`, `wwwroot/js/heartwood-search.js`, `wwwroot/css/heartwood.css`; see [Global autocomplete](example-store-scenarios#global-autocomplete) |
| Query suggestions and Did you mean | the header search's "Searches" group (filled from search history; see [Restore the example database](#restore-the-example-database)) and `/search?q=gogue` |
| Curated rules, synonyms, stopwords, index settings and a blocked suggestion, shared through Continuous Integration | `App_Data/CIRepository/@global/lucenesuite.*`; see [Search tuning](example-store-scenarios#search-tuning) |
| Contact activities: *Page visit* and *Landing page* from Kentico, search and result-click activities from the Suite | `Program.cs` (`UseActivityTracking`), `Views/Shared/_Layout.cshtml`; see [Activities](activities) |
| Registered filters on the shop category pages, the journal and a filter search | `Features/Search/Setup/HeartwoodSearches.cs`, `Features/Search/Setup/YearFilter.cs`, `Features/Search/FilterSearch.cs`; see [Registered filters](example-store-scenarios#registered-filters) |
| What the tuning did to a search: a rule's banner, the synonyms used, the stopwords left out | `Features/Search/RuleOutputView.cs`, `Views/Search/_RuleOutput.cshtml`; see [Rule output on results](example-store-scenarios#rule-output-on-results) |
| A rule condition and action of the site's own, with settings forms in the rule editor, and a rule created from code with `ISuiteRuleService` | `Features/Search/Rules/`, `Resources/HeartwoodAdminResources.resx`; see [A rule built from code](example-store-scenarios#a-rule-built-from-code) |
| A ranking method of the site's own, and a stopped demo A/B test with sample results that compares it with the standard ranking | `Features/Search/Ranking/`, `Features/Search/AbTesting/`, `Resources/HeartwoodAdminResources.resx`; see [An A/B test of a ranking method](example-store-scenarios#an-ab-test-of-a-ranking-method) |
| A search service hook that hides journal articles dated in the future | `Features/Search/Setup/HeartwoodSearchService.cs`; see [Hiding future articles](example-store-scenarios#hiding-future-articles) |
| The Term, Boolean and Custom filter types: SKU, in stock, new arrivals | `Features/Search/Setup/HeartwoodSearches.cs`; see [Stock, SKU and new arrivals](example-store-scenarios#stock-sku-and-new-arrivals) |
| A wishlist page filled from a search endpoint by the Suite's JavaScript core on an untracked root, and a save that credits the search result that led to the product (a conversion) | `Program.cs` (`MapLuceneSuiteSearch`), `wwwroot/js/heartwood-wishlist.js`, `wwwroot/js/heartwood-wishlist-page.js`, `wwwroot/js/heartwood-cards.js`, `Views/Wishlist/Index.cshtml`; see [Wishlist and conversions](example-store-scenarios#wishlist-and-conversions) |
| A hit projector: product cards with image, price, brand and stock from the search endpoint | `Features/Search/Setup/ProductProjector.cs`, `Program.cs` (`AddLuceneSuiteProjector`); see [Product projector](example-store-scenarios#product-projector) |
| A reusable field schema with card overrides, a projector for the schema and a filter scoped to it | `Models/ReusableFieldSchemas/`, `Indexing/HeartwoodIndexingStrategy.cs`, `Features/Search/Setup/ListingCardProjector.cs`, `Features/Search/Setup/HeartwoodSearches.cs` (`ForSchema`); see [Listing card schema](example-store-scenarios#listing-card-schema) |
| A lookup that does not use the Suite's search, recorded with `ISearchEventRecorder` | `Features/QuickOrder/QuickOrderController.cs`; see [Quick order](example-store-scenarios#quick-order) |
| Header search recorded as one search from typing to Enter, with clicks and an accepted correction | `wwwroot/js/heartwood-search.js`, `Program.cs` (the `Header search` endpoint); see [Header search analytics](example-store-scenarios#header-search-analytics) |
| Burl, a chat assistant that answers from the store search through one read-only tool, sets the declared search's filters from `FilterVocabularyAsync` and lists the hits its answer names | `Features/Burl/`, `wwwroot/js/heartwood-burl.js`, `Program.cs` (`AddBurl`, `MapBurl`); see [Burl, the chat assistant](example-store-scenarios#burl-the-chat-assistant) |
| Popular searches from the search reports | `Features/Search/PopularSearchesViewComponent.cs`; see [Popular searches](example-store-scenarios#popular-searches) |
| A search page on the Suite's JavaScript core: a tracked search endpoint, plugins for filters, hits (the Suite's hits plugin), pages, Did you mean and rule output | `Program.cs` (the `/api/search` endpoint), `Views/Search/JavaScript.cshtml`, `wwwroot/js/heartwood-search-page.js`, `wwwroot/js/heartwood-cards.js`; see [The JavaScript interface](#the-javascript-interface) |
| Several result sections for one search: products as the recorded main search, and a journal section that follows its text and is never recorded, although its endpoint tracks searches | `Program.cs` (the `Shop sections` and `Journal sections` endpoints), `Features/Search/Setup/HeartwoodSearchService.cs` (`ProductSectionSearch`, `ArticleSectionSearch`), `Views/Search/Sections.cshtml`, `wwwroot/js/heartwood-sections-page.js`; see [The sections page](#the-sections-page) |
| Your own suggestions UI: past searches in a native datalist from `fetchSuggestions` | `Views/Search/JavaScript.cshtml`, `wwwroot/js/heartwood-search-page.js`; see [Suggestions on the JavaScript page](example-store-scenarios#suggestions-on-the-javascript-page) |
| A rule for one contact group | `App_Data/CIRepository/@global/lucenesuite.rule/8d6d638a-….xml`; see [Returning searchers](example-store-scenarios#returning-searchers) |
| A role for search editors with the Suite's permissions | `App_Data/CIRepository/@global/cms.role/heartwoodsearcheditor.xml`, `cms.applicationpermission/heartwoodsearcheditor@…`; see [Search editor role](example-store-scenarios#search-editor-role) |
| Overriding a Suite component view: the rule output with the site's banner, and a hit template for journal articles | `Views/Shared/LuceneSuite/RuleOutput.cshtml`, `Views/Shared/LuceneSuite/Hits/ListingCard.cshtml` |
| A declared search rendered on the server by the Suite's search box, filters, Did you mean line, result count, hits and pagination, with a hit template for products, and mapped as the JavaScript page's endpoint; inside a search root whose data a plugin renders, with a sort that submits on change | `Features/Search/Setup/HeartwoodSearchRegistration.cs` (`AddLuceneSuiteSearch`, `SortSubmitsOnChange`), `Views/Search/TagHelpers.cshtml`, `Views/Shared/LuceneSuite/Hits/ProductCard.cshtml`, `wwwroot/js/heartwood-tag-helpers-page.js`; see [The tag helpers interface](#the-tag-helpers-interface) |
| A language with its own index: British English pages priced in pounds, with British spelling synonyms, searched at `/en-GB/search`, and a language switch that keeps the search text | `Indexing/HeartwoodMarket.cs`, `Indexing/HeartwoodIndexingStrategy.cs`, `Features/Search/Synonyms/`, `Features/Pages/LanguageSwitch/`, `seed/british.py`; see [One index or several › Example: a language index](multiple-indexes#example-a-language-index) and [British English store](example-store-scenarios#british-english-store) |
| Member sign-in and members-only pages, with a search that shows each member only the pages their member roles open | `examples/Heartwood.Intranet`; see [Intranet example](#intranet-example) |
| PDF documents in the Content hub searched by their text, and one request that searches pages and documents | `examples/Heartwood.Intranet`; see [Searching PDF documents](documents-index) and [Intranet example](#intranet-example) |

## One search page, five interfaces

The switcher under the heading moves the search to another interface. All five search the declared `Store` search ([The tag helpers interface](#the-tag-helpers-interface)) and read the same query string: `q` and the filter names `section`, `price`, `brand`, `sku`, `year` and `sort`. The switcher's links (`Views/Search/_Switcher.cshtml`) open page 1 of the same text and filters in the other interface and continue the search: on the Widgets, MVC, tag helpers and htmx pages each link is the search's own page-1 link (`SuiteSearchPage.LinkToPage(1)`), which carries its `sid` and the next `seq`, so Search reports count one search however often the visitor switches. On `/search/js` the links follow the search as the visitor changes it and carry its `sid` and `seq`, so switching from there continues the same search ([The JavaScript interface](#the-javascript-interface)).

| Interface | Path | Built with |
|---|---|---|
| Widgets | `/search` | The Suite's search box, filters and results widgets on a Page Builder page whose Search page template sets the declared `Store` search |
| MVC | `/search/mvc` | A controller and Heartwood's own views over the declared `Store` search's page model, without the Suite's components ([The MVC interface](#the-mvc-interface)) |
| Tag helpers | `/search/tag-helpers` | The Suite's search box, filters, Did you mean line, result count, hits and pagination for the declared `Store` search; the controller passes nothing |
| htmx | `/search/htmx` | The Suite's components through the HTML helper, laid out as on the tag helpers page, in a region that htmx swaps on search, filter and page links ([The htmx interface](#the-htmx-interface)) |
| JavaScript | `/search/js` | An empty shell; the Suite's [JavaScript core](javascript) searches `/api/search` (JSON) and Heartwood's plugins render it in the browser |

The switcher's last entry, **Sections** (`/search/sections`), is not another build of the same page: it shows products with a journal section beside them ([The sections page](#the-sections-page)).

### The widgets interface

`/search` is a Page Builder page on Heartwood's **Search page** template (`Features/PageBuilder/SearchPage/`), whose **Search** is `Store`; a new landing page chooses between it and the plain **Landing page** template (`Features/PageBuilder/LandingPageTemplate/`, one editable area), and the home and shop pages, created before the templates, use neither. The page holds the Suite's three [Page Builder widgets](widgets#page-builder-widgets), each on *Use the page's search* ([The page's search](widgets#the-pages-search)), so they use `Store`, the search [the tag helpers interface](#the-tag-helpers-interface) declares: the search box (results page `/search`, label "Search", placeholder "Gouges, chucks, bowl blanks"), the filters in the sidebar, and the results with rule output, Did you mean, the result count and pagination all on. The widgets read the same URL keys as `/search/tag-helpers` and their searches count under **Store** in Search reports.

The site sets `SortSubmitsOnChange`, so the Sort form has no **Apply** button here either and reloads when an order is chosen, although the filters widget renders outside the page's [search root](components#search-root) (the results widget holds it) ([Server components › Sort that submits on change](components#sort-that-submits-on-change)).

Two views of the site change what the widgets render, without code in the widgets ([Server components › Overriding the component markup](components#overriding-the-component-markup)):

- `Views/Shared/LuceneSuite/RuleOutput.cshtml` renders `Views/Search/_RuleOutput.cshtml` with `RuleOutputView.From(Model)`, the same banner, "Also searched" and "Ignored" lines as the MVC page ([Rule output on results](example-store-scenarios#rule-output-on-results)).
- `Views/Shared/LuceneSuite/Hits/ListingCard.cshtml` renders journal articles as cards; products use `ProductCard.cshtml` ([The tag helpers interface](#the-tag-helpers-interface)).

![The widgets page after searching "lathe": Section and Price filters on the left, "8 results for “lathe”" and product and journal cards on the right](assets/images/example-store/search-widget-desktop.png)

![The widgets page on a phone after searching "lathe", with the Filters disclosure open above the results](assets/images/example-store/search-widget-mobile.png)

| Try | What you see |
|---|---|
| `/search?q=lathe` | Product and journal cards in a grid, "8 results for “lathe”" above them; the search counts under **Store** in Search reports |
| `/search?q=gouge` | The banner "Free sharpening with every gouge" above the result count, from the rule's custom data |
| `/search?q=the bowl` | "Ignored: the" above the result count |
| `/search?q=lathe`, then **Price: high to low** under Sort | The page reloads at once with the products from the highest price down, the articles after them; the URL has `sort=price-desc`. The Sort form has no **Apply** button |
| The page in the admin's Page Builder | The results and filters show their placeholders; the template's properties hold **Search** (`Store`), and each widget's **Search** is *Use the page's search*. A widget whose own **Search** names no search shows "Lucene Suite: choose a search in this widget's properties."; one on *Use the page's search* on a page without a search (such as the home page, which has no template) says the page sets none |

### The JavaScript interface

`/search/js` runs on the Suite's [JavaScript search core](javascript). `Views/Search/JavaScript.cshtml` renders only the root and empty plugin elements; the server runs no search for it. The root names the endpoint, the declared filters (`section price brand sku year`: `HeartwoodSearches.Store.Filters` without `sort`, which only [the tag helpers interface](#the-tag-helpers-interface) offers), the events URL and `data-lucene-suite-initial="none"`. `Program.cs` maps the endpoint from the declared `Store` search ([The tag helpers interface](#the-tag-helpers-interface)), on the `Store` definition that [`/search/filters`](example-store-scenarios#filter-search) uses:

```csharp
app.MapLuceneSuiteSearch(HeartwoodSearches.SearchApiPath, HeartwoodSearchRegistration.StoreSearchName);
```

`HeartwoodSearches.SearchApiPath` is `/api/search`. Its searches are recorded and count under the source **Store** in [Search reports](search-reports#on-the-report-page), with those of `/search/tag-helpers` ([Search endpoint › Map a declared search](search-endpoint#map-a-declared-search)).

`wwwroot/js/heartwood-search-page.js` holds only plugins; it has no fetch, history or analytics code:

- **Filters.** Section and Brand list their values with counts, each a link that toggles it (`store.refine`). Price and Year offer the store's presets from `HeartwoodSearches.Presets` (Under $50, $50 – $150, $150 – $300, $300 and up; 2026, 2025), written into the filter's markup and read by the plugin when it binds; choosing the selected one clears it. Price and Brand show only when the results hold products, Year only when they hold articles. `sku` is declared but has no panel.
- **Results.** Product and listing cards from the [projectors](example-store-scenarios#product-projector), rendered by the Suite's hits plugin ([JavaScript search › Render hits](javascript#render-hits)) with the renderers of `wwwroot/js/heartwood-cards.js`: `productCard` for `Heartwood.ProductPage` hits (image, name, category or "Product", price) and `articleCard` for every other type (image, name, type or "Journal", summary). The plugin builds the list and each link with its `sr` and click attributes; `heartwood-search-page.js` writes neither. The view also loads `lucene-suite-results.js` from a script tag with `asp-append-version`, next to the copy the hits plugin imports, and a click still sends one beacon.
- **Pages, Did you mean, rule output.** Page links call `store.setPage`; "Did you mean" calls `store.followDidYouMean`; the banner, "Also searched" and "Ignored" lines come from the response's `rules` ([Rule output on results](example-store-scenarios#rule-output-on-results)).

Every link also has a real `href` from `store.url`, so it opens the same search in a new tab.

![The JavaScript page after searching "lathe": Section and Price presets on the left, product cards with their category and journal cards with their summary](assets/images/example-store/search-js-desktop.png)

| Try | What you see |
|---|---|
| `/search/js` | "Search the shop and the journal." No request is sent |
| `/search/js?q=gouge` | The banner "Free sharpening with every gouge" above the results |
| `/search/js?q=lathe`, then a brand, then Back | The URL gains `brand=…` without a reload, and Back shows all 8 results again. The requests carry one search ID: sequence 1 (submitted), 2, and on Back sequence 1 again, so Search reports count one submitted search with two steps under **Store** ([Back, reload and switching interface](javascript#back-reload-and-switching-interface)) |
| `/search/js?q=gouge`, then click the second result | One `POST /lucenesuite/events` in the network tab, a click at position 2 of that search; the product or article opens with `sr=<searchId>.<sequence>.2` in its URL. The click's title is the hit's title only, without the price or category shown in the card |
| `/search/js?price=abc` | "This search could not be run. Try different words or remove some filters." The endpoint answers 400 |
| `/search/mvc?q=lathe&brand=Stillwater%20Lathe`, then **JavaScript** in the switcher | `/search/js` searches `lathe` with the Stillwater Lathe brand selected |

On `/search/js` the switcher's links follow the search as the visitor changes it: they are marked with `data-lucene-suite-carry="q section price brand sku year sort"` ([Links that carry the search](javascript#links-that-carry-the-search)). After each recorded answer they also carry its `sid` and `seq`, so switching to another interface, or going Back to `/search/js`, continues the same search instead of counting a new one.

### The tag helpers interface

`/search/tag-helpers` renders a declared search on the server with the Suite's [server components](components). `Features/Search/Setup/HeartwoodSearchRegistration.cs` declares it once, as `Store`, and `/api/search` maps the same declaration for [the JavaScript interface](#the-javascript-interface):

```csharp
services.AddLuceneSuiteSearch(StoreSearchName, HeartwoodSearches.Store, o =>
{
    o.PageSize = 12;
    o.IncludeRuleData = true;
    o.SummaryField = nameof(HeartwoodDocument.Summary);
});
```

12 results fill whole rows of the result grid. `IncludeRuleData` is on because Heartwood's rules hold only text for visitors ([Search endpoint › Rule output](search-endpoint#rule-output)). `SummaryField` gives journal hits their summary on this page; the endpoint's JSON is unchanged, because both hit types have a projector.

`Views/Search/TagHelpers.cshtml` places `<lucene-suite-search-box search="Store" action="/search/tag-helpers">`, `<lucene-suite-filters search="Store" />` in the left column, and `<lucene-suite-did-you-mean search="Store" />`, `<lucene-suite-stats search="Store" />`, `<lucene-suite-hits search="Store" />` and `<lucene-suite-pagination search="Store" />` in the results column ([Server components › Result count, Did you mean and pagination](components#result-count-did-you-mean-and-pagination)), and the controller passes nothing. Before the first search the page shows the [popular searches](example-store-scenarios#popular-searches); it reads the state from `SuiteSearchPages.GetAsync`, which returns the search the hits render, so the page records one search ([Server components › Your own component](components#your-own-component)).

The components sit in `<lucene-suite-search search="Store">`, the [search root](components#search-root), which carries the search's answer as JSON. Above the count, `<div data-lucene-suite-plugin="heartwood-rule-output">` is rendered by the plugin `heartwood-rule-output` of `wwwroot/js/heartwood-tag-helpers-page.js`, loaded by the page with `<script type="module" asp-append-version="true">`. It shows the [rule output](example-store-scenarios#rule-output-on-results) (banner, "Also searched", "Ignored") from the answer's `rules`, with `ruleOutput` of `wwwroot/js/heartwood-rule-output.js`, which the [JavaScript interface](#the-javascript-interface)'s summary uses too. The page sends no search request after load ([JavaScript on server-rendered pages](javascript-server-pages)). The layout's `<lucene-suite-scripts />` loads the search core.

`SortSubmitsOnChange` is on in `HeartwoodSearchRegistration.cs`, so the Sort form, inside the page's search root, has no **Apply** button and reloads when an order is chosen ([Server components › Sort that submits on change](components#sort-that-submits-on-change)). The example accepts the WCAG 3.2.2 trade-off to show the option. The widgets page's Sort works the same way ([The widgets interface](#the-widgets-interface)).

- **Products** render with `Views/Shared/LuceneSuite/Hits/ProductCard.cshtml`, the [hit template](components#hit-templates) for the [product projector](example-store-scenarios#product-projector)'s `ProductCard`: the photo and name in a link written by `lucene-suite-hit`, then brand, price and "In stock" or "Ships later", in the cards of `/search/js`.
- **Journal articles** render with `Views/Shared/LuceneSuite/Hits/ListingCard.cshtml`, the hit template for the `ListingCard` of the [Listing card projector](example-store-scenarios#listing-card-schema): the photo and title in a link written by `lucene-suite-hit`, then the type and the summary, in the journal cards of `/search/mvc`.
- **Filters** render with the [filter templates](components#filter-templates) inside the `details` disclosure of the other interfaces, shown once a search has run: Section and Brand with the shipped facet template, Price with the shipped range form (From and To, 0 to 5000), Sort with the shipped sort form (Best match, Price: low to high, Price: high to low; `sort` is declared on `Store` for this page), and Year with `Views/Shared/LuceneSuite/Filters/YearFilter.cshtml`, Heartwood's template for its own `YearFilter` type: the 2026 and 2025 links of `HeartwoodSearches.Presets`, each choosing its year or, when chosen, clearing it. Price and Brand show only when the results hold products, Year only when they hold articles. `sku` has no template, so it renders nothing.
- `wwwroot/css/heartwood.css` gives the Suite's `lucene-suite-results__list` the grid of the other interfaces, the range and sort forms the inputs and buttons of the other pages, and the Did you mean line and the page links the look of the MVC page's (`.hw-dym`, `.hw-pages`).

![The tag helpers page after searching "lathe": the Suite's Section facet and Price range form on the left, product cards with brand, price and stock](assets/images/example-store/search-tag-helpers-desktop.png)

| Try | What you see |
|---|---|
| `/search/tag-helpers` | The search box and the popular searches; nothing is searched |
| `/search/tag-helpers?q=lathe` | Product and journal cards in a grid, each with its image, title, type and summary; the search counts under **Store** in Search reports |
| `/search/tag-helpers?q=lathe`, then **Stillwater Lathe** under Brand | Only Stillwater Lathe products; the URL gains `brand=Stillwater%20Lathe`, the link is marked selected, and **Clear Brand** and **Clear all filters** appear |
| `/search/tag-helpers?q=lathe`, then Price From `100` To `500` and **Apply** | Only products from $100 to $500, with the articles; the URL has `price.min=100&price.max=500` and the inputs keep both values |
| `/search/tag-helpers?q=lathe`, then **Price: high to low** under Sort | The page reloads at once with the products from the highest price down, the articles after them; the URL has `sort=price-desc` and the same `sid` with the next `seq`. The Sort form has no **Apply** button. **Best match** goes back to relevance order |
| `/search/tag-helpers?q=gouge` | The banner "Free sharpening with every gouge" above the result count, from the plugin. The network tab shows no request to `/api/search` after the page loads |
| `/search/tag-helpers?q=finish` | "Also searched: oil, wax" above the result count |
| `/search/tag-helpers?q=the bowl` | "Ignored: the" above the result count |
| `/search/tag-helpers?q=gouge`, then click a product | One `POST /lucenesuite/events` in the network tab; the product opens with `sr=<searchId>.<sequence>.<position>` in its URL |
| `/search/tag-helpers?page=abc&q=lathe` | "This search could not be run. Try different words or remove some filters." |
| `/search/tag-helpers?q=gogue` | "Did you mean gouge?" above the results. Following it searches `gouge` as a new search that Search reports count as an accepted correction ([Query suggestions › How a click is measured](suggestions#how-a-click-is-measured)) |
| `/search/tag-helpers?section=Product` | "23 results" and pages 1 and 2 with Next. **Next** or **2** opens page 2 with the same filter; the step continues the same search (same `sid`, next `seq`) |
| `/search/tag-helpers?section=Product&page=3` | "No results on this page." with a **Go to the first page** link, and no page links |

### The MVC interface

`/search/mvc` is the page a developer builds when the components' markup does not fit ([Server components › Your own search page](components#your-own-search-page)). `SearchController.Mvc` reads the declared search with `SuiteSearchPages.GetAsync(HttpContext, "Store")` and passes the `SuiteSearchPage` to `Views/Search/Mvc.cshtml`, which renders it with Heartwood's own markup and no Suite component:

- **Search box.** A GET form with `q` and, as hidden inputs, `FormFields("q", "sid", "seq")`: a new search for the typed text that keeps the filters.
- **Filters.** Section and Brand list their options with counts, each a `LinkToggled` link. Price and Year offer the presets of `HeartwoodSearches.Presets`, each a `LinkWith` link that chooses the value or, when chosen, clears it. Sort is a GET form with `FormFields("sort")`. **Clear all filters** is `LinkWithoutFilters()`.
- **Results.** The rule output (`RuleOutputView.From(page)` with `Views/Search/_RuleOutput.cshtml`), "Did you mean" with `DidYouMeanLink()`, the result count from `TotalHits`, and the hits in `<ol lucene-suite-results="search">`, each rendered with the hit templates of the tag helpers page (`ProductCard.cshtml`, `ListingCard.cshtml`), whose links use `lucene-suite-hit`. Page links from two before to two after the current page use `LinkToPage`.

The page writes no tracking attribute itself: `lucene-suite-results` and `lucene-suite-hit` write them, and the layout's `<lucene-suite-scripts />` loads the click script. Its searches count under **Store** in Search reports.

![The MVC page after searching "lathe": Section and Price preset links on the left, "8 results for “lathe”" and the result cards](assets/images/example-store/search-mvc-desktop.png)

| Try | What you see |
|---|---|
| `/search/mvc?q=lathe` | Product and journal cards in a grid, "8 results for “lathe”", and the filters beside them |
| `/search/mvc?q=lathe`, then **Stillwater Lathe** under Brand | Only Stillwater Lathe products; the URL gains `brand=Stillwater%20Lathe` and the same `sid` with the next `seq` |
| `/search/mvc?q=gouge`, then click a product | One `POST /lucenesuite/events` in the network tab; the product opens with `sr=<searchId>.<sequence>.<position>` in its URL |
| `/search/mvc?q=lathe&brand=Stillwater%20Lathe`, then search `bowl` | `bowl` with the brand still selected, recorded as a new search |

### The htmx interface

`/search/htmx` renders the Suite's components with the HTML helper, `Html.LuceneSuite()`, laid out as on [the tag helpers interface](#the-tag-helpers-interface). They are in `Views/Search/_HtmxRegion.cshtml`, a `<div id="hw-region">` holding the search root that `BeginSearchAsync` opens for the declared `Store` search in a Razor `using` block; the code is quoted in [How the pieces fit › Server components](layers#server-components). The tag helpers stay on the tag helpers page. `Views/Search/Htmx.cshtml` wraps the region in `hx-boost` with `hx-select="#hw-region"`, so a search, filter or page link loads the next page in the background and swaps only the region; htmx pushes the URL, so Back and Forward still work. For a request with `HX-Request`, `SearchController.Htmx` returns only the region partial, and it sends `Vary: HX-Request`. The hits and the `/shop` link are `hx-boost="false"`: they leave the page.

htmx is loaded from jsDelivr, pinned to 2.0.11 with its Subresource Integrity hash. The page turns htmx's history cache off with an `htmx-config` meta tag, so Back and Forward reload the page instead of restoring a snapshot from `localStorage`. `wwwroot/js/heartwood-htmx-page.js` starts each region htmx swaps in with the core's `startPage` ([JavaScript on server-rendered pages › Pages that swap the root](javascript-server-pages#pages-that-swap-the-root-htmx)).

![The htmx page after searching "lathe": the same filters and cards as the tag helpers page, inside the region htmx swaps](assets/images/example-store/search-htmx-desktop.png)

| Try | What you see |
|---|---|
| `/search/htmx?q=lathe`, then a brand | The region changes without a full page load; the URL gains `brand=…` |
| Then Back | The previous results, with the URL restored |
| After a swap, click a product | One `POST /lucenesuite/events`, not two |
| With JavaScript off | The same links and forms load full pages |

### The sections page

`/search/sections` shows one visitor search in two sections: products with Brand, Price and Sort, and beside them a **From the journal** column, 4 articles a page, that searches the same text. On screens narrower than 56rem the journal stacks under the products. Both sections are roots of the Suite's [JavaScript search core](javascript); the server runs no search for the page. The page shows the pattern in [JavaScript search › Several sections on one page](javascript#several-sections-on-one-page).

![The sections page after searching "bowl": products with Brand and Price filters, and the From the journal column beside them](assets/images/example-store/sections-desktop.png)

![The sections page on a phone: From the journal stacked under the last product](assets/images/example-store/sections-mobile.png)

| Section | Root in `Views/Search/Sections.cshtml` | Endpoint | Recorded under |
|---|---|---|---|
| Products, the main section | `#hw-sections-shop`: syncs the history, with `data-lucene-suite-events` and `data-lucene-suite-initial="none"`; the declared filters are the `Shop` definition's | `/api/search/shop` (`HeartwoodSearches.ShopApiPath`) on the `Shop` definition | **Shop sections** |
| From the journal | `#hw-sections-journal`: `data-lucene-suite-follow="q"`; the declared filters are the `Journal` definition's | `/api/search/journal` (`HeartwoodSearches.JournalApiPath`) on the `Journal` definition | Nothing |

`Program.cs` maps both endpoints:

```csharp
// The sections page (/search/sections): products from the shop search, recorded under "Shop sections" in Search reports.
app.MapLuceneSuiteSearch(HeartwoodSearches.ShopApiPath, HeartwoodSearches.Shop, o => o.UseSearch<ProductSectionSearch>()).WithName("Shop sections");

// Its journal section follows the products' text. The endpoint tracks searches like any other; the section's requests carry the
// Lucene-Suite-Record: off header, so the visitor's search is recorded once, under "Shop sections", and nothing under this name.
app.MapLuceneSuiteSearch(HeartwoodSearches.JournalApiPath, HeartwoodSearches.Journal, o =>
{
    o.PageSize = 4;
    o.UseSearch<ArticleSectionSearch>();
}).WithName("Journal sections");
```

- **One index, two definitions.** A section can search any index's endpoint. Heartwood has one index, so both sections search it, each with its own definition and a [search service for one endpoint](search-endpoint#a-search-service-for-one-endpoint) that keeps one kind of hit. `HeartwoodSearchService` (`Features/Search/Setup/HeartwoodSearchService.cs`) has a virtual `OnlyType`; when it is set, `OnSearching` adds `SuiteFilter.Equal(HeartwoodIndexingStrategy.TypeField, type)` to the request. `ProductSectionSearch` sets it to `Product` and `ArticleSectionSearch` to `Journal`, and both keep the store's [future-article filter and stock demotion](example-store-scenarios#hiding-future-articles).
- **Tracked on purpose.** The journal endpoint keeps `Track` on, so the page shows that a section is never recorded even when its endpoint records searches: each journal request carries `Lucene-Suite-Record: off` and no `sid` or `seq`, and its answer has no `searchId`. Only the products are in Search reports, so their clicks are the ones measured.
- **Scripts.** `wwwroot/js/heartwood-sections-page.js` imports the plugins of `heartwood-search-page.js` ([The JavaScript interface](#the-javascript-interface)) and adds two: the sort order as a select (`XperienceCommunity.LuceneSuite.Sort`) and `heartwood-journal-hits`, a [hits plugin](javascript#render-hits) with the `articleCard` renderer of `heartwood-cards.js`. It has no fetch, tracking or `sr` code.
- **See all journal results.** The link under the journal opens `/search/js?section=Journal` with the products' text. It is marked `data-lucene-suite-carry="q"`, so it follows the text after every change of the products ([Links that carry the search](javascript#links-that-carry-the-search)).

| Try | What you see |
|---|---|
| `/search/sections?q=bowl` | Products and journal articles for `bowl` side by side. In the network tab, `/api/search/shop?q=bowl&sid=…&seq=1&submit=1` and `/api/search/journal?q=bowl` with the header `Lucene-Suite-Record: off` |
| Then a brand | Only the products search again; the journal keeps its articles |
| Then page 2 of the journal | Only `/api/search/journal?q=bowl&page=2` is requested; the address bar keeps `?q=bowl&brand=…` |
| Then Back | The products return to all brands. The journal stays on page 2, since its text did not change |
| Search `oil` in the box | Both sections search `oil`; the journal is on page 1 again |

Search reports count the steps of `bowl` as one submitted search under **Shop sections**, and nothing under **Journal sections**.

## Run it

Requirements: the .NET 10 SDK, Node.js, a local SQL Server that accepts your Windows account, and an Xperience license key in a text file. Run the commands in Windows PowerShell from the repository root; with PowerShell 7, type `pwsh` instead of `powershell`.

1. Create the database and restore the example's objects and content into it. The server and the database name come from `ConnectionStrings:CMSConnectionString` in `examples/LuceneSuite/appsettings.json` (`localhost` and `xbyk_lucene_suite`); change them there first if yours differ.

   ```powershell
   powershell -ExecutionPolicy Bypass -File examples/LuceneSuite/restore.ps1 -LicenseFile "<path to license.txt>" -AdminPassword "<password>"
   ```

   `-ExecutionPolicy Bypass` lets this one command run a local script that is not signed.

2. Add `127.0.0.1 heartwood.localhost` to your hosts file if your system does not resolve `*.localhost` names.
3. Run the site:

   ```powershell
   dotnet run --project examples/LuceneSuite
   ```

   The first start builds the Heartwood index in the background. Wait until `http://heartwood.localhost:41413/search?q=bowl` lists products.

4. Add search history, so the Search reports, insights and suggestions have data. Run the [seeder](demo-data) from the repository root; the site may keep running:

   ```powershell
   dotnet run --project tools/XperienceCommunity.Lucene.Suite.Seeder -- --heartwood-example
   ```

5. For the Site search admin pages, start the admin client's dev server in a second terminal and leave it running. The example loads the client in Kentico's Proxy mode (`CMSAdminClientModuleSettings` in `appsettings.json`) in every build configuration; without the dev server, every Site search page shows *Something went wrong!* ([Referencing the Admin project](getting-started#referencing-the-admin-project)).

   ```powershell
   cd src/XperienceCommunity.Lucene.Suite.Admin/Client
   npm.cmd ci --ignore-scripts
   npm.cmd start
   ```

6. Open `http://heartwood.localhost:41413`. The admin is at `/admin`; sign in as `administrator` with the password you gave.

## Restore the example database

The example keeps its objects, content and [search tuning](example-store-scenarios#search-tuning) in `examples/LuceneSuite/App_Data/CIRepository` with Kentico Continuous Integration. Stop the site before you run `restore.ps1`: the script builds code the site uses. It does one of two things:

| Parameters | What it does |
|---|---|
| `-LicenseFile` and `-AdminPassword` | Installs a new database on the connection string's server with `kentico-xperience-dbmanager`, using the example's hash salt, then restores the repository into it |
| none | Restores the repository into the existing database (`dotnet run -- --kxp-ci-restore`) |

The restore deletes objects in the database that are not in the repository, so use a database that holds only the example:

```powershell
powershell -ExecutionPolicy Bypass -File examples/LuceneSuite/restore.ps1
```

**Write your admin changes to the repository (optional).** `restore.ps1` does not turn on Continuous Integration, so what you save in the admin stays in the database. To have Kentico write each change to `App_Data/CIRepository`:

1. Stop the site, and run in `examples/LuceneSuite`:

   ```powershell
   dotnet run --no-build -- --kxp-ci-enable
   ```

   Or, with the site running, open the **Settings** application, select **Synchronization → Continuous Integration**, turn on **Enable Continuous Integration** and save.
2. Change and save a rule in the admin. `git status` lists its file under `App_Data/CIRepository/@global`.

Running `dotnet run --no-build -- --kxp-ci-store` later writes every object of the database to the repository and rewrites the files there.

Search history is not in the repository. `--heartwood-example` runs the [seeder](demo-data) against the database in `examples/LuceneSuite/appsettings.json` for the Heartwood index, with the titles of that index as search texts. It stops with the steps to follow, and writes nothing, when the index or the Suite's tables do not exist yet; the site creates both when it first runs.

Each run writes the 60 days before the earliest day the database already has, so each run adds 60 older days. The last line of its output names the `--clear` range that removes them again (see [Demo search history](demo-data)).

## Intranet example

`examples/Heartwood.Intranet` is a second site on the same database: Heartwood's staff intranet, on its own website channel. Members sign in with Kentico's member accounts, pages and documents require member roles, and the search page shows each member only the pages and documents they may open.

| What | Where to look |
|---|---|
| Identity on Kentico members and member roles, the sign-in cookie's paths | `Membership/IntranetMembership.cs`, `Program.cs` |
| Sign-in, sign-out and the access denied page | `Membership/AccountController.cs`, `Views/Account/` |
| Demo roles and members, created in Development | `Membership/IntranetMemberSeeder.cs` |
| Pages that Kentico's router secures, and the page controller's own access check | `Pages/IntranetPageController.cs` |
| An indexing strategy that writes each page's access | `Search/IntranetIndexingStrategy.cs`, `Search/IntranetDocument.cs` |
| An indexing strategy that writes each Content hub document's PDF text and access ([Searching PDF documents](documents-index)) | `Search/DocumentsIndexingStrategy.cs`, `Search/StaffFileDocument.cs`, `Documents/StaffDocument.generated.cs` |
| The indexes, created on start | `Search/IntranetIndexSeeder.cs` |
| The search page on a federated search over the pages and documents searches, with one Did you mean and a link from each section to its own search | `Search/IntranetSearch.cs` (`AddLuceneSuiteSearch`, `AddLuceneSuiteFederatedSearch`), `Program.cs` (`MapLuceneSuiteSearch`), `Views/Search/Index.cshtml`, `wwwroot/js/intranet-search.js`, `wwwroot/js/intranet-federated.js` |
| A paged page per declared search, from the Suite's tag helpers | `Search/SearchController.cs` (`/search/pages`, `/search/documents`), `Views/Search/Single.cshtml` |

The intranet runs on a website channel named `HeartwoodIntranet` (domain `localhost:41435`) with pages of the content type `Heartwood.IntranetPage` (text fields `Title` and `Summary`, rich text field `Body`). The script `examples/LuceneSuite/seed/intranet.py` creates them through Heartwood's Management API: the channel, the content type and its fields, the type's place at the channel root and under itself, eight pages secured by member role, and the channel's **Home page** setting (**Channel management → Channel settings → Content tree-based routing**), which Kentico serves at `/`. It also creates the reusable content type `Heartwood.StaffDocument` (text fields `Title` and `Summary`, asset field `File` for PDFs) and two documents in the Content hub, each with a PDF the script writes itself: the grievance procedure for `HRAdmin` and the workshop safety checklist for any signed-in member. The script skips what already exists, so running it again changes nothing.

1. Give the demo members a password. It must have at least six characters, with an uppercase letter, a lowercase letter, a digit and a symbol (Identity's default rules). The password is kept in your user secrets, outside the repository:

   ```powershell
   dotnet user-secrets set "Heartwood:DemoMemberPassword" "<password>" --project examples/Heartwood.Intranet
   ```

   Or set the environment variable `Heartwood__DemoMemberPassword`. Without a password the intranet starts, logs a warning saying how to set it, and creates no members.
2. Start the intranet:

   ```powershell
   dotnet run --project examples/Heartwood.Intranet
   ```

   In the Development environment its start creates the member roles `HRAdmin` and `BillingAdmin` and the members below. `Heartwood:SeedIntranetMembers` set to `false` turns the members off. An existing member keeps the password it was created with. Until the `HeartwoodIntranet` channel exists, the intranet creates no index.
3. Start Heartwood, which hosts the admin and the Management API. The API is on only in the Development environment with the `XBYK_MANAGEMENT_SECRET` environment variable set to 32 or more characters.
4. Run the seed script (Python 3) with the same `XBYK_MANAGEMENT_SECRET` in its environment:

   ```powershell
   cd examples/LuceneSuite/seed
   python intranet.py
   ```

   It stops before writing anything, and says to start the intranet first, when the member roles do not exist yet. Keep the intranet running while the script runs, so Kentico's web farm copies the PDF files to it; the intranet reads their text from its own copy.
5. Restart the intranet. Now that the channel exists, its start creates the `HeartwoodIntranet` and `HeartwoodDocuments` indexes and builds them in the background, and rebuilds each on any later start while it is empty.
6. Restart Heartwood. Heartwood reads the list of indexes when it starts, so until it restarts it ignores intranet pages and documents published in its admin.
7. Open `http://localhost:41435` and sign in at `/account/sign-in`.

   The sign-in form takes 5 attempts a minute from one IP address; the sixth gets status 429 and *Too many sign-in attempts. Wait a minute and try again.* Kentico's member store keeps no lockout data, so failed attempts lock no member out.

| Member | Member role | Opens |
|---|---|---|
| `hr.admin` | `HRAdmin` | Public pages, pages and documents for any signed-in member, and pages and documents for `HRAdmin` |
| `billing.admin` | `BillingAdmin` | Public pages, pages and documents for any signed-in member, and pages for `BillingAdmin` |
| `staff` | none | Public pages, and pages and documents for any signed-in member |

A visitor who is not signed in and opens a secured page is sent to sign in; a member whose roles do not open it gets the access denied page (status 403). The search page, `/search`, sends the text to the federated search `Everything` at `/api/search`, which runs the `Intranet` search over the pages and the `Documents` search over the documents with one request, and shows page 1 of each answer in its own section. When an answer has more, its section ends with a link, **More pages** or **More documents**, to that search's own page, `/search/pages` or `/search/documents`, which pages through every result with the Suite's tag helpers and its own Did you mean line. Above the sections the page shows one Did you mean: each search proposes its own correction from the words of the items that member may open, and when the two propose different words the pages search's correction wins, because it comes first in the federated search. Its link searches `/search` again for the corrected text. Each member's hits and result counts come only from the pages and documents that member may open ([Secured content](secured-content)). A document's hit links to its PDF, which Kentico serves only to members the document lets in. `hr.admin` finds the grievance procedure by "mediation panel", words that are only inside its PDF; `staff` does not.

Heartwood registers the intranet's indexing strategies too, because pages and documents are published in its admin. Each site keeps its own copy of the `HeartwoodIntranet` and `HeartwoodDocuments` indexes under its `App_Data` folder. The intranet builds its copy on the first start after the channel exists and rebuilds it while it is empty. After that, a page published in Heartwood's admin reaches the intranet's copy only through Kentico's web farm tasks, so both sites must be running and must register as different web farm servers. Kentico names a server after the machine, so two sites on one machine share a name; the intranet's `appsettings.json` sets `CMSInstanceNameSuffix` to `Intranet`, which makes its server `<machine>_Intranet`. To rebuild one of the intranet's copies, stop the intranet, delete `examples/Heartwood.Intranet/App_Data/LuceneSearch/HeartwoodIntranet` (or `HeartwoodDocuments`) and start it again.

### Related pages

- [Example store scenarios](example-store-scenarios)
- [Getting started](getting-started)
- [Custom search code](custom-search-code)
- [Widgets](widgets)
- [Demo search history](demo-data)
