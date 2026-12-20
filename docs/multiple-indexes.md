---
title: One index or several
parent: Developers
nav_order: 42
---

# One index or several

Every Suite search runs on one index, with that index's rules, synonyms, stopwords, index settings and reports. Most sites need one index per kind of document. A federated search runs several searches with one request when visitors need results from more than one index at once.

## When one index is enough

Keep documents in one index when they share their fields and are searched together:

- **Languages.** One index can hold every language variant of a page. The Suite limits each search to the page's language ([Localization](localization)), so a German visitor sees German pages without a second index.
- **Content kinds that are searched together.** Heartwood's products and journal articles are in one index. A `Type` facet separates them, and filters that apply to only one kind are declared with `ForContentTypes` ([Registered filters](registered-filters)).
- **Access.** Secured and public pages can share an index. Each document records who may see it, and every search filters by the visitor's access ([Secured content](secured-content)).

## When to add an index

Add an index when the documents differ in the data a search reads:

- **A language with its own market or tuning.** A language whose pages carry another price, currency or availability, or that needs its own synonyms, stopwords and reports (British spellings next to American ones), gets its own index. The index holds that language only, and every other index leaves it out.
- **Different documents.** Content with other fields, such as PDF documents next to web pages, gets its own document class and index.
- **Rebuild cost.** Each index rebuilds on its own. Content that is slow to index, or that changes often, does not hold up the rebuild of the rest when it has its own index.

