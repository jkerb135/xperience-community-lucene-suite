---
title: Example store scenarios
parent: Developers
nav_order: 25
---

# Example store scenarios

Each feature the [example store](example-store) shows, scenario by scenario: where it lives in the code, what to try and what you see.

## Global autocomplete

The header search box runs on the Suite's [autocomplete](autocomplete). `wwwroot/js/heartwood-search.js` holds only Heartwood's renderers and one `createAutocomplete` call with three sources; the Suite does the combobox, the requests, the tracking, the click beacons and the recent-search storage. On screens at least 56rem wide the list has two columns (`wwwroot/css/heartwood.css`); on narrower screens they stack.

| Left column | Right column |
|---|---|
| **Recent searches:** the visitor's last 5 searches from this browser, newest first, shown as soon as the empty box gets focus and narrowed to those that start with the typed text. The last line, **Clear recent searches**, removes them. | **Shop:** product previews with image, name, category and price (hits of type `Heartwood.ProductPage`). |
| **Searches:** past searches that start with the typed text, then past searches in which a later word starts with it (`bow` also lists `ironbark 5/8" bowl gouge`), in the order of [Query suggestions › Matching and order](suggestions#matching-and-order), from the Suite's suggest endpoint (`/lucenesuite/suggest?index=Heartwood&q=…`, mapped with `MapLuceneSuiteSuggestions`; [Suggestions and Did you mean UI › Serve suggestions from an endpoint](suggestions-ui#serve-suggestions-from-an-endpoint)), so the [suggestion privacy](configuration#suggestion-privacy) settings and blocked suggestions apply. At most 4 are listed. | **Pages:** every other hit, such as journal articles, with name, summary and type. |

Searches and previews appear once two characters are typed. In both query groups the typed part is bold and the completion plain; a past search matched at a later word is all plain. When the type-ahead finds nothing but has a correction, the right column shows one line, "Did you mean gouge?", instead.

Heartwood lists recent searches for every visitor; it has no consent check. A site that needs one adds the source only after agreement: [Autocomplete › Recent searches and consent](autocomplete#recent-searches-and-consent).

The previews come from `/api/autocomplete` (`HeartwoodSearches.HeaderApiPath`), a [type-ahead endpoint](search-endpoint#type-ahead) on the store's search definition, mapped in `Program.cs`. One request fills both Shop and Pages: the source splits the hits by type with its `groups` option.

```csharp
app.MapLuceneSuiteSearch(HeartwoodSearches.HeaderApiPath, HeartwoodSearches.Store, o =>
{
    o.PageSize = 6;
    o.UseTypeAhead(HeartwoodIndexingStrategy.TitleField);
}).WithName("Header search");
```

- **Prefix matching.** The last typed word also matches the start of a title word, so `gou` lists gouges. The search page matches words as typed: `/search?q=gou` does not find them.
- **Tuning.** The endpoint runs the site's search service, so rules, synonyms, typo tolerance and the example's [search tuning](#search-tuning) apply, and so do the [future-article filter](#hiding-future-articles) and the [stock demotion](#out-of-stock-products-rank-lower).
- **Cards.** Each hit's `data` comes from the store's projectors: products from the [product projector](#product-projector) (`Category` is the product's first category) and journal articles from the [Listing card projector](#listing-card-schema) (`Type` labels the hit). The renderers build each preview with DOM APIs from the JSON, never as markup, inside the link the Suite builds for the hit.
- **Failures.** When the suggest or type-ahead request fails, is rejected or is rate-limited, the other groups are listed alone and the plain search form keeps working.

The layout (`Views/Shared/_Layout.cshtml`) loads the Suite widgets' stylesheet and scripts with `<lucene-suite-styles />` and `<lucene-suite-scripts />`, and the site sets `AssetsInLayout` ([Server components › Load them from the layout](components#load-them-from-the-layout)). It passes the paths to the script on the form: `data-hw-autocomplete` (the type-ahead endpoint), `data-hw-suggest` and `data-hw-index` (the suggest endpoint and the index), and `data-hw-events` (the Suite's events URL). The form submits to the path in the `Heartwood:SearchPath` setting of `appsettings.json`, `/search` by default. Any of `/search`, `/search/mvc`, `/search/tag-helpers`, `/search/htmx` and `/search/js` works, and each continues the header's search: the four server-rendered pages read `sid`, `seq` and `submit` on the server ([Server components › Declare a search](components#declare-a-search)), and `/search/js` continues it in the browser ([A search handed over in the URL](javascript#a-search-handed-over-in-the-url)). To try it with `/search/js`, set `"Heartwood": { "SearchPath": "/search/js" }` and restart the site.

![The header autocomplete after typing "bow": Searches on the left, Shop previews with image and price, then Pages, on the right](assets/images/example-store/autocomplete-desktop.png)

![The header autocomplete on a phone after typing "bow": Searches, Shop and Pages stacked in one column](assets/images/example-store/autocomplete-mobile.png)

### Header search analytics

The header box records its search through the Suite's autocomplete ([Autocomplete › What the box records](autocomplete#what-the-box-records)); `heartwood-search.js` has no tracking code of its own:

- **Type-ahead steps.** Each `/api/autocomplete` request carries the box's `sid` and `seq`, and the endpoint records it as a step of that search under **Header search**, never as its submit ([Search endpoint › What is recorded](search-endpoint#what-is-recorded)). Suggestion requests carry nothing, and recent searches never leave the browser.
- **Submit on the search page.** Enter, the Search button, a chosen suggestion or a chosen recent search submits the form with `sid`, `seq` and `submit=1`, so the search page records its search as the submit of the header's search.
- **Preview clicks.** A product or page preview chosen with the mouse or with Down and Enter sends one click beacon for the header's search at the hit's position, and the page opens with `sr` in its URL.
- **Did you mean.** "Did you mean gouge?" opens the search page with `q=gouge` and `dym` set to the search that offered it, so the correction is credited ([Did you mean](#did-you-mean)).

| Do | What Search reports count |
|---|---|
| Type `gou`, then `gouge`, press Enter | One search for `gouge`, submitted: two type-ahead steps and the search page's submit, with one search id. It counts under the source **Header search**, because a search takes the source of its first step ([Search endpoint › Tracking](search-endpoint#tracking)) |
| Type `chuck` and choose the Talon 4-Jaw Scroll Chuck | One search for `chuck` with a click at the product's position |
| Type `gogue` and choose "Did you mean gouge?" | A search for `gogue` that showed a correction, then a search for `gouge` that accepted it |
| Search `lathe`, then focus the empty box | `lathe` is first under **Recent searches**. Nothing about the list is recorded |

Whether a request is recorded follows the endpoint's rules ([Search endpoint › Tracking](search-endpoint#tracking)): bots, prefetches, cross-site requests, preview and a site with analytics turned off get the list without recording. Without the settings endpoint the box sends no `sid` and `seq`, so it works and records nothing.

## Search tuning

The repository holds a curated set of tuning, restored with the database. Each item shows one feature; search for the word in the first column to see it.

| Search | Tuning | What you see |
|---|---|---|
| `gift` | Rule: pin the Diamond Hone Set at position 1 when the query contains "gift" | The Diamond Hone Set first |
| any | Rule with no condition: hide the Hook-and-Loop Sanding Kit | The kit never appears, even for `sanding` |
| `bowl` | Rule: boost Brand = Ironbark Tool Co. by 50 | Ironbark products first |
| `lathe` | Rule: bury Type = Journal by 40 | Products above journal articles |
| `burl` | Rule scheduled to start on 2099-01-01: pin the Maple Burl Cap | No pin yet; the Rules listing shows it as Scheduled |
| `gouge` | Rule with custom data `{"banner":"Free sharpening with every gouge"}` | The banner "Free sharpening with every gouge" above the result count ([Rule output on results](#rule-output-on-results)) |
| filter Brand = Copperleaf Finishing | Rule with a facet condition: pin the Walnut Oil Finish | The Walnut Oil Finish first |
| `billet` | Two-way synonym blank ↔ billet | Turning blanks |
| `finish` | One-way synonym finish → oil, wax | Oil and wax finishes |
| type `tha` in the header box | Blocked suggestion "that" (exact query) | "lidded boxes that fit with a pop" but not the stray word "that" |

![The widgets page after searching "finish": "Also searched: oil, wax" above "6 results for “finish”", with the wax and oil finishes first](assets/images/example-store/search-tuning-finish-desktop.png)

The stopword set "English" is the admin's English preset: the same 33 words as Lucene's built-in English stopword list, so results do not change; the words it leaves out are listed on the results page (see [Rule output on results](#rule-output-on-results)). Index settings set the field weights to Title 3, Body 1. Change any of these in the admin under **Digital marketing › Site search › Indexes › Heartwood**; with Continuous Integration on ([turn it on](example-store#restore-the-example-database)), each save rewrites its file in `App_Data/CIRepository`, and a delete removes it.

## Rule output on results

Every search response says what the tuning did. `RuleOutputView.From` in `Features/Search/RuleOutputView.cs` reads it from the declared search's page model, and `Views/Search/_RuleOutput.cshtml` shows it above the result count on the widgets, MVC and htmx interfaces; on the widgets page through Heartwood's override of the Suite's rule output view ([The widgets interface](example-store#the-widgets-interface)). The [JavaScript interface](example-store#the-javascript-interface) shows the same lines from the endpoint's `rules`, and [the tag helpers interface](example-store#the-tag-helpers-interface) from its search root's data ([Search endpoint › Rule output](search-endpoint#rule-output)). How to read these fields: [Custom search code › Reading rule output](custom-search-code#reading-rule-output).

| Try | What you see | From |
|---|---|---|
| `/search/mvc?q=gouge` | The banner "Free sharpening with every gouge" | The gouge rule's custom data `{"banner":"…"}` (`UserData`) |
| `/search/mvc?q=finish` | "Also searched: oil, wax" | The one-way synonym finish → oil, wax (`AppliedSynonyms`) |
| `/search/mvc?q=the bowl` | "Ignored: the" | The English stopword set (`RemovedStopwords`) |
| `/search/mvc?q=bowl` | None of these lines | |
| `/search?q=gouge` | The same banner, on the widgets page | The Suite's rule output component, rendered through Heartwood's `Views/Shared/LuceneSuite/RuleOutput.cshtml` |

![The widgets page after searching "gouge": the banner "Free sharpening with every gouge" above "3 results for “gouge”"](assets/images/example-store/rule-output-gouge-desktop.png)

Custom data that is not a JSON object with a non-blank string `banner` is skipped.

## A rule built from code

Heartwood adds a rule condition and a rule action of its own, and creates one rule with them from code. Both live in `Features/Search/Rules/`, each class beside its settings class; their names, descriptions and settings labels are in `Resources/HeartwoodAdminResources.resx`.

| Type | Identifier | Settings | What it does |
|---|---|---|---|
| Condition **Seasonal sale** (`SeasonalSaleCondition`) | `Heartwood.SeasonalSale` | **From month** and **To month**, 1 to 12; **Sale name**, required | Matches while the current month (UTC, from `TimeProvider`) is in the range. A range whose last month comes before its first runs over the new year: 12 to 2 matches in December, January and February |
| Action **Feature a brand** (`FeatureBrandAction`) | `Heartwood.FeatureBrand` | **Brand**, a drop-down of the five brands (`BrandOptions`); **Strength**, 1 to 100 | Boosts the products whose `Brand` field is the chosen brand, like a built-in boost |

Each is registered with an assembly attribute at the top of its file ([Rules in code › Custom rule types](rules-in-code#custom-rule-types) walks through both files):

```csharp
[assembly: RegisterRuleCondition<SeasonalSaleCondition>(SeasonalSaleCondition.Identifier, "{$heartwood.rules.seasonalsale.name$}",
    Description = "{$heartwood.rules.seasonalsale.description$}", IconName = Icons.Calendar)]
```

On startup, `WinterSaleRuleSeeder` creates the rule **Winter workshop sale: feature Ironbark** through `ISuiteRuleService` ([Rules in code › Create a rule on startup](rules-in-code#create-a-rule-on-startup)) when no rule has its fixed GUID: *Seasonal sale* from 12 to 2 and query text contains `chisel`, both required, with the action *Feature a brand* Ironbark Tool Co. at strength 40. It only creates the rule. An editor's later changes stay, and a deleted rule comes back on the next start. The rule is data in the database, not part of the repository.

| Where | Do | What you see |
|---|---|---|
| Admin › **Site search** › **Heartwood** › **Rules** | Find *Winter workshop sale: feature Ironbark* | Conditions *Query contains 'chisel' +1*, actions *Feature a brand* |
| The rule | Open it | Under **Conditions**, one group that needs all of them: a *Query text* card with *contains* `chisel`, then a *Seasonal sale* card with **From month** 12, **To month** 2 and **Sale name** *Winter workshop sale* (a group stores the built-in conditions first); under **Actions**, a *Feature a brand* card with **Brand** *Ironbark Tool Co.* and **Strength** 40. A month of 13 or an empty sale name is refused at its field on **Save** |
| **Query tester** | `chisel`, from December to February | **Rules: 1**, with the chip *Winter workshop sale: feature Ironbark* · *Feature a brand*. Turn off **Apply rules** under **Search settings** → **Search steps** and select **Apply** to see the Ironbark 1" Oval Skew's score fall back |
| `/search?q=chisel` | Search, from December to February | The Ironbark 1" Oval Skew ranks higher than without the rule; nothing on the page says a rule moved it. From March to November the rule does not fire |

## An A/B test of a ranking method

Heartwood registers a ranking method of its own, **Titles first** (`TitleFirstRankingMethod` in `Features/Search/Ranking/`, identifier `Heartwood.TitleFirst`). It keeps the standard ranking's query and adds a strong bonus for each of the visitor's words found in the title, so results whose title matches rank above results that match only in their text. It finds the same results as the standard ranking, only in another order. Its name and description are in `Resources/HeartwoodAdminResources.resx`, and it is registered with an assembly attribute at the top of its file:

```csharp
[assembly: RegisterRankingMethod<TitleFirstRankingMethod>(TitleFirstRankingMethod.Identifier, "{$heartwood.ranking.titlefirst.name$}",
    Description = "{$heartwood.ranking.titlefirst.description$}", IconName = Icons.ArrowUp)]
```

An A/B test variant can pick it under **Ranking method**, and so can the index itself under **Index settings** › **Ranking method**. How marketers run a test is described in [A/B tests](ab-tests), and how a ranking method is written in [Ranking methods](ranking-methods). The index's field weights already rank Title 3 to Body 1, so single words change little. The method shows on two-word searches where the words match different titles.

### The demo test

In Development, `DemoTestSeeder` (`Features/Search/AbTesting/`) creates the stopped test **Demo: titles first** on startup, with sample results, so its **Results** page has numbers to show without two weeks of traffic. The control and variant B *Titles first* each get 50% of the traffic. The test started 21 days before the first start of the site, ran 14 days and was stopped without applying a variant. Its description says the results are sample data. The seeder writes only what is missing, by the test's fixed GUID: an existing test and existing daily rows are never changed, and a deleted demo test comes back on the next start. Set `Heartwood:SeedDemoTests` to `false` in `appsettings.json` to turn it off; outside Development it never runs.

| Where | What you see |
|---|---|
| Admin › **Site search** › **Heartwood** › **A/B tests** | *Demo: titles first*, Stopped, with its start and end dates |
| The test › **Results** | The heading *Demo: titles first* and "Ran … to … (UTC) · Stopped on … without applying a variant." The sample card shows **Enough searches** and **7 full days reached** |
| **Variants compared with the control**, variant B *Titles first* | About 1,100 searches on each side. **Click-through rate** 31.0% against 36.0%: *Significantly higher*. **No-result rate** 6.0% against 5.8%: *No significant difference*. **Conversion rate**: *Too few conversions to compare*, because the control has only 6 searches with a conversion. **Avg. click position** 2.6 against 1.9, not tested |
| **End the test** | **Apply variant B "Titles first"**. Applying it sets the Heartwood index's **Ranking method** to *Titles first* for every visitor; set it back to *Standard ranking* under **Index settings** to undo it |

### Run a live test

| Step | Do | What you see |
|---|---|---|
| 1. Create | **A/B tests** › **New test**: name *Titles first*, control 50%, variant B 50% with **Ranking method** *Titles first*. **Save** | "Test created." The test is a Draft |
| 2. View as variant | On variant B, **View as variant B**, then search `skew sharpening` | The query tester opens in **Compare**, searching as the test's variant B: **Applied filters:** shows *Variant: B (Titles first)*. The control lists the Ironbark 1" Oval Skew first; variant B lists "Sharpening a bowl gouge on a jig" first. `pen blank` shows a second change: the Pen Mandrel Kit first for the control, the Maple Bowl Blank 10" first for variant B |
| 3. Start | **Start test**, and confirm | "Test started." Only one test runs on an index at a time; the stopped demo test does not count |
| 4. Search as two visitors | Open `/search?q=skew+sharpening` in two private browser windows, and click a result in each | Each window gets a variant at random, kept in the `lucenesuite.test` cookie (its value ends in `.control` or `.b`); open new windows until each variant has one. A visitor gets a variant only after allowing cookies at the **Visitor** level or higher (the Suite's default, `LuceneSuite:Tests:CookieLevel`) |
| 5. Read the results | The next day, after the daily counts run (02:05 to 02:20 UTC by default), open **Results** | The searches and clicks of both windows. Each rate reads *Not enough data yet* until the control and the variant have 1,000 searches each and the test has run 7 full days |
| 6. Stop or apply | **Stop test**, or on **Results** **Apply variant B "Titles first"** | Stop: "Test stopped."; everyone searches with the index as it is, and the results stay. Apply: the index's **Ranking method** becomes *Titles first* for every visitor, and the test is marked Applied |

## Hiding future articles

`PublishedArticles` (`Features/Search/Setup/PublishedArticles.cs`) is an [access filter](custom-search-code#decide-what-visitors-may-see) registered for both stores' indexes, `Heartwood` and `HeartwoodUK`. It shows products, which have no date, and articles whose `Published` date is today or earlier (UTC):

```csharp
access.AnyOf(any => any
    .Field(HeartwoodIndexingStrategy.TypeField, HeartwoodIndexingStrategy.ProductType)
    .Range(nameof(HeartwoodDocument.Published), null, endOfToday));
```

The American store's journal article "Winter projects" is dated 2027-01-15. The British store has no article dated ahead; its query tester shows the same rule.

| Try | What you see |
|---|---|
| `/search/mvc?q=winter` | No results, and neither the suggestions nor Did you mean offer a word only the article holds |
| `/journal` | 12 articles; "Winter projects" is not listed |
| `/search/filters?section=Product` | All 23 products |
| Admin › Site search › Heartwood › query tester, `winter` | No results. The **Access** step reads *Access: 1*; select it to see the rule |
| There, **Search settings** › **Access filters**: set **Published to** to 2027-01-31 and **Apply** | "Winter projects", and the chip *Assumed access: Published up to 2027-01-31* |

The article appears by itself on 2027-01-15, without a rebuild: the filter is applied at search time. With embeddings on, it is found by its words from that day, and by its meaning once it is indexed again ([Documents that are not embedded](#documents-that-are-not-embedded)).

### Out-of-stock products rank lower

`HeartwoodSearchService` (`Features/Search/Setup/HeartwoodSearchService.cs`) overrides the `BuildQuery` [service hook](custom-search-code#customize-the-suites-search). It wraps the Suite's query in a `BoostingQuery` that multiplies the score of out-of-stock products (`InStock` = `false`) by 0.2, so they rank below in-stock products with similar text. It is a demotion, not a strict order: for `maple` and `jaw` the out-of-stock product ranks below the in-stock one, but for `wheel` the out-of-stock CBN Wheel 180 Grit still ranks first, as the only strong title match. Journal articles have no `InStock` field and keep their scores. Prefix matching while typing comes from the header's [type-ahead endpoint](#global-autocomplete), not from this hook.

## Registered filters

Three pages run a [registered-filter search](registered-filters): the definitions are in `Features/Search/Setup/HeartwoodSearches.cs`. `FilterSearch.Run` in `Features/Search/FilterSearch.cs` binds the query string, runs the search with analytics off (browsing a category is not a search) in the page's language, and builds the filter panel from `Describe`. Code that runs a bound search itself sets the language on the request, as the Suite's own components do for theirs ([Localization › Where the language comes from](localization#where-the-language-comes-from)):

```csharp
var bound = binder.Bind(definition, values, baseRequest with { TrackAnalytics = false, PageSize = PageSize, LanguageName = baseRequest.LanguageName ?? (language.Get() is { Length: > 0 } name ? name : null) });
```

`language` is Kentico's `IPreferredLanguageRetriever`, so `/de/journal` lists the German articles only and `/journal` the English ones. Every filter link comes from `StateWith` or `StateToggled`. `Views/Shared/_FilterResults.cshtml` renders the panel and the results.

![The German turning blanks page with the Burlwood Works brand chosen: German headings, filter labels and prices, and "2 Ergebnisse"](assets/images/example-store/german-shop-desktop.png)

### Labels and the filter panel

Each definition declares its headings and sort labels next to its filters ([Registered filters › Labels](registered-filters#labels)). The end of the `Shop` definition (reduced):

```csharp
.Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
    .Option("price", nameof(HeartwoodDocument.Price), label: "Price: low to high")
    .Option("price-desc", nameof(HeartwoodDocument.Price), descending: true, label: "Price: high to low"))
// …
.Label(CategoryFilter, "Category")
.Label("brand", "Brand")
.Label("price", "Price")
.Label("in-stock", "Availability")
.Label("new", "New arrivals")
.Label("sort", "Sort")
.Label("project", "Project"));
```

`FilterSearch.Run` passes the manifest `Describe` returns through `LuceneSuiteText.Filters`, which puts the headings and sort labels in the page's language ([Localization › Translate your labels](localization#translate-your-labels)), and passes the store's own choices labeled in the same language ([Localization › The store's own text](localization#the-stores-own-text)):

```csharp
var panel = FilterPanelView.Build(bound, strings.Filters(bound, binder.Describe(bound, response)).Where(entry => entry.Visible),
    HeartwoodSearches.Presets(storeStrings), path, bound.Request.Query, fixedFilter);
```

`FilterPanelView.Build` in `Features/Search/FilterPanel.cs` reads everything else from that manifest:

- the group heading from `Label`;
- facet values, counts and selection from `Options`, each linked with `StateToggled`;
- sort choices from `Options`, each linked with `StateWith`. "Best match" (relevance order, value empty) is shown only when the search has query text, because without text there is nothing to rank by;
- price, date and year presets, "In stock only" and "Added in the last 90 days" from `HeartwoodSearches.Presets(storeStrings)`, which take the place of a filter's options. The `in-stock` Boolean filter's own option is labeled with its heading, "Availability", so the preset keeps the panel's "In stock only";
- chosen SKUs from the bound state, each with a link that removes it.

### Shop category pages

Every page under `/shop` (for example `/shop/turning-tools`) uses the `Shop` definition: brand, price, a price sort, and the page's own category. Its filters (reduced: the stock and new-arrival filters are in [Stock, SKU and new arrivals](#stock-sku-and-new-arrivals)):

```csharp
.Filter<FacetFilter>(CategoryFilter, d => d.Category)
.Filter<FacetFilter>("brand", d => d.Brand)
.Filter<RangeFilter>("price", d => d.Price, new RangeFilterProperties { Min = 0, Max = 5000 })
// …
.Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
    .Option("price", nameof(HeartwoodDocument.Price), label: "Price: low to high")
    .Option("price-desc", nameof(HeartwoodDocument.Price), descending: true, label: "Price: high to low"))
// Project types (bowls, pens…) only help where products are made for a project.
.AppliesWhen(AnyOf(CategoryFilter, "Turning Tools", "Turning Blanks"), tools => tools
    .Filter<FacetFilter>("project", d => d.Projects))
```

The controller adds the page's category as the `category` value and drops any `category` the URL sends, so the URL cannot change it. Links leave it out too.

| Try | What you see |
|---|---|
| `/shop/turning-tools` | 4 products; Brand, Price, Sort and Project filters |
| `/shop/chucks-faceplates` | No Project filter: the `AppliesWhen` condition does not hold |
| `/shop/turning-tools?sort=price-desc` | Most expensive first |
| `/shop/turning-tools?price=..50` | "Nothing matches these filters" with a link that clears them |
| `/shop/turning-tools?price=abc&category=Sharpening` | The unfiltered turning tools: values that do not bind are ignored |

![The Turning Tools page with the $50 – $150 price chosen: Clear all filters, Brand and Price on the left, 4 results on the right](assets/images/example-store/shop-category-desktop.png)

![The Turning Tools page on a phone with the Filters disclosure open, showing "Filters (2 selected)" and Clear all filters](assets/images/example-store/shop-category-mobile.png)

### Stock, SKU and new arrivals

Products have two more fields: **In stock** (a check box) and **Added on** (a date). Heartwood indexes them with the SKU and filters on them with the three remaining shipped filter types (`Features/Search/Setup/HeartwoodSearches.cs`, reduced to those lines; the comments name the definitions):

```csharp
// Shop: category pages
.Filter<BooleanFilter>("in-stock", d => d.InStock)
.Filter<CustomFilter>("new", new CustomFilterProperties { Apply = NewArrivals })

// Store: the filter search's product group
.ForContentTypes([ProductPage.CONTENT_TYPE_NAME], products => products
    // …
    .Filter<TermFilter>(SkuFilter, d => d.Sku))
```

- **In stock only** (`BooleanFilter`) keeps products whose `InStock` is true. Out-of-stock products are still listed without it, and their page says "Out of stock".
- **New arrivals** (`CustomFilter`) keeps products added in the last 90 days. A `RangeFilter` takes its bounds from the URL; this cutoff moves with today's date, so `NewArrivals` computes it on every search from the application's clock (`CustomFilterContext.TimeProvider`, see [Registered filters › Custom filters](registered-filters#custom-filters)) and returns a `LongRange` on `AddedOn`.
- **SKU** (`TermFilter`) matches exact SKUs, any of them. Nothing on the page lists SKUs: a link with `sku` values shows the chosen ones in the filter panel, each with a link that removes it. The [wishlist](#wishlist-and-conversions) uses the same filter through the store endpoint.

The newest products were added between 2026-09-30 and 2026-12-01. New arrivals lists fewer of them as those dates pass the 90-day mark, and none after 2027-03-01, until the dates are changed in the admin.

| Try | What you see |
|---|---|
| `/shop/lathes-accessories?in-stock=true` | 3 of the 4 products: the Stillwater 20" Floor Lathe is out of stock |
| `/shop/turning-tools?new=1` | The Carbide Finisher Set, added 2026-11-20 (until 2027-02-18) |
| `/search/filters?section=Product&sku=HW-LA-302&sku=HW-SH-502` | The two products with those SKUs |
| `/search/filters?section=Product&sku=HW-ZZ-999` | No results |
| `/shop/lathes-accessories?in-stock=maybe` | All 4 products: a value that does not bind is ignored |

### Journal

`/journal` uses the `Journal` definition on the article's publication date (`HeartwoodDocument.Published`). The base request selects `Type = Journal`, and the page sorts newest first unless the URL has a `sort`.

```csharp
.Filter<RangeFilter>("published", d => d.Published)
.Filter<YearFilter>("year", d => d.Published)
.ForSchema(IListingCard.REUSABLE_FIELD_SCHEMA_NAME, cards => cards
    .Filter<FacetFilter>("project", d => d.Projects))
.Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = BestMatch }
    .Option("newest", nameof(HeartwoodDocument.Published), descending: true, label: "Newest first")
    .Option("oldest", nameof(HeartwoodDocument.Published), label: "Oldest first"))
```

`year` is Heartwood's own filter type, `YearFilter` in `Features/Search/Setup/YearFilter.cs`, registered as `Heartwood.Year` ([how to write one](registered-filters#write-your-own-filter-type)). It binds a four-digit year and keeps dates from January 1 up to the next January 1, UTC.

The Project facet is scoped to the [Listing card schema](#listing-card-schema). Product pages and articles both use it, so the facet shows wherever there are results, as it did unscoped.

| Try | What you see |
|---|---|
| `/journal` | 12 articles, newest first |
| `/journal?sort=oldest` | Oldest first |
| `/journal?published=2026-09-01..2026-11-30` | The 6 autumn articles: the maximum, a date alone, keeps all of November 30 |
| `/journal?year=2025` | No articles |

![The journal with Autumn 2026 chosen under Published: 6 results, newest first, with their dates](assets/images/example-store/journal-desktop.png)

![The journal on a phone with Autumn 2026 chosen and the Filters disclosure open: Clear all filters, then Published with Autumn 2026 selected and Clear Published](assets/images/example-store/journal-mobile.png)

### Filter search

`/search/filters` searches products and articles together with the `Store` definition. It is not part of the search page's interface switcher.

```csharp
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
```

The index writer sets `IncludeContentTypeFacet = true` (`Indexing/HeartwoodIndexingStrategy.cs`), so `Describe` can tell which content types are in the results ([how it works](registered-filters#show-only-the-filters-that-can-match)). The search pages show only the declared filters, so none of them lists the content type facet.

| Try | What you see |
|---|---|
| `/search/filters?q=lathe` | Products and articles: Section, Price, Brand, Year and Sort |
| `/search/filters?q=wax` | Only products: no Year filter |
| `/search/filters?section=Journal` | Only articles: no Price or Brand filter |
| `/search/filters?section=Product&year=2026` | The Year filter stays, because it has a value the visitor can clear |

![The filter search after searching "lathe": Section and Price filters on the left, 8 product and journal results](assets/images/example-store/filter-search-desktop.png)

![The filter search on a phone after searching "lathe", with the Filters disclosure open: Section with Product (6) and Journal (2), then the Price presets](assets/images/example-store/filter-search-mobile.png)

## Admin-defined search

`/find-an-article` (**Find an article**, a root-level page after **Search**) searches the journal with *Journal finder*, a search a marketer sets up in the admin ([Searches](searches)). No code declares it: `HeartwoodDocument` is registered for `HeartwoodIndexingStrategy` (`Program.cs`, [Register the document for its indexing strategy](typed-documents#register-the-document-for-its-indexing-strategy)), which is all the editor needs to offer the fields. `Title` and `Summary` carry `Display = true` (`Indexing/HeartwoodDocument.cs`), so the editor offers them as result fields ([Fields in the search editor](typed-documents#fields-in-the-search-editor)). The rule that [hides articles dated in the future](#hiding-future-articles) is a registered access filter, so *Journal finder* applies it without any setup ([Access filtering for searches created in the admin](typed-documents#access-filtering-for-searches-created-in-the-admin)).

How *Journal finder* was made, in **Site search → Indexes → Heartwood → Searches → New search**:

1. **Search:** **Name** `Journal finder`, **Results per page** `6`, **Record searches in Search reports** on.
2. **Results:** **Title field** `Title`, **Link field** `Url`, **Summary field** `Summary`.
3. **Show only:** **Add condition**, **Field** *Type*, **Choose values** → `Journal`. The index also holds products; this keeps them out.
4. **Filters for visitors:** **Add filter** with **Field** *Projects*, **Kind** *List of values* and **Label** `Project`; **Add filter** with **Field** *Published* and **Kind** *Range*, without a label or bounds.
5. **Sort:** **Add sort option** with **Field** *Published*, **Direction** *Descending* and **Label** `Newest first`; another with **Direction** *Ascending* and **Label** `Oldest first`.
6. **Save**.

The page holds the three [Page Builder widgets](widgets#page-builder-widgets), each with **Search** set to `Journal finder`: the search box (label "Search the journal", placeholder "Bowls, sharpening, finishes", **Results page** the page itself), the filters and the results.

The editor named the filters and sort options from their fields: the URL keys are `project` and `published`, and the sort values `published` (Newest first) and `published-2` (Oldest first).

| Try | What you see |
|---|---|
| `/find-an-article?q=bowl` | "5 results for “bowl”", journal articles only; the Project filter lists Bowls (5), Spindles (1) and Pens (1), the Published filter has **From** and **To** dates, and **Sort by** offers Relevance, Newest first and Oldest first |
| `/find-an-article?q=bowl&project=Spindles` | "1 result for “bowl”": *Choosing a first lathe* |
| `/find-an-article?published=2026-09-01..2026-11-30` | "6 results": the autumn articles, the same as choosing those dates in **From** and **To** and selecting **Apply** |
| `/find-an-article?q=bowl&sort=published-2` | The same 5 articles, oldest first: *Food-safe finishes, explained* first, *Your first bowl, start to finish* last. The same as choosing *Oldest first* under **Sort by**, which reloads the page at once: the site sets `SortSubmitsOnChange`, so the filters widget's Sort form has no **Apply** button ([Example store › The widgets interface](example-store#the-widgets-interface)) |
| **Search reports** for Heartwood, **Source** *Journal finder* | The page's searches, recorded under the search's name |
| **Searches** → *Journal finder* → **Preview** | The same results for the unsaved settings, without recording a search |

*Journal finder* and the page are in the example's CI repository (`App_Data/CIRepository/@global/lucenesuite.searchdefinition/` and the `Heartwood` channel's content), so [restoring the example database](example-store#restore-the-example-database) brings both back.

## Wishlist and conversions

A product page has a **Save to wishlist** button. The wishlist lives in the browser only (`localStorage`, no cookie, nothing on the server) and holds at most 20 products, the most one filter reads. Once it holds any, the header shows **Wishlist (n)**, a link to `/wishlist`.

![A product page before saving: the Save to wishlist button under the price and summary, and no Wishlist link in the header](assets/images/example-store/wishlist-product-desktop.png)

![The same product page after saving: the button reads Saved to wishlist and the header shows Wishlist (1)](assets/images/example-store/wishlist-saved-desktop.png)

The wishlist page lists the saved products in the browser. The server cannot list them, so `Views/Wishlist/Index.cshtml` renders a root of the Suite's [JavaScript search core](javascript) and `wwwroot/js/heartwood-wishlist-page.js` has the core ask a [search endpoint](search-endpoint) for them: one request `GET /api/store?section=Product&sku=…&sku=…`, one `sku` value per saved product. The root:

```cshtml
<div data-hw-wishlist-page
     data-lucene-suite-endpoint="@(Context.Request.PathBase + HeartwoodSearches.StoreApiPath)?section=Product"
     data-lucene-suite-filters="@HeartwoodSearches.SkuFilter"
     data-lucene-suite-history="ignore"
     data-lucene-suite-initial="none">
    <p class="hw-results__status" role="status" data-lucene-suite-plugin="heartwood-wishlist-status"></p>
    <div data-lucene-suite-plugin="heartwood-wishlist-hits"></div>
</div>
```

- **`section=Product` is part of the endpoint URL.** The core adds its own keys after it, so every request lists products only. Only `sku` (`HeartwoodSearches.SkuFilter`) is declared.
- **Untracked.** The root has no `data-lucene-suite-events` and the endpoint has `Track` off, so nothing is recorded and the browser console stays quiet ([What is recorded](javascript#what-is-recorded)).
- **`data-lucene-suite-history="ignore"`.** The root never reads or writes the page URL ([URL and history](javascript#url-and-history)): `/wishlist?sku=HW-LA-302` shows only what this browser saved, and the URL never changes.
- **One request, or none.** When the browser holds saved products, the script calls `start(root).refine("sku", saved)`, which sends the only request. With none saved it calls nothing: the root sends no request and the status line shows the empty text.

The status plugin shows "Loading your wishlist…", then "1 saved product" or "n saved products", "Your wishlist is empty." with a link to the shop (nothing saved, or no saved product is still in the catalog), or "Your wishlist could not be loaded. Try again in a moment." The cards come from the Suite's hits plugin ([Render hits](javascript#render-hits)) with the `wishlistCard` renderer of `wwwroot/js/heartwood-cards.js`; their links are plain, without `sr`, because the endpoint does not track.

`Program.cs` maps the endpoint on the `Store` definition:

```csharp
app.MapLuceneSuiteSearch(HeartwoodSearches.StoreApiPath, HeartwoodSearches.Store, o =>
{
    o.Track = false;
    o.PageSize = 20;
});
```

`Track` is off because listing saved products is not a search, so it never appears in Search reports. The page size is 20, the most the wishlist holds, so one page lists them all. `HeartwoodSearches.StoreApiPath` (`/api/store`) holds the path for both the mapping and the view. The view does not build the link from an endpoint name: the Management API in this site maps its endpoint names more than once, so `LinkGenerator.GetPathByName` throws for any name.

| Try | What you see |
|---|---|
| Save two products, then open **Wishlist (2)** | Both products, each linked to its page, with its image, brand, price and "In stock" or "Ships later" |
| Open a saved product, press **Saved to wishlist** to remove it, then reload `/wishlist` | One product |
| Remove every product, then open `/wishlist` | "Your wishlist is empty." with a link to the shop; no request to `/api/store` |
| With an empty wishlist, open `/wishlist?sku=HW-LA-302` | "Your wishlist is empty.": the page ignores search keys in its URL |
| Open `/wishlist` with JavaScript off | A note that the wishlist needs JavaScript, with a link to the shop |
| `/api/store?colour=red` | 400: `colour` is not a parameter of the `Store` definition |
| `/api/store?section=Product&sku=HW-LA-302&sku=HW-SH-502` | JSON with the two products with those SKUs |
| `/api/store?q=lathe` | JSON whose `section` and `brand` filters list their values with counts in `options`, under the labels "Section" and "Brand"; product hits carry product cards, article hits [listing cards](#listing-card-schema) |

![The wishlist page after saving two products: "2 saved products", the Maple Bowl Blank 10" and Ironbark 5/8" Bowl Gouge cards with brand, price and In stock, and Wishlist (2) in the header](assets/images/example-store/wishlist-two-desktop.png)

### Product projector

The store endpoint sends a product card for each product hit, so the wishlist can show the image, price and stock without asking the server again. `Features/Search/Setup/ProductProjector.cs` builds it from the indexed document only, with no extra content queries. The price is written in the culture of the document's language ("$130" in English, "130 $" in German), because the endpoint's route has no language (reduced):

```csharp
public sealed record ProductCard(string? Title, string? Url, string? Image, string? Price, string? Brand, bool InStock, string? Category);

// …
private ProductCard Card(HeartwoodDocument document, SuiteProjectionContext context) => new(
    document.Title,
    context.Link(document.Url),
    context.Link(document.Image),
    document.Price is { } price ? HeartwoodFormat.FormatPrice(price, Culture(document)) : null,
    document.Brand,
    document.InStock == true,
    document.Category.FirstOrDefault());
```

`Program.cs` registers it for the `ProductPage` content type on the Heartwood index ([Search endpoint › Projectors](search-endpoint#projectors)):

```csharp
builder.Services.AddLuceneSuiteProjector<ProductProjector, Heartwood.Models.ProductPage>(HeartwoodIndexingStrategy.IndexName);
```

Article hits get the [Listing card projector](#listing-card-schema). `wishlistCard` in `wwwroot/js/heartwood-cards.js` renders the card with text nodes only and the same panel classes as the search results (`hw-panel__img`, `hw-panel__name`, `hw-panel__meta`, `hw-price`).

Saving also counts as a conversion for the search that led to the product. Search result links carry `sr=<searchId>.<sequence>.<position>` ([Conversions on a later page](analytics-from-code#conversions-on-a-later-page)); `wwwroot/js/heartwood-wishlist.js` reads it from the product page's URL and sends the conversion with `sendConversion` from the Suite's `lucene-suite.js`. The item GUID is the page's web page item GUID, which is the hit's `ItemGuid` in the index (`ProductViewModel.ItemGuid`).

| Do | What is sent |
|---|---|
| Search `floor lathe` on `/search/mvc`, open the first result, press Save | A click (opening the result), then one conversion for position 1 |
| Press the button again, then once more | Nothing: the second press removes the product, and a page view sends at most one conversion |
| Open `/shop/sharpening/varigrind-jig` directly and press Save | Nothing: without `sr` there is no search to credit |

The button is rendered by the script, so the page shows none without JavaScript. Conversions count in [Search reports](search-reports) only within the attribution window, 1 hour after the search by default.

### Listing card schema

Product pages and journal articles share the reusable field schema **Listing card** (code name `ListingCard`). It holds optional overrides for how a page looks in result lists:

| Field | Type | Overrides |
|---|---|---|
| `ListingCardTitle` | Text | The product name or article title |
| `ListingCardSummary` | Long text | The product or article summary |
| `ListingCardImage` | Content items of the reusable type **Image**; the first is used | The product or article image |

The image is a reference to an Image item because Kentico does not allow asset fields in a reusable field schema. Kentico's code generator writes the schema's interface, `IListingCard` in `Models/ReusableFieldSchemas/ListingCard/`, and both page classes implement it.

`Indexing/HeartwoodIndexingStrategy.cs` stores the override in the document when the page sets it, else the type's own field, so no page needs the fields filled in. The overrides change what is stored for display; the searched text stays the type's own. The journal article "Food-safe finishes, explained" has a card summary, so its result shows that summary on every search page and endpoint.

`Features/Search/Setup/ListingCardProjector.cs` sends `title`, `url`, `summary` and `image` from the indexed document. `Program.cs` registers it for the schema ([Search endpoint › Projectors for a reusable field schema](search-endpoint#projectors-for-a-reusable-field-schema)):

```csharp
builder.Services.AddLuceneSuiteSchemaProjector<ListingCardProjector>(HeartwoodIndexingStrategy.IndexName,
    Heartwood.Models.IListingCard.REUSABLE_FIELD_SCHEMA_NAME);
```

Product pages use the schema too, but they keep the product projector: a content type's own projector comes before its schema's. The journal's Project facet is [scoped to the schema](registered-filters#filters-for-a-reusable-field-schema) with `ForSchema`.

| Try | What you see |
|---|---|
| `/api/store?q=oil` | Walnut Oil Finish and Microcrystalline Wax with product cards; "Your first bowl, start to finish" with a listing card holding its own summary and image |
| `/api/store?q=food` | "Food-safe finishes, explained" with a listing card whose `summary` is its card summary, not the article summary; Walnut Oil Finish with a product card |
| `/journal` | The same article lists its card summary; every other summary is unchanged |

## Quick order

`/quick-order` (in the header) takes a SKU and opens its product. The lookup reads the catalog through Kentico's content retriever, not the Lucene index, so the Suite would not see it. `Features/QuickOrder/QuickOrderController.cs` records it with `ISearchEventRecorder` ([Record searches from your own search code](analytics-from-code#record-searches-from-your-own-search-code)):

```csharp
recorder.Record(new SearchRecord
{
    IndexName = HeartwoodIndexingStrategy.IndexName,
    Query = text,
    TotalHits = product is null ? 0 : 1,
    Elapsed = clock.GetElapsedTime(started),
    IsSubmit = true,
});
```

| Try | What you see | Recorded |
|---|---|---|
| `HW-TT-103` (any case, spaces trimmed) | The Carbide Finisher Set page | A search with 1 result |
| `HW-ZZ-999` | "No product has SKU HW-ZZ-999." | A search with 0 results. It counts in the no-result rate; Search reports name it under No results only once it has 5 searches on 2 days ([Queries and "(other)"](search-reports#queries-and-other)) |
| Nothing | "Enter a SKU, for example HW-TT-103." | Nothing |

![Quick order after submitting HW-ZZ-999: "No product has SKU HW-ZZ-999." under the SKU box](assets/images/example-store/quick-order-desktop.png)

Input is cut to 64 characters. The form posts with an antiforgery token. The recorder skips bots and prefetch requests like the Suite's own search; like the search box, the form has no rate limit of its own (the site's rate limiting applies).

## Suggestions on the JavaScript page

The search box on `/search/js` offers past searches in a native `<datalist>` ([Your own suggestions UI](suggestions-ui#your-own-suggestions-ui)). `wwwroot/js/heartwood-search-page.js` calls `fetchSuggestions(url, "Heartwood", q, { signal, lang: pageLanguage(container) })` from the Suite's `lucene-suite-suggest.js` 150 ms after the last keystroke, with the page's language, so the Heartwood index, which holds English and German, offers what visitors searched in that language ([Browser endpoints › Language of the suggestions](endpoints#language-of-the-suggestions)), cancels the previous request, and sets up to 5 options as text. The URL comes from `SuiteSearchPages.SuggestUrl(Context)` (`data-suggest`); without the suggest endpoint the page has no list and sends no request.

| Do | What you see |
|---|---|
| Type `bo` on `/search/js` | The browser's list offers `bowl`, `bowls`, `boxes` and two more past searches |
| Type one character | No request and no list (2 characters minimum) |

## Returning searchers

The rule *Returning searchers: sharpening guide* (priority 5, so it runs before *Gouge searches: free sharpening banner* at 10 and its banner wins) fires for a `gouge` search only when the visitor's contact is in the contact group `HeartwoodSearchers`. It pins the article "Sharpening a bowl gouge on a jig" first and adds the banner "Back again? Our sharpening guide keeps your gouges keen." Every interface of the store gets it, with no setting: the rule reads the current contact's groups itself ([Contact groups](rules-and-synonyms#contact-groups)). No contact is created to read them.

The rule is stored in the repository as written before condition groups (`"contexts":["HeartwoodSearchers"]`); the Suite reads that key as contact groups, and the rule editor shows it as a *Contact group* condition.

| Try | What you see |
|---|---|
| `/search/mvc?q=gouge` as a visitor outside the group | The *Free sharpening with every gouge* banner |
| `/search/mvc?q=gouge` after searching once in this browser, once the group is recalculated | The *Back again? Our sharpening guide keeps your gouges keen.* banner |
| **Query tester** → **Compare**, query `gouge`; **Search settings** → **Left column** → turn on **Apply rules**; **Right column** → **Select contact groups** → tick *Heartwood searchers* → **Apply** (in **Change the visitor for Tuned**) → **Apply** (in **Search settings**) | Tuned's **Fired rules** adds *Returning searchers: sharpening guide · 1 pin, data*; Baseline's does not |

The jig article is the first result for `gouge` either way, so the banner is what tells a member from a visitor.

The contact group *Heartwood searchers* (`HeartwoodSearchers`) is in the repository: **Contact groups** → **Heartwood searchers**, condition *Contact has performed any of the following activities in the last 30 days: Search performed*. Kentico signs the condition with the hash salt in `appsettings.json` (`CMSHashStringSalt`), so it stays valid after a restore; with a different salt it has to be re-signed ([Kentico: Macro signatures](https://docs.kentico.com/documentation/developers-and-admins/configuration/macro-expressions/macro-signatures)). Membership is not restored: open the group and select **Recalculate contact group**. Contacts who searched join it then; a visitor who searches later joins at the next recalculation.

## Page search

`/search` sets its search once, on the page template, and its three widgets follow it ([The page's search](widgets#the-pages-search)). The page is on Heartwood's **Search page** template, whose **Search** is `Store`; the search box, filters and results widgets are each on *Use the page's search*.

| Try | What you see |
|---|---|
| `/search?q=bowl` | The box, filters and results all show the `Store` search, and **Search reports** → **Source** *Store* counts the search once |
| Page Builder on **Search** (**Edit page** first if it is published): the template's configure button in the bottom-left corner → **Search** → *Journal finder* → **Apply**, then **Save** and **Preview** | The preview lists journal articles only, with *Journal finder*'s Project and Published filters: every widget follows the page. Set it back to `Store`, or discard the draft, afterward |
| Page Builder on **Search**: the results widget's configure button → **Search** → `Store`, then the template's **Search** → *Journal finder*, and **Preview** | The results keep `Store` (products and articles) while the filters follow the page. A widget that names a search uses its own; a widget left on *Use the page's search* outside such a page, or on a page naming no search, shows a message in edit mode ([The page's search](widgets#the-pages-search)) |

The template and the page are in the example's CI repository, so [restoring the example database](example-store#restore-the-example-database) brings back the `Store` setting.

## Segments and members

Heartwood has no member sign-in: no visitor is ever a member, so member rules and the *Signed-in members* segment never match a real search. The example shows them with seeded data and the query tester's [Assume visitor](rules-and-synonyms#assume-visitor) instead.

In Development, `DemoSegmentSeeder` (`Features/Search/Segments/`) and `WoodturnersRuleSeeder` (`Features/Search/Rules/`) create on startup what is missing of the following; set `Heartwood:SeedDemoSegments` to `false` in `appsettings.json` to turn them off:

- **Report segments** *Signed-in members* (*Signed-in member*) and *Heartwood searchers* (*Contact group: HeartwoodSearchers*), enabled, **Recorded since** 28 days before the first start. Their history for those 28 days is a fixed share of the store's own daily counts: a fifth for *Signed-in members* and 35 % for *Heartwood searchers*, rounded down for each query and day, so a query with few searches on a day drops out of the segment. It is counts only, copied from the all-searches rows; no visitor data. A segment's history is written once, while it has none, so [seed the demo history](demo-data) first, or restart the site after seeding it. *Heartwood searchers* also counts real searches from then on, for contacts in the group.
- **Member role** `Woodturners` and the rule *Members who turn wood see the turning tools banner*: a *Member is in role: Woodturners* condition and the banner "For woodturners: bowl gouges and spindle tools in the turning shop."

Nothing is created in other environments. An existing segment, role or rule is never changed; a deleted one comes back on the next start.

| Try | What you see |
|---|---|
| **Site search → Segments** | *Heartwood searchers* and *Signed-in members*, enabled, with **Recorded since (UTC)** 28 days back |
| **Search reports** → **Segment** *Signed-in members*, period **7 days** | The tiles, chart and search terms at no more than a fifth of **All searches**; search terms with fewer than 5 searches in the period count under *(other)* ([Segments](segments#read-a-segments-numbers)); *Recorded since …* under the choice and no gap note ([Search reports › Segment](search-reports#segment)) |
| The same, period **30 days** (it starts before the 28 seeded days) | The note *Days before … have no data for this segment: it started counting searches that day.* |
| **Search reports** → **Segment** *Heartwood searchers* → **Fix these first** | Findings counted from that segment's searches only; fewer queries reach the 20 searches a finding needs ([Insights](insights)) |
| **Query tester**, query `bowl` | The **Rules** step does not list *Members who turn wood see the turning tools banner*: the admin's own search is never a member |
| **Query tester** → **Search settings** → **Assumed conditions** → **Select conditions** → **Assume a condition** → *Member is in role* → *Woodturners* → **Apply** (in **Change the assumed conditions**) → **Apply** (in **Search settings**) | The **Rules** step lists *Members who turn wood see the turning tools banner* among the fired rules |
| The same with *Signed-in member* assumed instead | The rule does not fire: a signed-in member without the role |
| **Query tester** → **Compare** → **Search settings**: under **Left column**, turn on **Apply rules**; under **Right column**, **Select conditions** → **Assume a condition** → *Member is in role* → *Woodturners* → **Apply** (in **Change the assumed conditions for Tuned**) → **Apply** (in **Search settings**) | Only Tuned's fired rules list the Woodturners rule |

## Search editor role

The **Search editor** role (`HeartwoodSearchEditor`) holds:

| Application | Permissions |
|---|---|
| Site search | View; Manage rules; Manage synonyms, stopwords and suggestions |
| Contact groups | View, so the rule editor lists contact groups by name on a *Contact group* condition |

![The Permissions page of the Search editor role in Role management: Site search allows View, Manage rules and "Manage synonyms, stopwords and suggestions", and Contact groups allows View](assets/images/admin/search-editor-role.png)

It does not hold **Manage index settings** or **Manage searches**: field weights, tuning values and the [searches](searches) stay with administrators. A user with only this role opens reports and the query tester, edits rules, synonyms, suggestions and blocked suggestions, and sees Index settings and Searches read-only.

No user is in the repository, because a user file carries a password hash. To try the role, sign in as an administrator, create a user in **Users**, and select **Search editor** in its **Roles**.

## Try it in the admin

Sign in to `/admin` and open **Site search** → **Heartwood**. Each row is one feature with the example's data; nothing in it saves anything unless the row says so.

| Where | Do | What you see |
|---|---|---|
| **Rules** → *Returning searchers: sharpening guide* | Change **Priority** and select **Save** | *Rule saved.* If you [turned on Continuous Integration](example-store#restore-the-example-database), the change is written to the repository file of the rule at once |
| **Development** → **Event log** | Filter by source `LuceneSuite` | A `RULE_UPDATE` entry with the signed-in user, the index and the rule name ([audit trail](rules-and-synonyms#authoring-in-the-admin)) |
| **Search reports** → **Fix these first** | Read the card, then **Show all insights** | Findings grouped as *No results*, *Results not clicked* and *Got worse*, from the example's search history; `steay`, `stedy`, `stady` and `seady` are misspellings of `steady` ([Insights](insights)) |
| **Search reports** → any finding or query row | **Create rule for "…"** | A new rule with a *Query text* condition *Is* and the query, not saved until **Save** |
| **Search reports** → **Top clicked items** | **Pin "Steady Rest" in a new rule** | A new rule with *Steady Rest* on the **Pin** card at position 1 and no conditions, not saved until **Save** |
| **Query tester** | `gogue bowel`, then **Search settings** → **Search steps** → turn on **Apply typo tolerance** → **Apply** | Off: 0 results and *Did you mean gouge bowl?*. On: 11 results, and the **Corrections: 2** step lists `gogue → gouge`, `bowel → bowl`, and a note that typo tolerance is off for this index ([Typo tolerance](rules-and-synonyms#typo-tolerance)) |
| **Query tester** → **Developer filters** | `bowl`; **Add filter**: field `Price`, condition *between*, type *Double*, from `0` to `50`; **Apply** | 11 results become 1: *Maple Bowl Blank 10"* |
| **Query tester** → **Compare** | See [Returning searchers](#returning-searchers) | The simulated visitor's contact groups change which rules fire |

Typo tolerance stays off in **Index settings** on purpose, so the Did you mean examples keep working; the tester's switch previews it without saving.

### One language at a time

The Heartwood index holds English (*English*) and German (*Deutsch*) documents, and every search is recorded in the language of the page it was made on: `/search` in English, `/de/search` in German. The [demo history](demo-data) gives each seeded search the language of the document its text comes from, so the German searches follow the share of German documents.

| Where | Do | What you see |
|---|---|---|
| **Search reports** | **Language** → *Deutsch* | The tiles, the trend, **Fix these first**, **Search terms** and **Top clicked items** count only the searches made on German pages; **All languages** counts every search again ([Search reports › Language](search-reports#language)) |
| **Search reports**, with **Language** *Deutsch* → any query row | **Open "…" in the query tester** | The query tester searches the query in German, as a visitor of `/de/search` does: **Applied filters:** shows *Language: Deutsch* |
| **Query tester** | `rohling`, then **Search settings** → **Language** → *English* → **Apply** | *All languages* finds the German *Schwarznuss-Rohling*; *English* finds nothing, as on `/search` ([Rules and synonyms › Test in one language](rules-and-synonyms#test-in-one-language)) |
| **Searches** → *Journal finder* → **Preview** | **Language** → *Deutsch* | Only the German journal articles, as `/de/journal` lists them |

History seeded or recorded before searches kept their language has none. **Search reports** then lists it as **No language recorded**, and shows no **Language** choice while it is the only choice.

### Suggestions added in the admin

The Heartwood index has three suggestions of its own, in **Suggestions**:

| Order | Text | Language | Why |
|---|---|---|---|
| 1 | `steady rest` | Every language | A tool every turner looks for, offered on English and German pages |
| 2 | `maple bowl blank` | English | Offered on English pages only |
| 3 | `schwarznuss-rohling` | Deutsch | Offered on German pages only |

They are not in the repository. To add them, open **Site search** → **Heartwood** → **Suggestions** as a user with **Manage synonyms, stopwords and suggestions**, select **Add suggestion** for each row in the order of the table, and save ([Managing suggestions in the admin](suggestions#managing-suggestions-in-the-admin)).

| Where | Do | What you see |
|---|---|---|
| `/search` | Type `st` in the header search box | `steady rest` first, above the popular searches that start with `st` |
| `/search` | Type `ma` | `maple bowl blank` first |
| `/de/search` | Type `sch`, then `st` | `schwarznuss-rohling`, then `steady rest`, each first; `maple bowl blank` never appears on German pages |
| **Suggestions** | **Move up** on `schwarznuss-rohling` | It is second, `maple bowl blank` third; the storefront follows within 60 seconds |
| **Blocked suggestions** | **Block suggestion** `steady rest`, **Exact query** | **Suggestions** shows **Blocked** in its **Status**, and the storefront stops offering it. Delete the entry to undo |
| **Search reports** → **Search terms** → any query row | **Add as suggestion** | **Add suggestion** with the query in **Text**, not saved until **Save** |
| **Add suggestion** | **Text** `tanzanya`, **Save** | The suggestion is saved with the warning *"tanzanya" finds no results today, so visitors who pick it see none. Check the spelling, or add content or a synonym.* Delete it afterwards |

## Related tools

Every product page ends with **Related tools**: up to four other products like it, from `<lucene-suite-related>` in `Views/ProductPage/Index.cshtml` ([Server components › Related items](components#related-items)). The tag names the declared search *Related tools* (*Related tools en-GB* on British English pages): the store search with `ShowOnly("ContentTypeName", "Heartwood.ProductPage")`, so a journal article is never offered as a tool. It finds the product by the page's own GUID.

| Try | What you see |
|---|---|
| Open a product, such as the Ironbark 1" Oval Skew | Under the product, **Related tools** with up to four product cards, not the skew itself. Without Ollama they share the skew's distinctive title and summary words; with `Heartwood:Ollama:Enabled` they are the products closest in meaning ([Related items › How related items are picked](related-items#how-related-items-are-picked)) |
| Click a related tool, then open **Search reports** | Nothing new: related items are never recorded |
| Home page of a store built with the seed scripts (`seed/pagebuilder.py`). The restored example's home page doesn't have the band, and the script leaves a home page that already has content alone | The band **Tools for your first bowl**: the **Lucene Suite related items** widget with **Related to** the article *Your first bowl* and **Search** *Related tools* ([Widgets › Page Builder widgets](widgets#page-builder-widgets)) |

## AI search with local models

The store runs every AI feature of the Suite on local models: embeddings from `nomic-embed-text` for meaning, and the chat model `qwen3:8b` for natural-language filters, AI review, relevance drafts and the Burl chat assistant. Search text stays on the machine. All of it is off until you start the models and turn it on.

### Start the models

1. Start Ollama with Docker, from the repository root:

   ```powershell
   docker compose -f examples/LuceneSuite/docker-compose.yml up -d
   ```

   `docker-compose.yml` serves Ollama on `127.0.0.1:11434`, the default of `Heartwood:Ollama:BaseUrl`, and its `models` service pulls `nomic-embed-text` and `qwen3:8b` once (about 5.5 GB together), then exits. With an NVIDIA GPU, add `-f examples/LuceneSuite/docker-compose.gpu.yml` after the first file so the models run on the GPU (on Windows, Docker Desktop with the WSL 2 backend); without it they run on the CPU. To pull other models, set `EMBEDDING_MODEL` or `CHAT_MODEL` before `docker compose up -d`, and set `Heartwood__Ollama__Model` or `Heartwood__Ollama__ChatModel` to match. `docker compose -f examples/LuceneSuite/docker-compose.yml down` stops it; add `-v` to delete the models too.
2. Start the store with the models on and longer chat timeouts, in the same PowerShell window:

   ```powershell
   $env:Heartwood__Ollama__Enabled = "true"
   $env:LuceneSuite__Chat__Timeout = "00:00:10"
   $env:LuceneSuite__Chat__ReviewTimeout = "00:02:00"
   dotnet run --project examples/LuceneSuite
   ```

   - `Heartwood__Ollama__Enabled` registers the Ollama embedding generator and the Ollama chat client (`Features/Search/Setup/HeartwoodSearchRegistration.cs`).
   - `LuceneSuite__Chat__Timeout` is how long a search waits for the chat model before it runs as typed (default 2 seconds). A local model's first answer waits while the model loads.
   - `LuceneSuite__Chat__ReviewTimeout` is how long **Review with AI** and **Draft with AI** wait (default 30 seconds). An AI review on llama3.2 on a CPU takes about 45 seconds.

   Each default and range is in [Chat features › Settings](chat-features#settings).
3. Rebuild the Heartwood index in the Kentico Lucene administration application, so every document gets its embedding ([Semantic search › Rebuild the index](semantic-search#rebuild-the-index)).
4. In the admin, open **Site search → Indexes → Heartwood → Index settings**, turn on **Turn sentence-like searches into filters** (section **Filters**) and **Allow AI review in Search reports** (section **AI review**), and select **Save** ([Index settings › Filters](index-settings#filters), [Index settings › AI review](index-settings#ai-review)). With Continuous Integration on, saving writes the index settings to the repository; don't commit that file unless the example should ship with them on.

When it worked, **Search reports** shows **Review with AI** at the top, and a product's **Related tools** change from products that share its words to products close in meaning.

### Chat features from Claude

Claude Haiku 5.5 can answer the chat features instead of `qwen3:8b`, while Ollama keeps making the embeddings. Masked search text and the store's public page text then go to Anthropic's servers ([Chat features › Privacy](chat-features#privacy)), and each call is billed to the Anthropic account of the API key.

1. Create an API key in the [Claude Console](https://platform.claude.com) under **API keys**.
2. Store the key in the store's user secrets, from the repository root. The prompt hides the key, and the command line holds only the variable name:

   ```powershell
   $key = [Net.NetworkCredential]::new("", (Read-Host "Anthropic API key" -AsSecureString)).Password
   dotnet user-secrets set "Heartwood:Anthropic:ApiKey" $key --project examples/LuceneSuite
   Remove-Variable key
   ```

   User secrets are read in Development and kept in your user profile, outside the repository. Without `Heartwood:Anthropic:ApiKey`, the SDK reads the `ANTHROPIC_API_KEY` environment variable. A running store reads neither until it restarts; *AnthropicUnauthorizedException* in the log means the store sent no key or a revoked one.
3. Start the store with Ollama for embeddings and Claude for chat:

   ```powershell
   $env:Heartwood__Ollama__Enabled = "true"
   $env:Heartwood__Anthropic__Enabled = "true"
   dotnet run --project examples/LuceneSuite
   ```

   - `Heartwood__Anthropic__Enabled` registers a Claude chat client for `Heartwood:Anthropic:Model` (default `claude-haiku-5-5`) in place of the Ollama chat client (`Features/Search/Setup/HeartwoodSearchRegistration.cs`).
   - Without `Heartwood__Ollama__Enabled`, the chat features still run on Claude, and related tools and Hybrid ranking fall back to keywords.
4. Turn on the chat features for the index, as in step 4 of [Start the models](#start-the-models).

When it worked, searching *show me ironbark tools for turning bowls* on the widgets search page shows the notice with the *Brand* filter *Ironbark Tool Co.* When the call fails or times out, the search runs as typed and the log says the search could not be turned into filters.

### Related tools by meaning

| Try | What you see |
|---|---|
| `/shop/lathes-accessories/stillwater-12x18-midi-lathe` | **Related tools** with four products by meaning, such as *Varigrind Jig*, *Talon 4-Jaw Scroll Chuck*, *Steady Rest* and *Grinder Platform*, none with *lathe* in its title. The exact four depend on the installed version of the embedding model. The store's search service scores products that are not in stock lower, so the *Stillwater 20" Floor Lathe*, the closest by meaning, is not among them ([Related items › Show them on a page](related-items#show-them-on-a-page)). The tag and its search are in [Related tools](#related-tools) |
| The same page with `Heartwood__Ollama__Enabled` off | The products that share the lathe's distinctive title and summary words ([Related items › How related items are picked](related-items#how-related-items-are-picked)) |

### Natural-language filters

A submitted search of at least 5 words, with no filter chosen, goes to the chat model, which picks values of the Store search's filters ([Chat features › When a search is turned into filters](chat-features#when-a-search-is-turned-into-filters)).

| Try | What you see |
|---|---|
| `/search?q=show me ironbark tools for turning bowls` | Above the results, a notice such as *Showing Brand: Ironbark Tool Co. for “ironbark turning bowls”* with *Search the words instead*; the **Brand** filter shows *Ironbark Tool Co.* selected ([Chat features › The notice](chat-features#the-notice)) |
| The same search again | Often a different answer: the model is not deterministic, and can add *Section: Product* or a sort, or answer nothing usable, in which case the sentence is searched as typed without a notice |
| **Search the words instead** | The sentence searched as typed, with `nl=off` in the URL and no notice |
| `/search?q=ironbark bowl gouge` | No notice: 3 words, fewer than `LuceneSuite:Chat:NaturalLanguageMinWords` (5) |

### AI review

| Where | Do | What you see |
|---|---|---|
| **Search reports** | **Review with AI** → **Review** *No-result searches* → **Run** | After about 45 seconds on a CPU, the period's no-result searches sorted into **Typo**, **Missing synonym**, **Missing content** and **Out of scope**, such as `gogue` → *gouge* (Typo) and `wifi password` (Missing content), with **Content gaps** below ([Search reports › AI review](search-reports#ai-review)) |
| The same panel | **Review** *Synonym ideas* → **Run** | Synonym ideas with **Kind** and **Searches it would fix**, each with **Add synonym** |
| The same panel | **Review** *Suggestions to block* → **Run** | Suggestions the model flags, each with a **Reason** and **Block suggestion** |

Nothing is saved until you act on a row. llama3.2 is a small model, and its reviews show it: in a test run it proposed *sedeary* for `seady`, offered one "synonym" that joined twenty unrelated searches, and flagged harmless suggestions such as *tool rest set* as a sensitive topic. Read every row before you act on it. To try another chat model, pull it with `CHAT_MODEL` and select it with `Heartwood__Ollama__ChatModel` ([Start the models](#start-the-models)).

### Relevance grades with drafts

| Where | Do | What you see |
|---|---|---|
| **Relevance** | **Grade a search** → `lathe chisel` → **Search** → **Draft with AI** | Each of the 9 results gets a grade with a **Drafted** tag, such as **Perfect** for the article *Taming the skew chisel* ([Relevance grades › Draft grades with AI](relevance-grades#draft-grades-with-ai)) |
| The same panel | Grade one result yourself, then **Save grades** | The table lists `lathe chisel` with **Graded results** such as *1 (8 drafts)*, and the baseline line above it, such as *Mean NDCG@10: 0.63 over 1 graded search (Standard ranking)*: only grades a person gave or confirmed count |

With Continuous Integration on, saving also writes each grade, drafts included, as a file under `App_Data/CIRepository/@global/lucenesuite.relevancegrade/`; don't commit those files unless the example should ship with the grades.

### Meaning and Hybrid

The Heartwood index keeps **Standard ranking** in **Index settings → Ranking method**, so the storefront ranks by keywords even with embeddings. The embeddings still pick [related tools](#related-tools-by-meaning). To compare Hybrid with it without changing the index's setting:

| Where | Do | What you see |
|---|---|---|
| **Relevance**, with at least one graded search | **Ranking method** → *Hybrid (keywords and meaning)* | Every score and the baseline measured with Hybrid; the index keeps its own method ([Relevance grades › Compare ranking methods](relevance-grades#compare-ranking-methods)) |
| **A/B tests** | A variant with **Ranking method** *Hybrid (keywords and meaning)* | Visitors of that variant get Hybrid; the test compares it with Standard ([Semantic search › Choose Hybrid](semantic-search#choose-hybrid)) |

How Hybrid combines the two lists is in [Semantic search › How Hybrid ranks](semantic-search#how-hybrid-ranks).

## Burl, the chat assistant

Burl answers a shopper's question from the store search: the chat model calls one read-only search tool with the filters it picked, and the panel lists the hits its answer names, with a link to the same search on the search page. It is a sample of wiring a chat model to the Suite's search API; how it works, its limits and its privacy are in [A chat assistant over your search (sample)](chat-assistant-sample). Burl is on by default (`Heartwood:Burl:Enabled`) but answers only when the store has a chat client, so turn one on:

- **Claude.** Store the API key in user secrets as in step 2 of [Chat features from Claude](#chat-features-from-claude), then start the store with `$env:Heartwood__Anthropic__Enabled = "true"` before `dotnet run --project examples/LuceneSuite`. The panel's header reads *AI assistant · Answers by Claude Haiku (Anthropic)*.
- **A local model.** Start Ollama as in step 1 of [Start the models](#start-the-models), then start the store with `$env:Heartwood__Ollama__Enabled = "true"`. Burl's model must support tool calling, which Ollama's model library marks with *tools*; when `Heartwood:Ollama:ChatModel` names a model without it, Ollama refuses the request and the panel shows *Burl can't answer right now. The search page still works.* The panel's header reads *AI assistant · Answers by a model running on this server*.

| Try | What you see |
|---|---|
| Any storefront page in US English or German → **Ask Burl** (bottom right) | The panel with a note on where messages go and three example questions |
| Choose *A bowl gouge under $150* | *Searching the store…*, then an answer with a row (photo, category and price) for each product it names, and *See all 6 in search*, which opens the search page with the words and the price filter the model chose. Claude Haiku names only the Ironbark 5/8" Bowl Gouge at $129; `qwen3:8b` often names every hit under $150, blanks and jig included. The wording varies from run to run: the model is not deterministic |
| Open the Ironbark gouge's row | One `POST /lucenesuite/events` in the network tab, and the product opens with `sr=<searchId>.1.1` in its URL |
| The next day: Admin › Site search › Heartwood › Search reports → **Source** | **Burl** is listed; choosing it shows *a bowl gouge under $150* as a search term with its click, not the words the model searched |
| Ask for something the store does not sell, such as *do you sell chainsaws* | *Nothing in the store matches that. Try other words, or search the store yourself.* with a link that searches your own words |
| Open another page | The conversation is still there: it is kept for the tab in `sessionStorage`, never on the server. **New conversation** clears it |
| Ask an 11th question in one conversation | *This conversation has reached 10 questions.* with **Start a new conversation**; the model is not called (`Heartwood:Burl:MaxTurns`) |
| A British English page (`/en-GB/…`) or Page Builder preview | No **Ask Burl** button: British English pages search another index |

![Burl's panel open beside the store home page: the question "A bowl gouge under $150", the answer from a local model, and product rows with photo, category and price below it](assets/images/example-store/burl-answer-desktop.png)

![Burl on a phone as a bottom sheet over the page: the same question and answer, with the product rows under the answer and the message box at the bottom](assets/images/example-store/burl-answer-mobile.png)

What it shows about the Suite:

- **The filters a bot may set** come from `SuiteSearchPages.FilterVocabularyAsync` for the declared `Store` search, so the tool's description lists the same brands, sections and price format as the filter panel ([Chat features › Filters a chat bot may set](chat-features#filters-a-chat-bot-may-set)).
- **The model's values bind as URL values** through `ISuiteSearchBinder`, so a made-up brand is dropped and the search page link reproduces the search exactly.
- **The search is the visitor's own**: it runs through the site's `ISuiteSearchService` with the store's tuning and the visitor's access, and counts as a submitted search in [Search reports](search-reports#source) under the source **Burl**, with the visitor's question as its text (`SuiteSearchRequest.Source` and `RecordedQuery`).
- **Its rows count clicks**: each row links with `SuiteSearchUrl.HitLink`, and the panel sends the click beacon when a row is opened ([Clicks count for Burl](chat-assistant-sample#clicks-count-for-burl)).

## Popular searches

An empty search page (`/search`, `/search/mvc`, `/search/htmx`, `/search/tag-helpers`) lists up to 6 **Popular searches**: the most searched queries of the last 30 complete UTC days, from `ISuiteSearchMetrics.Queries` ([Read search metrics](analytics-from-code#read-search-metrics)). Questions asked through Burl never appear there: the list counts only the searches suggestions are made from (`SuiteSearchSource.Suggestible`), and the store lists Burl in [`Suggestions:ExcludedSources`](configuration#suggestions). `Features/Search/PopularSearchesViewComponent.cs` keeps a query only when:

- it has text, is not a browse and has no `{email}` or `{number}` placeholder;
- `ISuiteSuggestions.SuggestAsync` returns that exact text, so blocked suggestions and the suggestion minimum apply. Report rows pass only the surfacing threshold, which is meant for the admin, not for a public page.

The list is cached for 1 hour. If it cannot be read, the page shows none. `/search/js` builds its empty state in the script and has no list.

![The empty MVC search page with six Popular searches under the search box](assets/images/example-store/popular-searches-desktop.png)

## Settings

| Setting | Where | Value | What it does here |
|---|---|---|---|
| `PageSize` | `Features/Search/Setup/HeartwoodSearchRegistration.cs`, in `AddLuceneSuiteWidgets` and in the `Store` declaration | 12 | Twelve results per page: whole rows of the result grid. The `Store` declaration sets it for the four server-rendered interfaces and `/api/search`; the site-wide option covers the endpoints that set none, such as the sections page's products (`/api/search/shop`) |
| `SearchOnEmptyQuery` | not set | `false` | `/search` without text shows "Search the shop and the journal" rather than every document; browsing everything is `/search/filters` |
| `LuceneSuite:Suggestions:MinSearches`, `WindowDays` | `appsettings.json` | 10, 60 days | [Suggestion privacy](configuration#suggestion-privacy): a query is suggested only after 10 searches in 60 days |
| Offer Did you mean below (results) | Admin › Site search › Heartwood › Index settings (in CI) | 3 | A search with fewer than 3 results gets a correction, not only one with none |
| `FacetValuesPerDimension` | not set | 10 | No Heartwood facet has more than 6 values, so the default shows them all |
| `LuceneSuite:Analytics:Job:RollupInterval` | `appsettings.Development.json` | 5 minutes | A finished day reaches [Search reports](search-reports) within 5 minutes of becoming complete instead of 15. A day is complete at 02:05 UTC the next day ([When a day appears](search-reports#days-and-ranges)), so a demo search shows the next day |
| `LuceneSuite:Analytics:Insights:MinSearches` | `appsettings.json` | 10 | A small store: a query needs 10 searches in the range, not 20, before [Search insights](insights) judge it |
| `Heartwood:SearchPath` | `appsettings.json` | `/search` | The page the header search box submits to; any of the five interfaces continues the header's search ([Global autocomplete](#global-autocomplete)) |
| `Heartwood:Ollama:Enabled` | `appsettings.json` | `false` | No embedding generator: documents are indexed without embeddings and the Heartwood index keeps the standard ranking. `true` embeds with a local Ollama ([Semantic search › Example: Ollama](semantic-search#example-ollama)) |
| Other `LuceneSuite:Analytics:*` settings | not set | [defaults](configuration#analytics) | The merge rules, attribution window and retention suit a store this size |

## Did you mean

A search with fewer than 3 results (the index's **Offer Did you mean below (results)** setting) offers a correction from index words, and from past searches once the site has search history.

| Try | What you see |
|---|---|
| `/search?q=gogue` | 0 results; "Did you mean gouge?" |
| `/search?q=sharpning jig` | 2 results; "Did you mean sharpening jig?" |
| Type `gogue` in the header search box | "Did you mean gouge?" as the first option; choosing it searches "gouge" |

The header box shows the `didYouMean` of its type-ahead response ([Search endpoint › Response](search-endpoint#response)), and only when the response has no item hits. When the keystroke was recorded, the option carries the response's `searchId`, and choosing it opens `/search` with `dym` set to it, so the correction is credited to the search that offered it.

The widget page's line uses the shipped `lucene-suite-did-you-mean` class, and the search box suggestions are themed through the shipped `--lucene-suite-suggest-*` custom properties, both in `wwwroot/css/heartwood.css` ([Suggestion classes and theming](suggestions-ui#suggestion-classes-and-theming), [Styling the Did you mean line](suggestions-ui#styling-the-did-you-mean-line)).

![The widgets page after searching "gogue": "Did you mean gouge?" above "0 results for “gogue”"](assets/images/example-store/search-dym-desktop.png)

## British English store

British English (`en-GB`) is a language of its own, with its own index, `HeartwoodUK`: the product and journal pages in British spellings, priced in pounds; a product without a GBP price is left out of it ([One index or several › Example: a language index](multiple-indexes#example-a-language-index)). It is part of the restored example.

1. Open `http://heartwood.localhost:41413/search?q=lathe`, the widgets search page in US English, in dollars.
2. Select **English (UK)** in the footer's language switch. The page becomes `/en-GB/search?q=lathe`: the same page searching `HeartwoodUK` with the declared search `Store en-GB`. The search text stays; filters and paging start over.

![The footer's language switch on an en-GB page, English (UK) selected](assets/images/british/language-switch.png)

| Page | Results for "lathe" | Prices |
|---|---|---|
| `/search?q=lathe` | 8 | Dollars; the *Stillwater 12x18 Midi Lathe* at $899 |
| `/en-GB/search?q=lathe` | 7 | Pounds; the *Stillwater 12x18 Midi Lathe* at £729 |

The British page has one product fewer: the *Stillwater 20" Floor Lathe* (SKU `HW-LA-302`) has no GBP price, so `HeartwoodUK` does not hold it.

![The en-GB search page for lathe: seven results priced in pounds, the Stillwater 12x18 Midi Lathe at £729](assets/images/british/search-lathe-en-gb.png)

| Try | What you see |
|---|---|
| `/en-GB/search?q=centers` | The *Stillwater 12x18 Midi Lathe* and *Choosing a first lathe*, whose British text says "centres": the two-way synonym centres ↔ centers |
| `/en-GB/shop/lathes-accessories` | The category's 3 products from `HeartwoodUK`, priced in pounds, with the price choices Under £40, £40 – £120, £120 – £240 and £240 and up |
| Type `lat` in the header on an `/en-GB/` page | Item suggestions from `HeartwoodUK` (`/api/autocomplete/en-gb`) |
| **Search reports** → index **HeartwoodUK** | The British searches, under the source `Store en-GB` |

![The en-GB search for centers finds pages whose British text says centres](assets/images/british/search-centers-en-gb.png)

![The en-GB Lathes and Accessories category: three products priced in pounds, with the pound price choices](assets/images/british/category-pound-prices.png)

## Secured content and the intranet

The [intranet example](example-store#intranet-example) answers one search differently for each visitor: each finds, and gets Did you mean from, only the pages and documents their member roles open ([Secured content](secured-content)). Set it up and start it as that section says, then open `http://localhost:41435`.

To try a member's rows below:

1. Select **Sign in** in the header. Enter the member's user name in **User name** and the demo password (`Heartwood:DemoMemberPassword`, from step 1 of the [intranet setup](example-store#intranet-example)) in **Password**, and select **Sign in**. The header shows *Signed in as*, the user name and the member's roles (*no member roles* for `staff`).
2. Search in the box on `/search`, or open a row's address after `http://localhost:41435`.
3. Select **Sign out** in the header before you sign in as the next member.

The sign-in form takes 5 attempts a minute from one IP address ([intranet setup, step 4](example-store#intranet-example)).

`/search` shows a **Pages** and a **Documents** section and one Did you mean above them ([Pages and documents together](#pages-and-documents-together)). A document's title links to its PDF.

| Visitor | Opens | Did you mean | PDFs |
|---|---|---|---|
| Not signed in | Home (*Heartwood intranet*, `/`) and *Holiday calendar* (`/holiday-calendar`) | `holliday` → `holiday` | None |
| `staff` | Also *Staff handbook* (`/staff-handbook`) | `holliday` → `holiday` | *Workshop safety checklist* |
| `hr.admin` | Also *Human Resources* (`/human-resources`), *Leave policy* (`/human-resources/leave-policy`) and *Payroll calendar* (`/human-resources/payroll-calendar`) | `holliday` → `holiday`, `sabatical` → `sabbatical`, `overtme` → `overtime` | *Workshop safety checklist*, *Grievance procedure* |
| `billing.admin` | Also *Billing* (`/billing`) and *Invoice approvals* (`/billing/invoice-approvals`) | `holliday` → `holiday`, `remitance` → `remittance` | *Workshop safety checklist* |

### Not signed in

| Try | What you see |
|---|---|
| `/search?q=holiday` | **Pages**: 2 results, *Holiday calendar* and *Heartwood intranet* (the home page); **Documents**: 0 results |
| `/search?q=holliday` | *Did you mean holiday?* above the sections |
| `/search?q=sabatical` | 0 results in both sections and no Did you mean: the only page with "sabbatical" is *Leave policy*, which this visitor cannot open, so its words are never offered |
| `/search?q=spindle lock` | 0 results: the safety checklist is for signed-in members |
| `/staff-handbook`, `/human-resources` or `/billing` | The sign-in page; after signing in, the member returns to the page they asked for |

![The intranet search page, not signed in, after searching "sabatical": 0 results under Pages and Documents, and no Did you mean line](assets/images/intranet/search-sabatical-anonymous.png)

### Signed in as staff

`staff` has no member role, so they open what any signed-in member opens.

| Try | What you see |
|---|---|
| `/search?q=timesheet` | **Pages**: 1 result, *Staff handbook* |
| `/search?q=spindle lock` | **Documents**: 1 result, *Workshop safety checklist*; its title opens the PDF |
| `/search?q=sabatical` | 0 results and no Did you mean: *Leave policy* is for `HRAdmin` |
| `/search?q=mediation panel` | 0 results: the grievance procedure is for `HRAdmin` |
| `/human-resources` or `/billing` | The access denied page (status 403): *This page isn't open to you*, with links to search, sign in as another member, or go home. The refused page's title is not shown. |
| The *Grievance procedure* PDF's address, copied from a search as `hr.admin` | Status 403; no file. Not signed in, the same address answers 401 |

![The intranet's access denied page for the member staff: "This page isn't open to you", with a Search the intranet button and links to sign in as another member or go home.](assets/images/intranet/denied-staff.png)

### Signed in as hr.admin

`hr.admin` has the member role `HRAdmin`.

| Try | What you see |
|---|---|
| `/search?q=sabatical` | *Did you mean sabbatical?*; its link searches `/search?q=sabbatical`, which finds *Leave policy* |
| `/search?q=overtme` | *Did you mean overtime?*; `overtime` finds *Payroll calendar* |
| `/search?q=mediation panel` | **Documents**: 1 result, *Grievance procedure*. The words are only inside its PDF, in no title or summary, so the hit shows that the PDF's text was indexed ([Searching PDF documents](documents-index)) |
| The *Grievance procedure* title | The PDF opens |
| `/search?q=remitance` | No Did you mean: "remittance" is only on *Invoice approvals*, a `BillingAdmin` page |

![The intranet search page signed in as hr.admin after searching "sabatical": "Did you mean sabbatical?" above 0 results under Pages and Documents](assets/images/intranet/search-sabatical-hr-admin.png)

### Signed in as billing.admin

`billing.admin` has the member role `BillingAdmin`.

| Try | What you see |
|---|---|
| `/search/pages?q=remitance` | *Did you mean remittance?* and 0 results; `remittance` finds *Invoice approvals* |
| `/billing` and `/billing/invoice-approvals` | Both open |
| `/search?q=sabatical` or `/search?q=overtme` | No Did you mean: those words are only on `HRAdmin` pages |
| `/human-resources` | The access denied page |
| `/search?q=spindle lock` | **Documents**: *Workshop safety checklist* |

### Documents that are not embedded

With `Heartwood:Ollama:Enabled` on ([AI search with local models](#ai-search-with-local-models)), Heartwood embeds the documents it indexes, but only those a visitor who is not signed in may see ([Semantic search › Secured and hidden documents](semantic-search#secured-and-hidden-documents)). Two access filters add to what Kentico secures:

| Filter | Keeps from the embedding generator |
|---|---|
| `StaffDocumentsForStaff` (`examples/Heartwood.Intranet/Search`), on `HeartwoodDocuments` | Every staff document. The example's two are secured in Kentico anyway; the filter covers one published without **Requires sign-in** by mistake |
| `PublishedArticles`, on both stores' indexes | "Winter projects", until it is indexed on or after its date, 2027-01-15 |

`StaffDocumentsForStaff` shows everything to signed-in members, whose roles still decide ([Secured content](secured-content)), and to everyone else only documents whose `Audience` is `Everyone`, which none has:

```csharp
if (httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true)
{
    access.Everything();
    return;
}

access.Field(nameof(StaffFileDocument.Audience), StaffFileDocument.Everyone);
```

No one is signed in while a document is indexed, so no staff document is embedded, whoever publishes it. To search `HeartwoodDocuments` in the query tester, choose a signed-in member under **Assume visitor** and enter `Staff` under **Values assumed for Audience**. If your copies of the index are older than the filter, rebuild them first.

#### A rule for one website channel

The intranet's *Home* and *Holiday calendar* are public, so visitors who are not signed in find them, and the example has no filter by channel. If the intranet's pages should be hidden from everyone who isn't signed in, also one published without **Requires sign-in** by mistake, while the store stays open, register this filter in Heartwood and the intranet:

```csharp
[assembly: RegisterAccessFilter(typeof(IntranetForStaff))]

public sealed class IntranetForStaff(IHttpContextAccessor httpContextAccessor, IWebsiteChannelContext channel) : ISuiteAccessFilter
{
    public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
    {
        // The admin has no website channel, so a missing one counts as the intranet's.
        bool intranet = string.IsNullOrEmpty(channel.WebsiteChannelName) || channel.WebsiteChannelName == "HeartwoodIntranet";
        if (intranet && httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated != true)
        {
            // A group without conditions shows nothing.
            access.AnyOf(_ => { });
            return;
        }

        access.Everything();
    }
}
```

An intranet page is not embedded, although it is published in Heartwood's admin, on another host. The store's pages still are. The documents of the Content hub belong to no channel, so they are not embedded either. In the admin, where there is no channel, this filter shows nothing of any index: name the intranet's indexes with `IndexName` to keep the query tester for the store's.

### Pages and documents together

`/search` sends the text once to the federated search `Everything` (`/api/search`), which runs the `Intranet` search over the `HeartwoodIntranet` index and the `Documents` search over the `HeartwoodDocuments` index ([One index or several › Federated search](multiple-indexes#federated-search)). Each answer fills its own section, and each section counts only what the member may open.

1. Sign in as `staff` and open `/search?q=spindle lock`.
2. **Pages** shows 0 results and **Documents** 1 result, *Workshop safety checklist*, with its summary *The checks every member of staff makes before using the workshop machines.*
3. Select the title: the PDF opens. The phrase is only in the PDF's text.
4. Open `/search/documents?q=spindle lock`: the documents search alone, with the same hit.

Which correction the line above the sections shows when both searches propose one, and when a section links to its own page, is in the [intranet setup](example-store#intranet-example).

![The intranet search page signed in as staff after searching "spindle lock": Pages has 0 results, and Documents has 1 result, Workshop safety checklist, with its summary](assets/images/intranet/search-spindle-lock-staff.png)

### Related pages

- [Example store](example-store)
- [Example store › Run it](example-store#run-it)
- [Search reports](search-reports)
- [Rules and synonyms](rules-and-synonyms)
