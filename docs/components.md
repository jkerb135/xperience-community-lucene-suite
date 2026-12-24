---
title: Server components
parent: Developers
nav_order: 55
---

# Server components

Render a declared search on the server with tag helpers and HTML helpers, override their markup, and load their scripts and styles.

The search box, filters, hits, result count, Did you mean line and pagination below render a **declared search**: a [registered-filter definition](registered-filters#declare-a-search) registered once by name, with its settings. Every component and every [search endpoint](search-endpoint#map-a-declared-search) that names it runs the same search with the same settings, and [Search reports](search-reports#on-the-report-page) record it under that name.

## Declare a search

1. In `Program.cs`, after `AddLuceneSuiteWidgets`, declare the search with a name, the definition and, optionally, its settings:

   ```csharp
   builder.Services.AddLuceneSuiteWidgets();
   builder.Services.AddLuceneSuiteSearch("Store", StoreSearches.Store, options =>
   {
       options.PageSize = 12;
       options.SummaryField = "Summary";
   });
   ```

   The settings are the [endpoint options](search-endpoint#endpoint-options), with the same defaults. `UseTypeAhead` applies only to endpoints that map the search.
2. Start the site. Startup runs the checks [`MapLuceneSuiteSearch`](search-endpoint#map-an-endpoint) runs on every declared search, mapped or not; a problem stops startup with an `OptionsValidationException` naming the search.

The name:

- is unique ignoring case, and at most 100 characters. A blank, longer or repeated name throws `ArgumentException` naming it, from the `AddLuceneSuiteSearch` call. Calling it before `AddLuceneSuiteWidgets` throws `InvalidOperationException`;
- is the source the search is recorded under in Search reports and `ISuiteSearchMetrics`, and the `EndpointName` its [projectors](search-endpoint#the-projection-context) receive. Renaming it starts a new source; the old name stays for the days already recorded.

The search reads the page URL like an endpoint reads its query string ([Search endpoint › Query string](search-endpoint#query-string)): `q`, `page`, `sid`, `seq`, `submit`, `dym` and the definition's filter names. Keys it does not own, such as `utm_source`, are ignored. A malformed `sid`, `seq`, `submit` or `dym` only drops the continuation or the Did you mean credit; a rejected `q`, `page` or filter value gives the status `Invalid`. Tracking and `Cache-Control: no-store` work as on an endpoint ([Search endpoint › Tracking](search-endpoint#tracking)); Kentico preview and edit mode are never tracked. Do not wrap the components in `<cache>` and do not cache search URLs in a CDN: cached HTML would replay one visitor's `sid` and `seq` links and contact-group results to everyone.

## Search box and hits

1. Make the tag helpers available: `@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets` in the view or in `Views/_ViewImports.cshtml`. Without it Razor writes the tags as plain HTML, without an error.
2. Place the components with the declared name:

   ```cshtml
   <lucene-suite-search-box search="Store" action="/search" placeholder="Search the store" />
   <lucene-suite-hits search="Store" />
   ```

3. Open `/search?q=lathe`. The hits render as an ordered list, and a click on a hit sends a beacon to the events endpoint (`POST /lucenesuite/events` by default) when `MapLuceneSuiteEvents` ([Endpoints](endpoints)) is mapped.

| Tag | Attributes |
|---|---|
| `<lucene-suite-search-box>` | `search` (**required**, the declared name, matched ignoring case), `action` (default: the current page), `label` (also the button text; empty: the [`SearchBox.Label`](localization#keys) string, `Search` in English), `placeholder` |
| `<lucene-suite-hits>` | `search` (**required**, the declared name, matched ignoring case) |

The same components as HTML helpers, with the same output; the view needs `@using XperienceCommunity.Lucene.Suite.Widgets.Assets`:

```cshtml
@await Html.LuceneSuite().SearchBoxAsync("Store", action: "/search", placeholder: "Search the store")
@await Html.LuceneSuite().HitsAsync("Store")
```

A name that is not declared throws `InvalidOperationException` naming it when the component renders.

**The search box** is a GET form with an input named `q` holding the request's trimmed `q`. It runs no search. Its classes are listed in [Class names](#class-names). It is disabled in Kentico preview. When the search's index is in `SuggestionIndexes` and `MapLuceneSuiteSuggestions` is mapped, it offers [suggestions](suggestions-ui#search-box-suggestions).

**The hits** run the search. All components and code on one request that read the same declared search, in any case, share one search, so it is recorded once. They show one of five states:

| State | Shows |
|---|---|
| Nothing to search (no text and no filter value, `SearchOnEmptyQuery` off) | Nothing; in Page Builder edit mode, "Search results appear here when a visitor searches." |
| The URL holds a value the search rejects | "This search could not be run. Try different words or remove some filters." |
| The search or a projector failed (the error is logged), or the visitor's IP address ran more searches than [`SearchesPerMinute`](configuration#widgets-suitewidgetsoptions) allows (a warning naming the option is logged, at most once a minute) | "Search is unavailable right now. Please try again later." |
| No hits at all | "0 results for “lathe”", or "0 results" without text |
| No hits on this page, but hits on others (a `page` past the last page, or a page whose hits a projector all left out) | "No results on this page." followed by `<a rel="nofollow">Go to the first page</a>`, a link to page 1 of the same search; on page 1 the sentence has no link |
| Hits | `<ol class="lucene-suite-results__list">` with `start` set to the first hit's position across pages (`13` on page 2 at a page size of 12), one `<li class="lucene-suite-results__item">` per hit, each rendered by its [hit template](#hit-templates). A tracked search's list carries the [click-tracking attributes](#attributes-to-keep) |

The hits render no result count, pagination or Did you mean line; those are their own components ([Result count, Did you mean and pagination](#result-count-did-you-mean-and-pagination)), as are the filters ([Filters](#filters)).

![The hits for "wood" in Heartwood: three cards in a row, a journal article and a product with brand, price and In stock, each rendered by Heartwood's hit templates](assets/images/components/hits.png)

## Hit templates

Each hit renders through the view `LuceneSuite/Hits/{TypeName}`, where `{TypeName}` is the class name of the hit's projected data: `ProductCard` for a [projector](search-endpoint#projectors) that derives from `SuiteHitProjector<StoreDocument, ProductCard>` ([`StoreDocument`](typed-documents#declare-a-document-class)). A hit whose type has no such view, or that has no projector, renders through the shipped `LuceneSuite/Hits/Default`: its title, linked when it has a safe URL, then its summary (`SummaryField`).

To give a type its own template:

1. Make sure the folder's `_ViewImports.cshtml`, or `Views/_ViewImports.cshtml` above it, has:

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Search
   @addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets
   ```

2. Add `Views/Shared/LuceneSuite/Hits/ProductCard.cshtml`. Its model is the hit, a `SuiteSearchPageHit`; `Data` holds the projected object:

   ```cshtml
   @model SuiteSearchPageHit
   @if (Model.Data is ProductCard card)
   {
       <a class="product-card" lucene-suite-hit="Model">@card.Title</a>
       <p class="product-card__price">@card.Price</p>
   }
   ```

3. Search for a product. Its hit renders with your markup; the other types keep theirs.

The template is found by class name only, without the namespace: two projected classes with the same name share one template. Give them distinct names. MVC display templates (`DisplayTemplates/`) are never used.

**`lucene-suite-hit`** goes on the hit's `<a>` and takes the hit (`lucene-suite-hit="Model"` in a template). It removes any `href` the template wrote and writes `Href`: the hit's URL with its `sr` [result reference](#result-links) when the hit is tracked. On a tracked hit it also writes `data-lucene-suite-item`, `data-lucene-suite-position` and `data-lucene-suite-title` (the hit's title, when it has one). A hit whose URL is missing or unsafe (anything but a site path or an http/https URL) gets no `href` and no tracking attributes, so render it without a link when `Model.Href` is null, as the shipped template does. A hit is tracked (`Model.Tracked`) when the search is tracked, the hit has an item GUID and its link stays on the site.

## Result links

- **Link URL:** taken from the search's `UrlField`. `~/` paths are resolved. Only relative paths and http/https URLs become links.
- **Tracked links:** same-site links of hits with an `ItemGuid` get `sr=<searchId>.<sequence>.<position>` (for [conversions on a later page](analytics-client-contract#conversions-on-a-later-page)) and click-beacon attributes.
- **Title:** the title falls back to the URL, then the item GUID.

## Related items

Show the items related to one item under it, such as "Related tools" on a product page ([Related items](related-items)):

```cshtml
<lucene-suite-related search="Related tools" count="4">
    <h2 class="lucene-suite-related__heading">Related tools</h2>
</lucene-suite-related>
```

| Attribute | Value |
|---|---|
| `search` | **Required.** The declared or stored search's name, matched ignoring case. Its show-only conditions, access, projectors and hit templates apply, so a search that shows only products relates products only |
| `item` | The `ItemGuid` of the item whose related items are shown. Default: the current page's web page item GUID, from Kentico's page data context (`IWebPageDataContextRetriever`). Kentico Lucene indexes a page under that GUID, so on a product page the tag finds the product's related items without an attribute |
| `count` | How many related items to show at most, 1 to 20; default 4. A value outside is moved to the nearest end |

The element's content is the heading. It renders only together with the list.

**What you see when it worked:** under the heading, a list of up to `count` items like the page's item, never the item itself, each rendered by its [hit template](#hit-templates) as in the results.

- **Markup:** `<section class="lucene-suite-related">`, the heading, then `<ul class="lucene-suite-related__list">` with one `<li class="lucene-suite-related__item">` per item.
- **Nothing to show:** the tag renders nothing, heading included, when there is no item (no `item` and no Kentico page, as on a custom route), when nothing is related, and when the search fails or the visitor's IP address is over [`SearchesPerMinute`](configuration#widgets-suitewidgetsoptions).
- **Its own search:** it runs the search in the page's language with `RelatedTo` and a page size of `count`. The page's query string (`q`, filters, `page`) never reaches it, and it is a separate search from the page's hits.
- **Never tracked:** it adds nothing to [Search reports](search-reports), and its links have no `sr` reference and no click attributes.
- **Not cached:** like the hits, it marks the response `no-store`, because related items depend on the visitor's access and contact group. A page with related items is not output-cached.
- **Unknown name:** a name that is neither declared nor stored throws `InvalidOperationException` naming it when the tag renders.

The [Page Builder widget](widgets#page-builder-widgets) **Lucene Suite related items** renders the same markup. There is no HTML helper form.

## Result count, Did you mean and pagination

1. With the tag helpers available (step 1 of [Search box and hits](#search-box-and-hits)), place the components around the hits:

   ```cshtml
   <lucene-suite-did-you-mean search="Store" />
   <lucene-suite-stats search="Store" />
   <lucene-suite-hits search="Store" />
   <lucene-suite-pagination search="Store" />
   ```

2. Open `/search?q=lathe`. A line such as "12 results for “lathe”" shows above the hits and, when the results fill more than one page, the page links below them. Open a misspelled query, such as `/search?q=lathf`, to see "Did you mean lathe?" when the index has a correction ([Did you mean](suggestions-ui#did-you-mean)).

![The result count line "11 results for “bowl”" in Heartwood's styling](assets/images/components/stats.png)

![Pagination on page 2 of 2: a Previous link, page 1, and page 2 highlighted as the current page](assets/images/components/pagination.png)

| Tag | HTML helper | Attributes |
|---|---|---|
| `<lucene-suite-stats>` | `@await Html.LuceneSuite().StatsAsync("Store")` | `search` (**required**, the declared name, matched ignoring case) |
| `<lucene-suite-did-you-mean>` | `@await Html.LuceneSuite().DidYouMeanAsync("Store")` | `search` (**required**) |
| `<lucene-suite-interpretation>` | `@await Html.LuceneSuite().InterpretationAsync("Store")` | `search` (**required**) |
| `<lucene-suite-pagination>` | `@await Html.LuceneSuite().PaginationAsync("Store")` | `search` (**required**) |

They read the same search as the hits, so the page still runs and records one search. A name that is not declared throws `InvalidOperationException` naming it when the component renders. In Page Builder edit mode they render nothing.

| Component | Renders | Renders nothing |
|---|---|---|
| Result count | `<p class="lucene-suite-results__status">`: "1 result" or "{N} results" (digits grouped in the page's language, for example "1,234 results" in English; see [Localization › Numbers and dates](localization#numbers-and-dates)), then " for “{text}”" when the search has query text, the text as the visitor typed it | Unless the search ran (status `Ok`) and found at least one hit; the hits show the zero, invalid and unavailable lines, so a line never shows twice |
| Did you mean | `<p class="lucene-suite-did-you-mean">Did you mean <a href="?q=lathe&amp;dym=…" rel="nofollow">lathe</a>?</p>`, the paragraph of [The results line](suggestions-ui#the-results-line). The link is `DidYouMeanLink()` ([Your own component](#your-own-component)) | Without a correction |
| Natural-language notice | `<p class="lucene-suite-interpretation">Showing Brand: Hart; Price: ≤ 50 for “mallet” <a href="?q=…&amp;nl=off" rel="nofollow">Search the words instead</a></p>`; the link is `SearchWordsLink()` ([Chat features › The notice](chat-features#the-notice)) | Unless [natural-language filters](chat-features) turned the search into filters |
| Pagination | `<nav class="lucene-suite-pagination" aria-label="Search results pages">` holding `<ul class="lucene-suite-pagination__list">`: `<a class="lucene-suite-pagination__previous" rel="prev nofollow">Previous</a>` after page 1, `<a class="lucene-suite-pagination__page" rel="nofollow">` for each page from two before to two after the current one (the current one with `aria-current="page"`), and `<a class="lucene-suite-pagination__next" rel="next nofollow">Next</a>` before the last page; each in an `<li>` | Unless the search ran and has more than one page; also on a `page` past the last one, where the hits link back to page 1 |

**Every page link** is `LinkToPage(n)`: the query text, the filters, `page` (left out for page 1) and, when the search is tracked, `sid` with the next `seq`, so paging continues the search instead of counting a new one.

**The pages stop at the result window of 1,000 results.** `TotalPages` is the number of pages the results fill, but at most 1,000 divided by the page size, rounded down: 83 pages at a page size of 12. The last page link always loads; a `page` beyond the window gives the status `Invalid`.

**The Did you mean link starts a new search:** `?q={correction}`, plus `dym` with this search's `SearchId` when the search is tracked, and no filters, `page`, `sid` or `seq`. Following it on the same site records the new search with `DidYouMeanOf` set to this search, so [Query suggestions](suggestions#how-a-click-is-measured) counts the correction as accepted.

The line renders where the tag is placed, not inside `<section class="lucene-suite-results">`. Inside a [search root](#search-root), style it with the prefix `.lucene-suite-search` ([Styling the Did you mean line](suggestions-ui#styling-the-did-you-mean-line)).

`<lucene-suite-pagination>` renders `Views/Shared/LuceneSuite/Pagination.cshtml` with a `LuceneSuitePaginationModel` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Components`):

| `LuceneSuitePaginationModel` member | Meaning |
|---|---|
| `Search` | The declared search as it ran for the request, a `SuiteSearchPage` |
| `Previous`, `Next` | The links to the previous and next page; null on the first and on the last page |
| `Pages` | The pages from two before to two after the current one, within the search's pages, as `LuceneSuitePageLink(Page, Href, Current)`; `Current` is true for the page shown |

The result count and Did you mean views take the `SuiteSearchPage` itself.

## Rule output

Rule output says what synonyms and stopwords did to the search, and carries the fired rules' custom data for a site's own markup, such as a banner.

1. With the tag helpers available (step 1 of [Search box and hits](#search-box-and-hits)), place the component above the hits:

   ```cshtml
   <lucene-suite-rule-output search="Store" />
   <lucene-suite-hits search="Store" />
   ```

   Or with the HTML helper: `@await Html.LuceneSuite().RuleOutputAsync("Store")`.
2. Open a search that holds a stopword, such as `/search?q=the+gouge` when `the` is in a published stopword set ([Managing stopword sets](rules-and-synonyms#managing-stopword-sets)). The line "Ignored: the" shows above the hits; a word a [synonym](rules-and-synonyms#synonyms) adds shows as "Also searched: …".

| Tag | HTML helper | Attributes |
|---|---|---|
| `<lucene-suite-rule-output>` | `@await Html.LuceneSuite().RuleOutputAsync("Store")` | `search` (**required**, the declared name, matched ignoring case) |

It reads the same search as the hits, so the page still records one search. The shipped view, `Views/Shared/LuceneSuite/RuleOutput.cshtml`, writes up to two lines, each only when it has words:

- `<p class="lucene-suite-rule-output__note">Also searched: gouge, chisel</p>`: `SuiteSearchPage.Synonyms`, the words synonyms added, each once (ignoring case);
- `<p class="lucene-suite-rule-output__note">Ignored: the</p>`: `SuiteSearchPage.Stopwords`, the words left out as stopwords, each once.

The words are HTML-encoded. The shipped view writes nothing for `SuiteSearchPage.RuleData`, the fired rules' custom data (`SuiteRuleUserData` with `RuleId` and `Data`, a `JsonElement`) in run order, because its shape is the site's. To show it, place a view of your own at `Views/Shared/LuceneSuite/RuleOutput.cshtml` ([Overriding the component markup](#overriding-the-component-markup)); it receives the `SuiteSearchPage`. This one shows a rule's `{"banner": "…"}` ([Custom data](rules-and-synonyms#custom-data)) above the shipped lines:

```cshtml
@model SuiteSearchPage
@{
    string? banner = Model.RuleData
        .Select(rule => rule.Data.ValueKind == System.Text.Json.JsonValueKind.Object && rule.Data.TryGetProperty("banner", out var text)
            && text.ValueKind == System.Text.Json.JsonValueKind.String ? text.GetString() : null)
        .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
}
@if (banner is not null)
{
    <p class="site-banner" role="note">@banner</p>
}
@if (Model.Synonyms.Count > 0)
{
    <p class="lucene-suite-rule-output__note">Also searched: @string.Join(", ", Model.Synonyms)</p>
}
@if (Model.Stopwords.Count > 0)
{
    <p class="lucene-suite-rule-output__note">Ignored: @string.Join(", ", Model.Stopwords)</p>
}
```

![Heartwood's rule output override after searching "gouge": the banner "Free sharpening with every gouge"](assets/images/components/rule-output.png)

The component renders nothing unless the search ran (status `Ok`) and at least one of `Synonyms`, `Stopwords` and `RuleData` has values, so an override is called when only rule data is present. In Page Builder edit mode it renders nothing.

`RuleData` is on the page model whatever [`IncludeRuleData`](search-endpoint#rule-output) says. It reaches the browser only through a view that writes it; the [data block](#search-root) still leaves it out unless `IncludeRuleData` is on. The rules are marketer-authored, so encode what you write, as Razor's `@` does.

## Filters

The filters component renders the filters of a declared search, each with the template of its filter type.

1. With the tag helpers available (step 1 of [Search box and hits](#search-box-and-hits)), place the component next to the hits:

   ```cshtml
   <lucene-suite-filters search="Store" />
   <lucene-suite-hits search="Store" />
   ```

2. Open `/search?q=lathe`. The filters that can match the results render in one `<nav class="lucene-suite-facets" aria-label="Filters">`. Choosing a value reloads the page with the value in the URL, and the hits narrow.

![The filters panel in Heartwood after searching "bowl" with the Ironbark Tool Co. brand chosen: Section, the Price range form, Brand with the chosen value underlined and Clear Brand, Sort, and Clear all filters](assets/images/components/filters.png)

To place one filter on its own, name it: `<lucene-suite-filter search="Store" name="price" />`. It renders that filter's template without the `nav` and without the Clear all link.

| Tag | Attributes |
|---|---|
| `<lucene-suite-filters>` | `search` (**required**, the declared name, matched ignoring case) |
| `<lucene-suite-filter>` | `search` (**required**, the declared name), `name` (**required**, a declared filter's name; both matched ignoring case) |

The same components as HTML helpers: `@await Html.LuceneSuite().FiltersAsync("Store")` and `@await Html.LuceneSuite().FilterAsync("Store", "price")`. A search name that is not declared, or a filter name the search does not declare, throws `InvalidOperationException` naming it when the component renders.

The filters read the same search as the hits, so the page still runs and records one search. **A filter renders** when all of these hold:

- Its filter type has a template ([Filter templates](#filter-templates)). `TermFilter` and `CustomFilter` ship none, so they render nothing until the site adds one.
- It is visible: its [`AppliesWhen` conditions](registered-filters#filters-that-depend-on-other-filters) hold and, after a search with results, the results can match it ([Registered filters › Show only the filters that can match](registered-filters#show-only-the-filters-that-can-match)).
- Its template writes something. The facet, Boolean and sort templates need the filter's [options](registered-filters#filter-options), which exist only when the search ran (status `Ok`). The range template renders whenever the filter is visible, before a search too.

`<lucene-suite-filters>` writes its `nav` when a filter rendered or the URL holds a filter value, and nothing otherwise. While the URL holds a filter value the `nav` ends with `<a class="lucene-suite-facets__clear-all" rel="nofollow">Clear all filters</a>`, a link to the same search without filters. In Page Builder edit mode both tags render no filter and show "Filters appear here when a visitor searches." (`lucene-suite-facets__placeholder`), because the filters' links would navigate the Page Builder.

Every link and form of the shipped templates keeps the query text and the other filters, goes back to page 1 and continues a tracked search with `sid` and the next `seq`; links carry `rel="nofollow"`. The package ships no CSS for them; style the classes in [Class names](#class-names).

| Filter type | Shipped template |
|---|---|
| `FacetFilter` | `<section class="lucene-suite-facets__group">` with an `<h2 class="lucene-suite-facets__title">` (the filter's label) and a `<ul class="lucene-suite-facets__list">`. Each option is an `<li class="lucene-suite-facets__item">` holding an `<a class="lucene-suite-facets__link">` that adds the value to the selection or removes it, with `<span class="lucene-suite-facets__label">` and `<span class="lucene-suite-facets__count">(12)</span>`. A selected value's link adds `lucene-suite-facets__link--selected`, `aria-current="true"` and `<span class="lucene-suite-facets__state">selected</span>` for screen readers. While the filter has a value, `<a class="lucene-suite-facets__clear">Clear {label}</a>` follows the list. Nothing without options |
| `BooleanFilter` | The facet markup with its one option and no count. The link selects `true`, or clears the filter when it is selected |
| `RangeFilter` | `<section class="lucene-suite-range">` with a GET `<form class="lucene-suite-range__form">`: a `<fieldset class="lucene-suite-range__fields">` with `<legend class="lucene-suite-range__legend">` (the label), hidden inputs for the rest of the search, `<label class="lucene-suite-range__label">` From and To for two `<input class="lucene-suite-range__input">` named `{name}.min` and `{name}.max`, and `<button class="lucene-suite-range__submit" aria-label="Apply {label}">Apply</button>`. While the filter has a value, `<a class="lucene-suite-range__clear">Clear {label}</a>` follows the form |
| `SortFilter` | A GET `<form class="lucene-suite-sort">` (with `data-lucene-suite-submit-on-change` when [`SortSubmitsOnChange`](#sort-that-submits-on-change) is on): hidden inputs for the rest of the search, `<label class="lucene-suite-sort__label">` (the label) for a `<select class="lucene-suite-sort__select">` named after the filter with one `<option>` per sort option, the current one selected, and `<button class="lucene-suite-sort__submit" aria-label="Apply {label}">Apply</button>`. Nothing without options |

**The range inputs** are `type="number"` with `step="any"` and `inputmode="decimal"`, or `type="date"` on a `DateTime` field. Their `min` and `max` attributes are the declared `RangeFilterProperties.Min` and `Max`, when set. They show the current range in the invariant culture, dates as `yyyy-MM-dd` (UTC); on a search with the status `Invalid` they start empty. A To date includes that whole day ([Registered filters › Shipped filter types](registered-filters#shipped-filter-types)).

![The Price range filter with From 50 and To 150 filled in, the Apply button and the Clear Price link](assets/images/components/range-filter.png)

**On a page, the forms' values** bind with two rules that search endpoints do not have:

- `{name}.min` and `{name}.max` of a `RangeFilter` make up its value `{min}..{max}`, each side trimmed and an empty side open: `price.min=10&price.max=` is `price=10..`. When either key is in the URL, even empty, the pair replaces a `price` value, and both empty remove the filter. A search endpoint answers 400 for these keys, like any key it does not declare ([Search endpoint › Requests that get 400](search-endpoint#requests-that-get-400)).
- An empty value of a declared filter is ignored, so the sort form's relevance option (an empty value) sorts by relevance and `brand=` filters nothing.

## Sort that submits on change

By default the shipped sort form changes the order only when the visitor presses **Apply**. Submitting as soon as the select changes fails [WCAG 2.2 success criterion 3.2.2 On Input](https://www.w3.org/WAI/WCAG22/Understanding/on-input.html): a keyboard user moving through the options with the arrow keys reloads the page at the first one. Turn it on only when the site accepts that.

1. In `Program.cs`, set the option:

   ```csharp
   builder.Services.AddLuceneSuiteWidgets(options => options.SortSubmitsOnChange = true);
   ```

2. Load the search core on the page: `<lucene-suite-scripts />` in the layout with `AssetsInLayout` on, or, without it, a [search root](#search-root) on the page, such as the one the [results widget](widgets#page-builder-widgets) renders. The filters can sit inside the root or outside it.
3. Open the search page and run a search. The sort form has no **Apply** button; choosing an order reloads the page with it. Without JavaScript, the form carries `data-lucene-suite-submit-on-change` and still shows **Apply**, which works as before.

![The sort form with "Price: low to high" chosen and no Apply button, as Heartwood renders it with the option on](assets/images/components/sort.png)

The core acts on every form with the attribute in the page as first loaded, inside a search root or not. A site that overrides `LuceneSuite/Filters/SortFilter` ([Filter templates](#filter-templates)) gets this only when its template writes the attribute itself. Razor writes a `data-` attribute even when its value is null, so write the form's start tag in two branches:

```cshtml
@inject Microsoft.Extensions.Options.IOptions<XperienceCommunity.Lucene.Suite.Widgets.SuiteWidgetsOptions> Widgets
@{
    if (Widgets.Value.SortSubmitsOnChange)
    {
        @:<form class="site-sort" method="get" data-lucene-suite-submit-on-change>
    }
    else
    {
        @:<form class="site-sort" method="get">
    }
    // hidden fields, label, select and button
    @Html.Raw("</form>")
}
```

The core's side, and the button it hides, are in [JavaScript on server-rendered pages › Sort that submits on change](javascript-server-pages#sort-that-submits-on-change).

## Filter templates

Each filter renders through the view `LuceneSuite/Filters/{FilterType}`, where `{FilterType}` is the class name of its filter type: `LuceneSuite/Filters/RangeFilter` for a `RangeFilter`. The package ships the templates of `FacetFilter`, `BooleanFilter`, `RangeFilter` and `SortFilter`. A view at the same path in the site replaces a shipped one, and a view named after your own filter type renders that type.

To render a filter type of your own, here a `YearFilter` that binds a year ([Registered filters › Write your own filter type](registered-filters#write-your-own-filter-type)):

1. Make sure the folder's `_ViewImports.cshtml`, or `Views/_ViewImports.cshtml` above it, has:

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Components
   ```

2. Add `Views/Shared/LuceneSuite/Filters/YearFilter.cshtml`. Its model is a `LuceneSuiteFilterModel`:

   ```cshtml
   @model LuceneSuiteFilterModel
   @{
       var filter = Model.Filter;
       var chosen = Model.Search.State.TryGetValue(filter.Name, out var values) ? values : [];
   }
   <section class="lucene-suite-facets__group">
       <h2 class="lucene-suite-facets__title">@filter.Label</h2>
       <ul class="lucene-suite-facets__list">
           @foreach (var year in new[] { "2026", "2025" })
           {
               bool selected = chosen.Contains(year);
               <li class="lucene-suite-facets__item">
                   <a class="lucene-suite-facets__link" href="@Model.Search.LinkWith(filter.Name, selected ? null : [year])" rel="nofollow" aria-current="@(selected ? "true" : null)">@year</a>
               </li>
           }
       </ul>
   </section>
   ```

3. Search so that the filter is visible. Its years render among the other filters; choosing one reloads the page with `year=2026`, and choosing it again removes it.

| `LuceneSuiteFilterModel` member | Meaning |
|---|---|
| `Search` | The declared search as it ran for the request, a `SuiteSearchPage`; build the filter's links and form fields with its helpers ([Your own component](#your-own-component)) |
| `Filter` | The filter's manifest entry: `Name`, `Label`, the bound `Value`, `Data` (a range's declared bounds), `Options` when the search ran, `Active` and `Visible` ([Registered filters › Bind a request](registered-filters#bind-a-request)) |
| `Id` | An id unique on the page, `lucene-suite-{name}-{n}`, also when the same filter renders twice; use it, or it with a suffix, for `id` and `for` |
| `IsDate` | True when the filter's field holds dates |
| `Format(bound)` | A range bound as a form value that binds under any site culture: the number in the invariant culture, or on a date field the ISO date `yyyy-MM-dd` of the UTC ticks; null for an open side |

A template that writes only whitespace is left out, so `<lucene-suite-filters>` holds no empty entry for it.

The template is found by class name only, without the namespace: a filter type of your own with the name of a shipped one, `RangeFilter` for example, renders with the range template, and two of your types with the same class name share one template. Give your types distinct names.

## Overriding the component markup

A view in the site at the same path replaces the package's:

| View | Model |
|---|---|
| `Views/Shared/LuceneSuite/SearchBox.cshtml` | `LuceneSuiteSearchBoxModel` |
| `Views/Shared/LuceneSuite/Hits.cshtml` | `LuceneSuiteHitsModel` |
| `Views/Shared/LuceneSuite/Hits/Default.cshtml` | `SuiteSearchPageHit` |
| `Views/Shared/LuceneSuite/Filters.cshtml` (`<lucene-suite-filters>`) and `Filter.cshtml` (`<lucene-suite-filter>`) | `LuceneSuiteFiltersModel` |
| `Views/Shared/LuceneSuite/Filters/{FilterType}.cshtml` | `LuceneSuiteFilterModel` ([Filter templates](#filter-templates)) |
| `Views/Shared/LuceneSuite/Stats.cshtml` (`<lucene-suite-stats>`), `DidYouMean.cshtml` (`<lucene-suite-did-you-mean>`) and `Interpretation.cshtml` (`<lucene-suite-interpretation>`) | `SuiteSearchPage` |
| `Views/Shared/LuceneSuite/Pagination.cshtml` (`<lucene-suite-pagination>`) | `LuceneSuitePaginationModel` |
| `Views/Shared/LuceneSuite/RuleOutput.cshtml` (`<lucene-suite-rule-output>`) | `SuiteSearchPage` ([Rule output](#rule-output)) |
| `Views/Shared/LuceneSuite/Related.cshtml` (`<lucene-suite-related>` and the related items widget) | `LuceneSuiteRelatedModel` ([Related items](#related-items)) |

To override one, follow the steps in [Overriding the markup](#overriding-the-markup). In a copy of `Hits.cshtml`, render each hit with `@await Html.PartialAsync(Model.TemplateFor(hit), hit)` to keep the hit templates, and keep the [list attributes](#attributes-to-keep), filled from `Model.Search` and `Model.EventsUrl`. In a copy of `Filters.cshtml` or `Filter.cshtml`, write each of `Model.Rendered`, the rendered filter templates in declaration order; `Model.IsEditMode` is true in Page Builder edit mode, where `Rendered` is empty, and `Model.Search` is the search. The result count, Did you mean and pagination views render only when their component has something to show ([Result count, Did you mean and pagination](#result-count-did-you-mean-and-pagination)), so a copy needs no status checks: write the count from `Model.TotalHits` and `Model.RawQuery`, the correction from `Model.DidYouMean!.Text` and `Model.DidYouMeanLink()`, and the page links from `Model.Previous`, `Model.Pages` and `Model.Next`. A copy of `Related.cshtml` renders only when there are related items: write `Model.Heading` (the heading markup, or null), then each of `Model.Hits` with `@await Html.PartialAsync(Model.TemplateFor(hit), hit)`.

## Search root

The search root marks the part of the page that shows one declared search, and carries that search as JSON for [plugins](javascript-server-pages), which then render without a second request. It runs the search like the other components, so a page with a root and the components still records one search.

1. With the tag helpers available (step 1 of [Search box and hits](#search-box-and-hits)), wrap the components in the root:

   ```cshtml
   <lucene-suite-search search="Store">
       <lucene-suite-search-box search="Store" />
       <lucene-suite-filters search="Store" />
       <lucene-suite-hits search="Store" />
   </lucene-suite-search>
   ```

   Or with the HTML helper, which needs `@using XperienceCommunity.Lucene.Suite.Widgets.Assets`:

   ```cshtml
   @using (await Html.LuceneSuite().BeginSearchAsync("Store"))
   {
       @await Html.LuceneSuite().SearchBoxAsync("Store")
       @await Html.LuceneSuite().HitsAsync("Store")
   }
   ```

2. Open `/search?q=lathe` and view the page source. The components sit in `<div class="lucene-suite-search" data-lucene-suite-page="Store">`, which ends with the data block `<script type="application/json" data-lucene-suite-page-data>{"status":"ok",…}</script>`.

| Tag | Attributes |
|---|---|
| `<lucene-suite-search>` | `search` (**required**, the declared name, matched ignoring case); its content goes inside the root |

Both forms write the same markup. `data-lucene-suite-page` holds the name as written in the view. When `MapLuceneSuiteEvents` was called, the root also carries the events endpoint's URL in `data-lucene-suite-events`, which the [hits plugin](javascript#render-hits) uses to send clicks; otherwise the attribute is left out. `BeginSearchAsync` runs the search before it writes the opening tag, and the closing tags are written when the `using` block ends. A name that is not declared throws `InvalidOperationException` naming it.

**The data block** holds what a [search endpoint](search-endpoint#response) that maps the same declared search answers for the page's URL, built by the same code: `status`, `query`, `totalHits`, `page`, `pageSize`, `totalPages`, `hasPrevious`, `hasNext`, `didYouMean`, `searchId`, `sequence`, `filters`, `hits` and `rules`.

- Where the endpoint answers `400` (a `page` or filter value the search rejects), the block is `{"status":"invalid"}`.
- In Page Builder edit mode the block says `notSearched`, without hits.
- When the projected hit data cannot be serialized, the error is logged and the block says `unavailable`, as the endpoint's answer would.
- It is written with the site's JSON options (`Microsoft.AspNetCore.Http.Json.JsonOptions`), but `<`, `>`, `&` and quotes are always escaped, even when the site sets `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, so no query, hit or rule data can close the script element. Browsers never run a `type="application/json"` script, so a strict Content-Security-Policy is unaffected.
- The block holds only what the endpoint sends. Rule custom data is included only with [`IncludeRuleData`](search-endpoint#rule-output).

**The search core.** With `AssetsInLayout` off, the first root of a request also writes `<script type="module" src=".../lucene-suite-search.js">` after its data block, without a nonce; a site with a Content-Security-Policy nonce loads it with `<lucene-suite-scripts nonce="…" />` and `AssetsInLayout` on ([Load them from the layout](#load-them-from-the-layout)). Two roots of the same search on one page each write the data block, and the search still runs once.

## Your own component

To render a declared search with your own markup, a result count or a map for example, inject `SuiteSearchPages` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`, registered by `AddLuceneSuiteWidgets`) and call `GetAsync(HttpContext, name)`:

```cshtml
@inject SuiteSearchPages SearchPages
@{
    var search = await SearchPages.GetAsync(Context, "Store");
}
@if (search.Status == SuiteSearchPageStatus.Ok)
{
    <p>@search.Hits.Count of the results on page @search.Page of @search.TotalPages</p>
}
```

It runs the search the first time it is called on a request and returns the same `SuiteSearchPage` to every later call for that name, from any component, so the page records one search. It never throws for a URL value; a name that is not declared throws `InvalidOperationException` naming it.

The links are same-page query strings (`?q=lathe&brand=Hart`, or `?` alone when they carry nothing) for an `href`. Each holds the query text as the visitor typed it (trimmed; after [natural-language filters](chat-features#what-the-search-returns) turned it into filters, the remaining words with `nl=off`), the filters in declaration order, no `page` (except `LinkToPage`), so the changed search starts at page 1, and, when the search is tracked, `sid` with the next `seq`, so the click continues the search instead of counting a new one. Values are encoded. A filter name is matched ignoring case; one the search does not declare throws `ArgumentException` naming it, and `LinkToggled` throws `ArgumentNullException` for a null `value`. `FormFields` returns raw values; Razor encodes them in `value="@field.Value"`.

| `SuiteSearchPage` member | Meaning |
|---|---|
| `Status` | `NotSearched`, `Ok`, `Invalid` or `Unavailable`, the [states the hits show](#search-box-and-hits) |
| `Query` | The query text as analytics records it (trimmed, lower-cased, emails and long numbers masked), for `data-lucene-suite-query`; empty without text |
| `RawQuery` | The query text as the visitor typed it, trimmed, for display and links; empty without text. Visitor input: Razor encodes it in `@search.RawQuery`. Never record it in analytics; use `Query` |
| `State` | The values of each filter that took effect, by filter name; visitor input, so encode them |
| `Page`, `PageSize`, `TotalPages` | The 1-based page asked for, results per page, and the pages inside the [result window](#result-count-did-you-mean-and-pagination) (0 unless `Ok`) |
| `TotalHits` | The hits across all pages, as the search endpoint's `totalHits`; 0 unless `Ok` |
| `DidYouMean` | The correction, a `SuiteDidYouMean` with `Text` and `Source` ([Did you mean in your own UI](suggestions-ui#did-you-mean-in-your-own-ui)); null without one or unless `Ok` |
| `Interpretation` | What [natural-language filters](chat-features) did: a `SuiteInterpretation` with the applied `Filters` (`Name`, `Label`, `Values`) and the `Text` searched instead; null when the search ran as typed or unless `Ok`. `SearchWordsLink()` is the link that searches the visitor's text as typed |
| `SearchId`, `Sequence` | What the search was recorded under; null when it is not tracked |
| `Hits` | The page's hits in rank order, empty unless `Ok`; a hit a projector left out is absent and the others keep their positions |
| `Synonyms`, `Stopwords` | The words synonyms added and the words left out as stopwords, each once (ignoring case), as the search endpoint's `rules.synonyms` and `rules.stopwords`; empty unless `Ok` |
| `RuleData` | The fired rules' custom data in run order, empty unless `Ok`; set whatever `IncludeRuleData` says ([Rule output](#rule-output)) |
| `Filters` | Every declared filter in declaration order, as the [search endpoint lists them](search-endpoint#response): with options, counts, selection and visibility when `Ok`, otherwise as bound, without options |
| `LinkWith(name, values)` | A link to this search with filter `name` set to `values`; null or empty removes the filter |
| `LinkToggled(name, value)` | A link to this search with `value` removed from filter `name` when it is selected, otherwise added |
| `LinkWithoutFilters()` | A link to this search without any filter |
| `LinkToPage(page)` | A link to page `page` of this search: the query text, every filter, `page` (left out for 1) and the continuation. Throws `ArgumentOutOfRangeException` outside 1 to `TotalPages`; `LinkToPage(1)` never throws, whatever the status |
| `DidYouMeanLink()` | The link that starts a new search for the correction, credited to this search when it is tracked ([Result count, Did you mean and pagination](#result-count-did-you-mean-and-pagination)); null without a correction |
| `FormFields(params except)` | The name and value pairs a GET form writes as hidden inputs to continue this search with its own inputs added: the same fields as a link, without each field `except` names. A name is a declared filter (the form sets it), `q` (a search box's own text), `sid` and `seq` (a form that starts a new search), or `nl` (a form whose text may be turned into filters again); matched ignoring case. Any other name throws `ArgumentException` naming it. `FormFields()` keeps every field |

| `SuiteSearchPageHit` member | Meaning |
|---|---|
| `Data` | The projected object, the same one a search endpoint sends as JSON |
| `Href`, `Tracked` | The link to render and whether it carries a result reference; see [`lucene-suite-hit`](#hit-templates) |
| `ItemGuid`, `Position` | The item GUID, and the 1-based position across pages |
| `Title`, `Url`, `Summary` | The `TitleField`, the safe stored URL without a result reference, and the `SummaryField`; each null when missing |

## Your own search page

When the components' markup does not fit, build the whole page from the page model, as the example store's MVC page does ([One search page, five interfaces](example-store#one-search-page-five-interfaces)). The page runs and records the same declared search as the components, and the Suite still writes the click-tracking attributes, through two attribute helpers:

| Attribute | On | Writes |
|---|---|---|
| `lucene-suite-results="search"` | The result list | On a tracked search, the [list attributes](#attributes-to-keep) of the shipped hits: `data-lucene-suite-results`, `data-lucene-suite-events` (left out when `MapLuceneSuiteEvents` is not mapped), `data-lucene-suite-search`, `data-lucene-suite-sequence` and `data-lucene-suite-query` (`Query`, left out when empty). Nothing on a search that is not tracked (preview, edit mode, not run) |
| `lucene-suite-hit="hit"` | Each hit's `<a>` | The hit's `href` and, on a tracked hit, its tracking attributes ([Hit templates](#hit-templates)) |

1. Make the tag helpers available (step 1 of [Search box and hits](#search-box-and-hits)), and the page model's namespaces: `@using XperienceCommunity.Lucene.Suite.Widgets.Search` and `@using XperienceCommunity.Lucene.Suite.Filters` in the view or in `Views/_ViewImports.cshtml`.
2. Load the click script on the page: `<lucene-suite-scripts />` before `</body>` in the layout ([Load them from the layout](#load-them-from-the-layout)). The components load it themselves; a page without them does not.
3. In a controller, read the search and pass it to the view:

   ```csharp
   using Microsoft.AspNetCore.Mvc;

   using XperienceCommunity.Lucene.Suite.Widgets.Search;

   [Route("search")]
   public sealed class SearchController(SuiteSearchPages pages) : Controller
   {
       [HttpGet("")]
       public async Task<IActionResult> Index() => View(await pages.GetAsync(HttpContext, "Store"));
   }
   ```

4. Write `Views/Search/Index.cshtml`:

   ```cshtml
   @model SuiteSearchPage
   @{
       var search = Model;
   }
   @* The box starts a new search for its text and keeps the filters, so q, sid and seq are left out of its hidden fields. *@
   <form class="site-search" role="search" method="get">
       @foreach (var field in search.FormFields(SuiteSearchUrl.QueryParameter, SuiteSearchUrl.SearchIdParameter, SuiteSearchUrl.SequenceParameter))
       {
           <input type="hidden" name="@field.Key" value="@field.Value" />
       }
       <label for="site-q">Search</label>
       <input id="site-q" type="search" name="@SuiteSearchUrl.QueryParameter" value="@search.RawQuery" maxlength="256" />
       <button type="submit">Search</button>
   </form>
   @if (search.Status == SuiteSearchPageStatus.Invalid)
   {
       <p>This search could not be run. Try different words or remove some filters.</p>
   }
   else if (search.Status == SuiteSearchPageStatus.Unavailable)
   {
       <p>Search is unavailable right now. Please try again later.</p>
   }
   else if (search.Status == SuiteSearchPageStatus.Ok)
   {
       <nav aria-label="Filters">
           @foreach (var filter in search.Filters.Where(filter => filter.Visible && filter.Identifier == FacetFilter.Identifier))
           {
               <h2>@filter.Label</h2>
               <ul>
                   @foreach (var option in filter.Options ?? [])
                   {
                       <li><a href="@search.LinkToggled(filter.Name, option.Value)" rel="nofollow" aria-current="@(option.Selected ? "true" : null)">@option.Label (@option.Count)</a></li>
                   }
               </ul>
           }
       </nav>
       if (search.DidYouMean is { } correction)
       {
           <p>Did you mean <a href="@search.DidYouMeanLink()" rel="nofollow">@correction.Text</a>?</p>
       }
       <p>@search.TotalHits results</p>
       <ol class="site-results" lucene-suite-results="search">
           @foreach (var hit in search.Hits)
           {
               <li>
                   @if (hit.Href is null)
                   {
                       <span>@hit.Title</span>
                   }
                   else
                   {
                       <a lucene-suite-hit="hit">@hit.Title</a>
                   }
               </li>
           }
       </ol>
       @if (search.TotalPages > 1 && search.Page <= search.TotalPages)
       {
           <nav aria-label="Search results pages">
               @for (int number = Math.Max(1, search.Page - 2); number <= Math.Min(search.TotalPages, search.Page + 2); number++)
               {
                   <a href="@search.LinkToPage(number)" rel="nofollow" aria-current="@(number == search.Page ? "page" : null)">@number</a>
               }
           </nav>
       }
   }
   ```

5. Open `/search?q=lathe`. The page shows the facets, the hits and the page links, and a click on a hit sends a beacon to the events endpoint (`POST /lucenesuite/events` by default), visible in the browser's network tab. The view source shows the list attributes on `<ol class="site-results">`.

Every link and field comes from the page model ([Your own component](#your-own-component)), so paging and filtering continue the recorded search and the Did you mean link is credited. For a filter that takes one value, such as a sort or a range, link with `LinkWith(name, [value])`, or write a GET form with `FormFields(name)` and an input named after the filter.

## Overriding the markup

A view in the site at the same path as a package view replaces it, for the server components and the Page Builder widgets alike. The views and their models are listed in [Overriding the component markup](#overriding-the-component-markup).

To override one:

1. Copy the view from the package source, `src/XperienceCommunity.Lucene.Suite.Widgets/Views/Shared/LuceneSuite/` in the [repository](https://github.com/jkerb135/xperience-community-lucene-suite/tree/main/src/XperienceCommunity.Lucene.Suite.Widgets/Views/Shared/LuceneSuite), to the same path in the site project.
2. Make sure the site's `Views/_ViewImports.cshtml` has the lines the package views rely on:

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Components
   @using XperienceCommunity.Lucene.Suite.Widgets.Search
   @addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
   @addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets
   ```

   The Microsoft tag helpers resolve the `~/` script URLs and `asp-append-version`; the Suite's write `lucene-suite-hit` and the components a view nests.
3. Edit the copy, keeping the `data-lucene-suite-*` attributes listed below.

**What you see when it worked:** the page renders your markup, and a click on a tracked result still sends a beacon to the events endpoint (`POST /lucenesuite/events` by default), visible in the browser's network tab.

### Attributes to keep

Click tracking and suggestions find their elements by these attributes:

| Element | Attribute | Value in the shipped `Hits.cshtml` |
|---|---|---|
| Results list | `data-lucene-suite-results` | none (marks the list) |
| Results list | `data-lucene-suite-events` | `Model.EventsUrl`; null turns click beacons off |
| Results list | `data-lucene-suite-search` | `Model.Search.SearchId` |
| Results list | `data-lucene-suite-sequence` | `Model.Search.Sequence` |
| Results list | `data-lucene-suite-query` | `Model.Search.Query`, left out when empty |
| Tracked result link | `data-lucene-suite-item`, `data-lucene-suite-position` | Written by [`lucene-suite-hit`](#hit-templates) on a tracked hit |
| Tracked result link | `data-lucene-suite-title` (optional) | The hit's title, written by [`lucene-suite-hit`](#hit-templates) on a tracked hit that has one. It is the title the click is recorded with, so other text inside the link (a price, a category) stays out of it |
| Search box form | `data-lucene-suite-suggest`, `data-lucene-suite-index`, `data-lucene-suite-min-length` | See [Search box suggestions](suggestions-ui#search-box-suggestions) |
| Search box form | `lang`, `data-lucene-suite-strings` | `Model.Language` and `Model.ScriptStrings`: the page language and the scripts' strings in it, with or without suggestions. See [Localization › What the search box carries](localization#what-the-search-box-carries) |

The list attributes are only on a tracked search (`Model.Search.SearchId` is not null), so preview clicks are never recorded. A list of your own gets all five from [`lucene-suite-results`](#your-own-search-page) instead of writing them.

`data-lucene-suite-query` becomes the query text of the contact's *Search result clicked* activity ([Analytics client contract › Click text](analytics-client-contract#click-text-contract-v2)). It is `SuiteSearchPage.Query`, never `RawQuery`: the query text as the Suite records it, trimmed, lower-cased, whitespace collapsed, email addresses replaced by `{email}` and long digit runs by `{number}`, cut to 256 characters, and empty when the search has no query text.

### Class names

The results and filters ship **without CSS** (except the Did you mean line, see [Styling the Did you mean line](suggestions-ui#styling-the-did-you-mean-line)); style these classes yourself:

| Component | Classes |
|---|---|
| Search box | `lucene-suite-search-box`, `__fields`, `__label`, `__label-text`, `__input`, `__submit` |
| Results | `lucene-suite-results`, `__status`, `__list`, `__item`, `__title`, `__summary`, `__placeholder`; Did you mean `lucene-suite-did-you-mean`; paging `lucene-suite-pagination`, `__list`, `__previous`, `__page`, `__next`; rule output `lucene-suite-rule-output__note` |
| Filters | `lucene-suite-facets`, `__group`, `__title`, `__list`, `__item`, `__link`, `__link--selected`, `__label`, `__count`, `__state`, `__placeholder`; the [filter components](#filters) also `__clear` and `__clear-all` |
| Range filter | `lucene-suite-range`, `__form`, `__fields`, `__legend`, `__label`, `__input`, `__submit`, `__clear` |
| Sort filter | `lucene-suite-sort`, `__label`, `__select`, `__submit` |
| Related items | `lucene-suite-related`, `__heading` (the widget's heading), `__list`, `__item`, `__placeholder` (the widget's editor notice) |

Suggestions ship with `lucene-suite-suggest.css`; their classes and CSS custom properties are listed in [Suggestion classes and theming](suggestions-ui#suggestion-classes-and-theming).

## Scripts and styles

All are under `/_content/XperienceCommunity.Lucene.Suite.Widgets/`. They are dependency-free ES modules with no inline script or style, so a strict Content-Security-Policy works. Each script has a type file (`.d.ts`) beside it for your editor and for TypeScript: [JavaScript search › Use the types](javascript#use-the-types-in-typescript-or-checked-javascript).

| File | Referenced by | Purpose |
|---|---|---|
| `lucene-suite.js` | `lucene-suite-results.js`, `lucene-suite-search.js`, `lucene-suite-hits.js`, `lucene-suite-autocomplete.js`; your own UI | Analytics client: `loadSettings` (one shared request per settings URL; a failed one is requested again), `createSearchTracker`, `sendClick`, `sendConversion`, `newGuid`, `formatResultReference`, `parseResultReference`, `norm`, `osa`, `typo`. Also `pageLanguage(element)` (the `lang` of the element or its nearest ancestor that has one, else the document's, in canonical form; `""` when neither is set or the value is no valid language tag), `isSearchId(value)` (a GUID other than the empty one), `isGuid(value)` (whether a value is a string GUID, with or without hyphens) and `editQuery(href, edit)` (`href` with its query string changed by `edit(params)`, a `URLSearchParams`; path, other keys and fragment stay, and a relative URL stays relative). `isBackingOff(url, budget)`, `backoffWait(url, budget)` and `noteRateLimit(url, answer)` share the page's wait after a `429` ([JavaScript search › Waiting after a 429](javascript#waiting-after-a-429)) |
| `lucene-suite-results.js` | the hits component, when it renders at least one tracked link and the events endpoint is mapped; with `AssetsInLayout`, the [layout helper](#load-them-from-the-layout) instead; `lucene-suite-hits.js` | Sends a click beacon when a tracked result link is clicked or middle-clicked, titled with the link's `data-lucene-suite-title`, else its text ([Attributes to keep](#attributes-to-keep)), then dispatches the `lucene-suite:hit-click` event ([JavaScript search › DOM events](javascript#dom-events)). A page that loads it twice (two URLs, a version suffix) still sends one beacon per click. Exports `clickPayload`, `clip`. |
| `lucene-suite-search.js` | your own page, with a root element marked `data-lucene-suite-endpoint`; the first [search root](#search-root) of a request; with `AssetsInLayout`, the [layout helper](#load-them-from-the-layout) instead | Search core for a [search endpoint](search-endpoint): store, plugins, URL sync and tracking, and sections that follow the main search (`data-lucene-suite-follow`, [Several sections on one page](javascript#several-sections-on-one-page)). Also runs plugins on server-rendered pages from a search root's data ([JavaScript on server-rendered pages](javascript-server-pages)). See [JavaScript search](javascript). |
| `lucene-suite-hits.js` | your own page module, next to `lucene-suite-search.js` | Hit list plugin for the search core: `createHitsPlugin`, `hitLink`. Loads `lucene-suite-results.js` for click beacons. See [JavaScript search › Render hits](javascript#render-hits). |
| `lucene-suite-autocomplete.js` | your own page module, for a search form | Autocomplete over several sources: `createAutocomplete`, the sources `suggestionsSource`, `typeAheadSource` and `recentSearchesSource`, and `clearRecentSearches`. Imports `lucene-suite.js`, `lucene-suite-hits.js` (and with it the click script) and `lucene-suite-suggest.js`. See [Autocomplete](autocomplete). |
| `lucene-suite-suggest.js` | the first search box with suggestions on a page; with `AssetsInLayout`, the [layout helper](#load-them-from-the-layout) instead | Suggestions combobox: `fetchSuggestions`, `createSuggestState`, `enhanceSearchBox`, `autoInit`, `MAX_INPUT_LENGTH`. A picked suggestion dispatches the `lucene-suite:suggestion` event ([JavaScript search › DOM events](javascript#dom-events)) |
| `lucene-suite-text.js` | `lucene-suite-suggest.js`, `lucene-suite-autocomplete.js` | The modules' visitor text in the form's language: the `translations` option, the form's `data-lucene-suite-strings`, the shipped English. Its `Translations` type is re-exported by `lucene-suite-autocomplete.js` ([Localization › Strings in JavaScript](localization#strings-in-javascript)) |
| `lucene-suite-suggest.css` | the same, unless `SuggestionStyles = false` | Suggestion list styling and the spacing of the [Did you mean](suggestions-ui#styling-the-did-you-mean-line) line |

Using `lucene-suite.js` from your own front end is walked through in [Analytics from code › Custom front end with analytics](analytics-from-code#custom-front-end-with-analytics).

### Load them from the layout

By default each widget writes its own tags where it renders: the first search box with suggestions writes the stylesheet `<link>` and the suggestions `<script>` into the page body, and the results write the click script. To load them once from the layout instead, as Kentico's `<page-builder-styles />` and `<page-builder-scripts />` do for Page Builder:

1. Turn the widgets' own tags off in `Program.cs`:

   ```csharp
   builder.Services.AddLuceneSuiteWidgets(options => options.AssetsInLayout = true);
   ```

2. Add the two helpers to the layout. The tag helpers come with `@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets` in `_ViewImports.cshtml`:

   ```cshtml
   <head>
       ...
       <page-builder-styles />
       <lucene-suite-styles />
   </head>
   <body>
       ...
       <page-builder-scripts />
       <lucene-suite-scripts />
   </body>
   ```

   The HTML helper form needs `@using XperienceCommunity.Lucene.Suite.Widgets.Assets`: `@Html.LuceneSuite().Styles()` and `@Html.LuceneSuite().Scripts()`.

**A site with a strict Content-Security-Policy must load them from the layout.** The tags the widgets and components write themselves carry no nonce, so a nonce-based policy blocks them. Turn `AssetsInLayout` on and pass the nonce to the helpers: `<lucene-suite-scripts nonce="@nonce" />`.

What they write:

- `<lucene-suite-styles />` writes the `lucene-suite-suggest.css` link, or nothing when `SuggestionStyles` is `false`.
- `<lucene-suite-scripts />` writes `lucene-suite-suggest.js`, then `lucene-suite-results.js`, then `lucene-suite-search.js`, on every page, like Kentico's helper. Each binds only to its own markup (the search core to [search roots](#search-root) and `data-lucene-suite-endpoint` roots), so a page without widgets is unaffected. A search box or results swapped in later, for example by htmx, works without a full page load.
- Each URL carries the site's path base and a file-version query string, as `asp-append-version` writes it.
- Each helper writes once per request; a second one on the page writes nothing.
- Both take a Content-Security-Policy nonce: `<lucene-suite-scripts nonce="@nonce" />` or `@Html.LuceneSuite().Scripts(nonce)`.

When it worked, view the page source: the link is in `<head>`, the three scripts are before `</body>`, and the widgets' markup has no `<link>` or `<script>`.

With `AssetsInLayout = true` and no `<lucene-suite-scripts />`, nothing loads the scripts: search boxes lose suggestions and result clicks are not recorded. A widget added in the Page Builder while editing gets its suggestions after the page reloads.

### Related pages

- [Widgets](widgets)
- [Suggestions and Did you mean UI](suggestions-ui)
- [Registered filters](registered-filters)
- [Search endpoint](search-endpoint)
- [JavaScript on server-rendered pages](javascript-server-pages)
- [Localization](localization)
