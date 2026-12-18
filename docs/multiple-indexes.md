---
title: One index or several
parent: Developers
nav_order: 42
---

# One index or several

Every Suite search runs on one index, with that index's rules, synonyms, stopwords, index settings and reports. Most sites need one index per kind of document. A federated search runs several searches with one request when visitors need results from more than one index at once.

## When one index is enough

Keep documents in one index when they share their fields and are searched together:

- **Languages.** One index holds every language variant of a page. The Suite limits each search to the page's language ([Localization](localization)), so a German visitor sees German pages without a second index.
- **Content kinds that are searched together.** Heartwood's products and journal articles are in one index. A `Type` facet separates them, and filters that apply to only one kind are declared with `ForContentTypes` ([Registered filters](registered-filters)).
- **Access.** Secured and public pages can share an index. Each document records who may see it, and every search filters by the visitor's access ([Secured content](secured-content)).

## When to add an index

Add an index when the documents differ in the data a search reads:

- **Markets.** The same page has a different price, currency or availability in another market. Language variants hold translated text; they are not made for prices that differ while the text stays the same.
- **Different documents.** Content with other fields, such as PDF documents next to web pages, gets its own document class and index.
- **Rebuild cost.** Each index rebuilds on its own. Content that is slow to index, or that changes often, does not hold up the rebuild of the rest when it has its own index.

Each index needs its searched fields (in the admin's **Index settings**, or `LuceneSuite:SearchFields`). It also has its own tuning: rules, synonyms and stopwords made for one index do not apply to another. Search reports are per index too.

## Example: a market index

Heartwood sells to the United States in dollars and to the United Kingdom in pounds. The UK market has its own index, `HeartwoodUK`, over the same English product and journal pages:

| Part | Where |
|---|---|
| The market: its index, currency symbol, price and price buckets | `Indexing/HeartwoodMarket.cs` |
| The UK strategy: the Heartwood strategy with the UK market's prices | `Indexing/HeartwoodUkIndexingStrategy.cs`, `Indexing/HeartwoodIndexingStrategy.cs` (`Market`) |
| The index, created at startup in English only | `Indexing/HeartwoodIndexSeeder.cs` |
| The searched fields, the declared search `Store UK`, the projectors | `Features/Search/Setup/HeartwoodSearchRegistration.cs`, `Program.cs` |
| The page `/search/uk` | `Features/Search/SearchController.cs`, `Views/Search/Mvc.cshtml` |
| The GBP price of each product | `seed/model.py` (the `ProductPriceGBP` field), `seed/data.py` (`GBP_PRICES`), `seed/content.py` |

1. The UK strategy derives from the Heartwood strategy and changes only the market. It writes each product's `ProductPriceGBP` as the price and buckets the price in pounds (the store page offers Under £40, £40 – £120, £120 – £240 and £240 and up). A product without a GBP price is not sold in the UK, so the UK index leaves it out; the US index keeps it. Prices are never converted.

   ```csharp
   public sealed class HeartwoodUkIndexingStrategy(…) : HeartwoodIndexingStrategy(…)
   {
       public new const string IndexName = "HeartwoodUK";

       protected override HeartwoodMarket Market => HeartwoodMarket.UnitedKingdom;
   }
   ```

2. Each document stores the currency symbol of its price (`CurrencySymbol`). The product projector formats the price with that symbol, so a UK hit shows pounds whatever the visitor's browser or language.
3. The store search is declared twice, over each market's index, with the same filters and settings. Pages, endpoints and reports keep the two apart: the UK searches are recorded under `Store UK`, in the `HeartwoodUK` index's reports.
4. `/search/uk` renders the MVC interface over `Store UK`. The market is in the path, not in a query parameter: the search's own links and forms keep the path, but they carry only the search's own parameters. **US prices** and **UK prices** links switch between `/search/mvc` and `/search/uk` with the same search text; the switch starts a new search, since each market's search is recorded separately.

To try it:

1. Start Heartwood. Its first start creates `HeartwoodUK` and builds it; until the products have GBP prices, it holds only the journal articles.
2. With Heartwood running and `XBYK_MANAGEMENT_SECRET` set (see the example's README), run the seed scripts that add the field and the prices:

   ```powershell
   cd examples/LuceneSuite/seed
   python model.py
   python content.py
   ```

   Saving a product's GBP price reindexes the pages that link it, so the products appear in `HeartwoodUK`. If Heartwood was not running, open Kentico's **Lucene Search** application and select **Rebuild** on the `HeartwoodUK` row instead.
3. Open `/search/uk?q=gouge`.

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