Each index needs its searched fields (in the admin's **Index settings**, or `LuceneSuite:SearchFields`). It also has its own tuning: rules, synonyms and stopwords made for one index do not apply to another. Search reports are per index too.

## Example: a language index

Heartwood sells in US English (`en`) and German (`de`) in dollars, and in British English (`en-GB`) in pounds. `en-GB` is a content language of its own, falling back to English, and has its own index, `HeartwoodUK`. The main `Heartwood` index keeps `en` and `de`.

| Part | Where |
|---|---|
| The market of each language: its index, currency symbol, price, price buckets and languages | `Indexing/HeartwoodMarket.cs` |
| The strategy, which prices each page in its language's market | `Indexing/HeartwoodIndexingStrategy.cs` |
| The indexes, created at startup with their markets' languages | `Indexing/HeartwoodIndexSeeder.cs` |
| The searched fields, the declared search `Store en-GB`, the suggestion indexes, the projectors | `Features/Search/Setup/HeartwoodSearchRegistration.cs`, `Program.cs` |
| The header's type-ahead endpoint for `en-GB` pages | `Program.cs`, `Features/Search/Setup/HeartwoodSearches.cs` (`HeaderApiPathFor`) |
| The British spelling synonyms of `HeartwoodUK` | `Features/Search/Synonyms/BritishSpellingSynonymSeeder.cs` |
| The language switch, which keeps the search text | `Features/Pages/LanguageSwitch/` |
| The language, the `en-GB` variants with British spellings and GBP prices, the `en-GB` search page | `seed/british.py`, `seed/data.py` (`BRITISH_SPELLINGS`, `GBP_PRICES`), `seed/pagebuilder.py` |

1. One strategy writes both indexes. Each page's language picks its market: an `en-GB` product page is written with its product's `ProductPriceGBP` as the price, bucketed in pounds (Under £40, £40 – £119, £120 – £239, £240 and up); every other language is priced in dollars. A product without a GBP price is not sold in the UK, so `HeartwoodUK` leaves it out. Prices are never converted.

   ```csharp
   public static HeartwoodMarket For(string? languageName) =>
       string.Equals(languageName, BritishEnglish, StringComparison.OrdinalIgnoreCase) ? UnitedKingdom : UnitedStates;
   ```

2. Each index holds its market's languages only. The index seeder gives `Heartwood` every site language but `en-GB`, and `HeartwoodUK` only `en-GB`. It also turns off Kentico Lucene's **Use language fallbacks** (`LuceneIndexModel.UseLanguageFallbacks = false`), so an English page never reaches the British index, not even for a page without a British version ([Localization › Pages without a translation](localization#pages-without-a-translation)).
3. Each document stores the currency symbol of its price (`CurrencySymbol`). The product projector formats the price with that symbol in the document's culture, so an `en-GB` hit shows pounds whatever the visitor's browser.
4. The store search is declared twice, over each index, with the same filters and settings: `Store` and `Store en-GB`. The `en-GB` variant of the search page is on the Search page template with **Search** set to `Store en-GB`, so `/en-GB/search` is the same page searching the British index; its searches are recorded under `Store en-GB`, in the `HeartwoodUK` index's reports. The header and the search box suggest from the page language's index (`SuggestionIndexes` lists both). The category and journal pages do the same in code: a bound search always runs on its definition's index, so `HeartwoodSearches.ShopFor` and `JournalFor` return the definition over the page language's index.
5. Synonyms, stopwords, Did you mean and typo tolerance are per index. `HeartwoodUK` gets two-way synonyms between British and US spellings (colour and color, grey and gray, centre and center, centres and centers, centring and centering, stabilise and stabilize), created on startup once, so a visitor who types either spelling finds the other.
6. The footer's language switch links to the same page under each language's prefix with the search text (`q`) alone. Filters, paging and the search's continuation stay behind: the other language may search another index, so the switch starts a new search.

To try it:

1. With Heartwood running and `XBYK_MANAGEMENT_SECRET` set (see the example's README), run the seed scripts that add the GBP price field to the product type, then the language and the `en-GB` variants:

   ```powershell
   cd examples/LuceneSuite/seed
   python model.py
   python british.py
   ```

2. Restart Heartwood. Its start creates `HeartwoodUK` over `en-GB`, builds it, and adds the British spelling synonyms.
3. Open `/search?q=gouge` and select **English (UK)** in the footer. The page becomes `/en-GB/search?q=gouge`, with prices and price choices in pounds.

## Federated search

A federated search answers one request with the results of several declared searches. Each search keeps its index, rules, synonyms, typo tolerance, filters, access and page size. The results come back as one group per search; they are not merged into one list, because scores from different indexes are not comparable.

1. Declare the searches with `AddLuceneSuiteSearch` ([Server components › Declare a search](components#declare-a-search)), then the federated search, which names them in the order of the groups:

   ```csharp
   builder.Services.AddLuceneSuiteSearch("Pages", SiteSearches.Pages);
   builder.Services.AddLuceneSuiteSearch("Documents", SiteSearches.Documents);
   builder.Services.AddLuceneSuiteFederatedSearch("Everything", "Pages", "Documents");
   ```

2. Map it by name, as a declared search is mapped:

   ```csharp
   app.MapLuceneSuiteSearch("/api/everything", "Everything");
   ```

3. Start the site and open `/api/everything?q=leave`:

   ```json
   {
     "query": "leave",
     "groups": [
       { "name": "Pages", "result": { "status": "ok", "totalHits": 3, "hits": [ … ], … } },
       { "name": "Documents", "result": { "status": "ok", "totalHits": 1, "hits": [ … ], … } }
     ]
   }
   ```

Each `result` is the response the search's own endpoint gives for page 1 of the same text ([Search endpoint › Response](search-endpoint#response)), with its own `status`. When one search fails, its group answers `unavailable` and the other groups still have their hits.

The request takes `q` and `lang` only. `lang` is resolved for each index as on a single search. Any other key gets 400, because filters, pages and search IDs belong to one search; link to the search's own page or endpoint for more results.

| Behavior | Federated search |
|---|---|
| Visitor and access | Each search runs for the same visitor, with the same member access as a single search |
| Caching | Every response is `no-store`, like a single search's |
| Rate limit | One request takes one permit of `SearchesPerMinute` per search it runs, as that many single requests would ([Search endpoint › Rate limit](search-endpoint#rate-limit)) |
| Analytics | Each group's search is recorded in its own index's reports, under its own search ID, with the federated name as its source. Each hit's `sr` refers to its group's search, so a click counts for the index that holds the hit |
| Startup | A federated search that names a search not declared in code, or an invalid one, stops startup with an `OptionsValidationException` naming both. Its name must differ from every other search's |

Heartwood keeps products and journal articles in one index, so it has no federated search; its sections page shows two sections of one index ([Example store › The sections page](example-store#the-sections-page)). The [intranet example](example-store#intranet-example) keeps its pages and its PDF documents in two indexes, because their fields differ, and its search page shows both through the federated search `Everything` at `/api/search` ([Searching PDF documents](documents-index)).

### Related pages

- [Search endpoint](search-endpoint)
- [Server components › Declare a search](components#declare-a-search)
- [Typed documents](typed-documents)
- [Secured content](secured-content)
