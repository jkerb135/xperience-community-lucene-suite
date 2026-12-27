---
title: Search endpoint
parent: Developers
nav_order: 40
---

# Search endpoint

Map a JSON search for a browser, an app or another front end with one call. The Suite owns the request: it checks the query string and answers 400 for a mistake, pages inside the result window, records the search in [Search reports](search-reports) with the same rules as the search page, applies rules, limits requests per client IP, and sends only the data your [projectors](#projectors) return, with safe links.

The endpoint searches a [registered-filter definition](registered-filters#declare-a-search). To render the endpoint's search on the server too, [declare it](#map-a-declared-search) and place the [server components](components) or the [Page Builder widgets](widgets#page-builder-widgets).

To build a search page on an endpoint in the browser, the Suite's JavaScript core sends the requests, keeps the URL and the analytics IDs in step, and leaves the rendering to your plugins: see [JavaScript search](javascript).

## Map an endpoint

1. Register the services in `Program.cs`, in this order: `AddKenticoLucene`, `AddLuceneSuite`, `AddLuceneSuiteWidgets` ([Getting started](getting-started)).
2. Keep the definition in a static field, so it is created once. [`StoreDocument`](typed-documents#declare-a-document-class) is the document class of the index:

   ```csharp
   public static class StoreSearches
   {
       public static readonly SuiteSearchDefinition<StoreDocument> Store = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
           .Filter<FacetFilter>("brand", d => d.Brand)
           .Filter<RangeFilter>("price", d => d.Price)
           .Filter<TermFilter>("sku", d => d.Sku));
   }
   ```

3. After `var app = builder.Build();`, map the endpoint:

   ```csharp
   app.MapLuceneSuiteSearch("/api/store", StoreSearches.Store);
   ```

4. Start the site and open `/api/store?q=lathe`. The response is JSON with `"status": "ok"` ([Response](#response)).

Mapping checks the document type, the definition, the [options](#endpoint-options) and that the index has [search fields](getting-started#search-fields-are-required). A problem throws `InvalidOperationException` with a message that names it, so the site fails at startup instead of on the first request. Mapping without `AddLuceneSuiteWidgets` throws too.

`MapLuceneSuiteSearch` returns the endpoint's `RouteHandlerBuilder`; see [Authorization, CORS and names](#authorization-cors-and-names).

### Map a declared search

A search the site also renders on its pages is declared once by name ([Server components › Declare a search](components#declare-a-search)) and mapped by that name, so the endpoint and the pages share the definition and settings:

1. Declare the search in `Program.cs`, after `AddLuceneSuiteWidgets`:

   ```csharp
   builder.Services.AddLuceneSuiteSearch("Store", StoreSearches.Store, options => options.PageSize = 12);
   ```

2. After `var app = builder.Build();`, map it with `MapLuceneSuiteSearch(pattern, searchName)`:

   ```csharp
   app.MapLuceneSuiteSearch("/api/search", "Store");
   ```

3. Start the site and open `/api/search?q=lathe`. The response is JSON with `"status": "ok"`.

The endpoint has the declaration's [options](#endpoint-options); the mapping takes none. The name is matched ignoring case; a name that is not declared throws `InvalidOperationException` naming it at mapping. One declared search can be mapped at several patterns. Its searches are recorded under the declared name, from its endpoints and its pages alike, whatever `WithName` the endpoint carries ([Tracking](#tracking)).

### Map a federated search

`MapLuceneSuiteSearch(pattern, name)` also maps a federated search, declared with `AddLuceneSuiteFederatedSearch(name, searchNames)`: one request runs each named search with the same `q` and answers one group per search, each with this page's response. See [One index or several › Federated search](multiple-indexes#federated-search).

## Query string

The endpoint reads two kinds of keys, matched ignoring case:

- **The declared filter names**, such as `brand=Hart&brand=Anvil` or `price=10..200`. The values each filter type reads are in [Registered filters › Shipped filter types](registered-filters#shipped-filter-types).
- **The reserved names**:

| Key | Value | Meaning |
|---|---|---|
| `q` | Text, at most 256 characters after trimming | The query text. Without `q` and without a filter value the endpoint does not search ([Endpoint options](#endpoint-options), `SearchOnEmptyQuery`). |
| `page` | A whole number from 1 to 1 000 ÷ page size (rounded down) | The 1-based page. Default 1. |
| `sid` | A GUID other than the empty GUID | The search ID to continue; needs `seq`. See [Tracking](#tracking). |
| `seq` | A whole number from 1 to 10 000 | The sequence of this request within `sid`; needs `sid`. |
| `submit` | `1` | The visitor submitted this search (Enter or a button) rather than paging or filtering. |
| `dym` | A GUID other than the empty GUID | The `searchId` of the search whose Did you mean suggestion the visitor followed. |
| `sr` | Anything | Accepted and ignored: it belongs to the page a result link opens ([Analytics from code › Conversions on a later page](analytics-from-code#conversions-on-a-later-page)). |
| `relatedTo` | A GUID other than the empty GUID | The `ItemGuid` of an item whose related items are searched instead of text; send it without `q`. Never recorded ([Related items](related-items#search-from-the-endpoint)). Not on a type-ahead endpoint. |
| `nl` | `off` | Search the text as typed, without [natural-language filters](chat-features). Pages and the script store carry it in every link after an interpretation. |
| `lang` | A BCP 47 tag, such as `de-DE`: at most 35 letters, digits and hyphens | The page's language. On an index with several languages the search shows only the index language it names, and every language when it names none; elsewhere it is ignored ([Localization › Indexes with several languages](localization#indexes-with-several-languages)). |

An empty value of a declared filter (`brand=`, or the sort form's relevance option `sort=`) is ignored, as if the key were absent.

A value for a filter that is inactive ([Registered filters › Filters that depend on other filters](registered-filters#filters-that-depend-on-other-filters)) is ignored, not rejected: whether a filter is active depends on the other values.

### Requests that get 400

The endpoint answers `400` with `application/problem+json` when the query string has:

- a key that is neither reserved nor a declared filter, such as `colour=red`;
- a filter value the filter type does not bind, such as `price=abc` ([Registered filters › Values that do not bind](registered-filters#values-that-do-not-bind));
- more than 20 values for one filter, or a filter value longer than 256 characters (a page does not run such a search either: it shows "This search could not be run. Try different words or remove some filters.");
- a filter whose values would take the request past 20 typed filters;
- `q` longer than 256 characters, or a `page`, `sid`, `seq`, `submit`, `dym` or `nl` value outside the table above;
- `seq` without `sid`, or `sid` without `seq`;
- `relatedTo` that is not a GUID, is the empty GUID or is given more than once, or `relatedTo` together with `q`;
- a reserved key other than `sr` and `lang` given more than once;
- on an index with several languages, a `lang` given more than once, that is not a tag, or that names several languages of the index none of which is Kentico's preferred language ([Localization › Indexes with several languages](localization#indexes-with-several-languages)).

The `errors` object names each offending key with a short message. It never repeats a value from the request. It names at most 10 keys: when more keys are wrong, the undeclared keys that do not fit are counted under one `unknown` entry, and an undeclared key longer than 64 characters is only counted.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "detail": "The query string does not fit this search.",
  "errors": {
    "price": ["One or more values do not fit this filter."],
    "colour": ["This search has no such parameter."]
  }
}
```

## Response

A request that passes the checks gets `200` with this body:

```json
{
  "status": "ok",
  "query": "lathe",
  "totalHits": 23,
  "page": 1,
  "pageSize": 10,
  "totalPages": 3,
  "hasPrevious": false,
  "hasNext": true,
  "didYouMean": null,
  "searchId": "0f8fad5b-d9cb-469f-a165-70867728950e",
  "sequence": 1,
  "filters": [
    {
      "name": "brand", "identifier": "XperienceCommunity.LuceneSuite.Facet", "label": "Brand", "active": true, "visible": true, "value": null, "data": null,
      "options": [
        { "value": "Copperleaf", "label": "Copperleaf", "count": 14, "selected": false },
        { "value": "Hart", "label": "Hart", "count": 9, "selected": false }
      ]
    }
  ],
  "hits": [
    {
      "itemGuid": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
      "position": 1,
      "sr": "0f8fad5bd9cb469fa16570867728950e.1.1",
      "pinnedBy": null,
      "type": "Store.ProductPage",
      "data": { "title": "Midi lathe", "url": "/shop/lathes/midi-lathe", "summary": null }
    }
  ],
  "rules": {
    "synonyms": ["oil", "wax"],
    "stopwords": ["the"],
    "data": []
  }
}
```

| Field | Meaning |
|---|---|
| `status` | `ok`; `notSearched` when there is no text and no filter value and the endpoint does not browse all; `unavailable` when the search or a [projector](#failures) failed. The failure is logged (at most one entry a minute per endpoint), and the response has no hits. |
| `query` | The query text, trimmed. |
| `totalHits` | Matching documents. |
| `page`, `pageSize` | The page and the results per page. |
| `totalPages` | Pages inside the result window of 1 000 results. |
| `hasPrevious`, `hasNext` | Whether a previous or next page exists. |
| `didYouMean` | `null`, or `{ "text": …, "query": … }`: the suggested text and the query string of a new search for it (for example `?q=lathe`), marked with `dym` when the search was tracked. Append `query` to the endpoint's path. |
| `searchId`, `sequence` | The search ID and sequence this request was recorded under; both `null` when it was not tracked. |
| `filters` | One entry per declared filter, in declaration order: `name`, `identifier` (the filter type's registered identifier), `label` (the declared heading, else the name; [Registered filters › Labels](registered-filters#labels); translated as in [Localization › Translate your labels](localization#translate-your-labels)), `active`, `visible` ([Registered filters › Show only the filters that can match](registered-filters#show-only-the-filters-that-can-match)), `value` (the bound value; for a `CustomFilter`, the request values it took), `data` (the filter type's static data, such as a range's bounds) and `options` (facet values with counts, sort choices, a Boolean filter's option; `null` for other types, inactive filters, and `notSearched` and `unavailable` responses; [Registered filters › Filter options](registered-filters#filter-options)). Each option has `value`, `label`, `count` and `selected`. Render `label` as text, never as HTML. Sort and Boolean option labels are translated like the headings; facet values are not. A sort's relevance option is labeled with the search's `RelevanceLabel`, else with the [`Sort.Relevance`](localization#keys) string in the language Kentico resolves for the request URL. |
| `hits` | The hits of this page, best first. |
| `rules` | What synonyms, stopwords and rules did to the search ([Rule output](#rule-output)); `null` for `notSearched` and `unavailable`. |
| `interpretation` | Only when [natural-language filters](chat-features#what-the-search-returns) turned the sentence into filters: `filters` (each `name`, `label` and the raw `values` applied) and `text` (the words searched instead; empty for none). Render both as text. |

Each hit has:

| Field | Meaning |
|---|---|
| `itemGuid` | The item GUID, or `null`. |
| `position` | 1-based position across pages: the first hit of page 2 at 10 per page is 11. |
| `sr` | The [result reference](analytics-client-contract) for a link that can lead to a conversion; `null` when the search was not tracked or the link leaves the site. |
| `pinnedBy` | The ID of the rule that pinned the hit, or `null`. |
| `type` | The content type code name, or `null`. |
| `data` | What the hit's [projector](#projectors) returned. Without a projector, the default projection below. |
| `data.title`, `data.summary` | Default projection: the stored fields set by `TitleField` and `SummaryField` ([Endpoint options](#endpoint-options)), or `null`. |
| `data.url` | Default projection: the stored field set by `UrlField`: a `~/` path becomes a site path (with the application's path base), and an `http` or `https` URL is kept. Anything else, such as `javascript:` or `//other.host`, is `null`, by the same check the results component uses. |

No other stored field leaves the server. `itemGuid`, `position`, `sr`, `pinnedBy` and `type` always come from the Suite, whichever projector runs; `sr` follows the `UrlField` link.

### Rule output

`rules` has three lists:

| Field | Meaning |
|---|---|
| `synonyms` | The words [synonyms](rules-and-synonyms#synonyms) added to the search, each once (compared ignoring case). |
| `stopwords` | The words removed from the search as [stopwords](rules-and-synonyms#stopwords), each once (compared ignoring case). |
| `data` | The [custom data](rules-and-synonyms#custom-data) of the fired rules, in run order, as `{ "ruleId": 6, "data": { … } }`. Empty unless the endpoint sets `IncludeRuleData` ([Endpoint options](#endpoint-options)). |

Both word lists come from the visitor's own text. Rule custom data is written by marketers in the admin and may hold notes never meant for visitors, so the endpoint sends it only when you opt in:

```csharp
app.MapLuceneSuiteSearch("/api/search", StoreSearches.Store, options => options.IncludeRuleData = true);
```

With it, `/api/search?q=gouge` on the example store answers `"data": [{ "ruleId": 6, "data": { "banner": "Free sharpening with every gouge" } }]`, where `ruleId` is the gouge rule's ID in your database.

Turning it on sends every fired rule's custom data to anyone who can call the endpoint: visitors' browsers, and pages on other origins that your CORS policy allows ([Authorization, CORS and names](#authorization-cors-and-names)). Turn it on only when every rule's custom data on that index is fit for visitors to read, and render it as text, never as HTML.
{: .warning }

## Projectors

A projector decides what `data` holds for a hit, for example a product card with its image and price. Only what it returns leaves the server.

1. Write a class that derives from `SuiteHitProjector<TDocument, THit>` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Projection`). `TDocument` is the endpoint's document type; `THit` is the data to send:

   ```csharp
   public sealed record ProductCard(string? Title, string? Url, string? Image, string? Price);

   public sealed class ProductProjector : SuiteHitProjector<StoreDocument, ProductCard>
   {
       public override ValueTask<IReadOnlyList<ProductCard?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<StoreDocument>> hits, SuiteProjectionContext context,
           CancellationToken cancellationToken) =>
           ValueTask.FromResult<IReadOnlyList<ProductCard?>>([.. hits.Select(hit => new ProductCard(
               hit.Document.Title,
               context.Link(hit.Document.Url),
               context.Link(hit.Document.Image),
               hit.Document.Price?.ToString("C0", CultureInfo.GetCultureInfo("en-US"))))]);
   }
   ```

2. Register it in `Program.cs`, for a content type, for a [reusable field schema](#projectors-for-a-reusable-field-schema) or for the whole index:

   ```csharp
   builder.Services.AddLuceneSuiteProjector<ProductProjector, ProductPage>("Store");                              // hits of ProductPage's content type
   builder.Services.AddLuceneSuiteSchemaProjector<CardProjector>("Store", IListingCard.REUSABLE_FIELD_SCHEMA_NAME); // hits of types with the schema
   builder.Services.AddLuceneSuiteIndexProjector<StoreProjector>("Store");                                       // hits of every other type
   ```

   `ProductPage` is the content type's generated model class; the content type name comes from its `[RegisterContentTypeMapping]`. `IListingCard` is the schema's generated interface. Or give one endpoint its own projector for every hit, which needs no registration:

   ```csharp
   app.MapLuceneSuiteSearch("/api/store", StoreSearches.Store, options => options.UseProjector<ProductProjector>());
   ```

3. Open `/api/store?q=lathe`. Product hits have the card's fields in `data`, every other hit its projector's fields, and hits without a projector keep `title`, `url` and `summary`.

### Which projector a hit gets

For each hit, the first that applies:

1. the endpoint's `UseProjector<T>()`;
2. the projector registered for the hit's content type on the endpoint's index (`AddLuceneSuiteProjector`);
3. the projector registered for a reusable field schema the hit's content type uses (`AddLuceneSuiteSchemaProjector`);
4. the index's projector (`AddLuceneSuiteIndexProjector`);
5. the default projection: `title`, `url` and `summary` from the [endpoint options](#endpoint-options).

Index, content type and schema names match ignoring case.

### Projectors for a reusable field schema

A schema projector gives one card shape to every content type that uses a reusable field schema, without a projector per type. A type that has its own projector keeps it.

```csharp
builder.Services.AddLuceneSuiteSchemaProjector<CardProjector>("Store", IListingCard.REUSABLE_FIELD_SCHEMA_NAME);
```

The Suite finds the types that use the schema in the site's generated code, because Kentico has no API that lists them:

- Generate the content type classes and the reusable field schema interfaces with Kentico's code generator (`dotnet run -- --kxp-codegen --type "PageContentTypes"` and `--type "ReusableFieldSchemas"` run in the site project, plus `ReusableContentTypes` for reusable types). Each content type class carries `[RegisterContentTypeMapping]`, and each schema interface it implements declares `const string REUSABLE_FIELD_SCHEMA_NAME`. A content type class without the attribute, or an interface without the constant, is not read. Interfaces generated by Kentico versions that did not emit the constant must be regenerated.
- The Suite reads the assemblies that are loaded when the first search binds or the first endpoint is mapped, and only those that reference `CMS.ContentEngine`. The generated classes must be in one of them: they are when they live in the site project. Classes in a separate project the site has not loaded by then are missed.
- The map is read once. A schema added to a content type needs the classes regenerated, a rebuild and a restart, like any generated-code change.

Mapping the endpoint throws `InvalidOperationException` when no generated class uses the schema; the message names the schema and the code generator.

### One call per page

Each projector is called once per response, with all of its hits of that page in rank order, so it can load extra data for them in one query. The Suite merges the results back in rank order. Return exactly one entry per hit, in the same order.

**Leaving a hit out.** Return `null` for a hit to leave it out of `hits`. `totalHits`, the facet counts, the paging and the other hits' positions do not change, so a page can show fewer hits than `pageSize`.

### Failures

These give a `200` response with `status` `unavailable` and no hits:

- the projector throws;
- it returns a list whose length is not the number of hits;
- its data cannot be written as JSON, for example a property getter that throws or a reference loop. The data is serialized with the host's JSON settings (`Microsoft.AspNetCore.Http.Json.JsonOptions`) before the response starts.

The search was already recorded, so it stays in Search reports. The error is logged with the projector type and the endpoint, at most one entry a minute per endpoint, separate from search failures; the Suite adds no hit data to it. When the client aborts the request, the cancellation reaches the projector's `cancellationToken`, and nothing is logged.

The time spent projecting is logged at `Debug`, next to the search's own time.

### The projection context

`SuiteProjectionContext` describes the request:

| Member | Meaning |
|---|---|
| `IndexName` | The index searched. |
| `EndpointName` | The endpoint's `WithName` name, else its route pattern. |
| `LanguageName` | Kentico's preferred language for the request (`IPreferredLanguageRetriever`): the route's language, else the website channel's primary language. `null` when Kentico cannot tell, for example on an `/api/…` route with no website channel; the lookup never throws. |
| `IsPreview` | Whether the request is a Kentico preview, as Kentico reports it, so a projector may load draft content. `false` when Kentico's preview state cannot be read; such a search is still not recorded. |
| `State` | The request values of each filter that took effect, by filter name. Visitor input: encode it before writing it into URLs or markup. |
| `HttpContext` | The request, for its services. |
| `Link(url)` | A link that is safe to send: `~/path` becomes a site path with the path base, a site path or `http`/`https` URL is kept, and anything else (`javascript:`, `//other.host`, a value with a tab, line break or other control character, or starting or ending with a space, blank) gives `null`. Use it for every URL a projector sends. Outside a projector the same rule is `SuiteSearchUrl.SafeLink(url, request)`. |

### Lifetime

Registered projectors are added as scoped services and resolved from the request's services, so they can take scoped services such as Kentico's `IContentRetriever` in their constructor. A `UseProjector<T>()` projector that is not registered is created from the request's services for each request.

Mapping checks the projectors of the endpoint's index and throws `InvalidOperationException`, naming the projector types, content types and schemas, when:

- a projector's `TDocument` is not the endpoint's document type;
- two projectors are registered for the same content type, the same schema, or both for the whole index;
- no generated class uses a schema projector's schema;
- a content type uses two schemas that both have projectors and has no projector of its own. Register a projector for that content type: registration order never picks one.

`AddLuceneSuiteProjector`, `AddLuceneSuiteSchemaProjector` and `AddLuceneSuiteIndexProjector` throw `ArgumentException` for a type that is not a concrete `SuiteHitProjector<TDocument, THit>`, and `UseProjector<T>()` does too. `AddLuceneSuiteSchemaProjector` also throws it for a blank schema name.

Projected text reaches browsers: clients render it as text, never as HTML.

## Tracking

With `Track` on (the default), the endpoint records searches like the search page:

- **A request without `sid`** starts a new search. The response's `searchId` is new and its `sequence` is 1.
- **A request with `sid` and `seq`** continues that search at that sequence. For the next page or a filter change, send `sid` = the response's `searchId` and `seq` = its `sequence` + 1. Add `submit=1` when the visitor submitted the search, for example a search box that started the search ID while the visitor typed.
- **`dym`** credits the Did you mean suggestion of the search it names; use the `didYouMean.query` of the earlier response.

### Repeated and reused steps

A visitor who goes Back or reloads sends a step again, and a visitor who goes Back and then picks another option sends a sequence that was already used for a different search state. The search page, every search endpoint and `ISearchEventRecorder` tell the two apart from the steps they recorded in the last hour (the attribution window, `LuceneSuite:Analytics:Attribution:AttributionWindow`, [Configuration › Analytics](configuration#analytics)):

- **The same step with the same state** (text, page, filters and sort) is recorded again under the same sequence, but not as a submit: it logs no second *Search performed* activity and credits no Did you mean ([Activities](activities)). Search reports keep one row per search ID and sequence, the first received, so it is counted once.
- **A used sequence with another state** is recorded under the next free sequence of that search, and the response's `sequence`, every `sr` and the search page's links carry it, so the step is not lost. Its `submit` and `dym` count as sent. At sequence 10 000 (the highest a link may carry) the step keeps the sequence it was sent with.
- **`ISearchEventRecorder.Record`** spots repeats from the index, text, page and number of filter values, and never renumbers, because it returns only the search ID.

The steps are held in the memory of each running instance, for at most 50 000 steps. On several instances without sticky sessions, or after a restart, a repeat can log one more activity and a reused sequence keeps its number.

Nothing is recorded, and `searchId`, `sequence` and every `sr` are `null`, when:

- the request is cross-site: the browser sends `Sec-Fetch-Site` with a value other than `same-origin`. A page on another origin that calls the endpoint through CORS is never tracked, so a headless front end on its own domain gets results without analytics;
- the request is from a bot, a prefetch or a prerender, or analytics is off (`LuceneSuite:Analytics:Enabled`, see [Configuration › Analytics](configuration#analytics));
- the request is in Kentico preview or Page Builder edit mode;
- the endpoint's `Track` option is off;
- the endpoint is a [type-ahead endpoint](#what-is-recorded) and the request has no `sid` and `seq`;
- the request has the header `Lucene-Suite-Record: off` (the value in any case).

**`Lucene-Suite-Record: off`** turns recording off for one request on any endpoint, whatever its `Track` option. It can only turn recording off: any other value, or no header, leaves the decision to the rules above. The response then has no `searchId`, `sequence` or `sr`, and its `didYouMean.query` has no `dym`. The [JavaScript core](javascript) sends it from every section that follows a page's main search, so a section pointed at a tracked endpoint never counts the visitor's search a second time ([JavaScript search › Several sections on one page](javascript#several-sections-on-one-page)). The same endpoint can therefore be the main search on one page and a section on another.

Each recorded search carries the endpoint's name: its `WithName` name, else its route pattern (for example `/api/store`). An endpoint mapped from a [declared search](#map-a-declared-search) carries the declared name instead, even with `WithName`. [Search reports](search-reports#on-the-report-page) and `ISuiteSearchMetrics` ([Analytics from code › Read search metrics](analytics-from-code#read-search-metrics)) can count one endpoint's searches apart from the page searches. A search counts once, under the source of its first recorded request: a search started on an endpoint and continued with the same `sid` on the search page, or on another endpoint, counts under the first endpoint's name. A [type-ahead endpoint](#what-is-recorded) is the common case. The name has at most 100 characters; a longer name or pattern throws an `InvalidOperationException` naming it when ASP.NET Core builds the endpoints, which happens on the first request the application routes. Renaming an endpoint starts a new source in the reports; the old name stays for the days already recorded.

Results can differ by contact group and preview state, so every response, tracked or not, sends `Cache-Control: no-store` and refuses output cache storage.

## The A/B test variant cookie

While an index runs an [A/B test](ab-tests), each visitor searches with one of its variants, kept in the `lucenesuite.test` cookie. The search page and every search endpoint use it the same way, and so does `ISuiteSearchService` in your own code, unless the request sets `TrackAnalytics` to `false` ([Custom search code](custom-search-code)).

A visitor in two running tests, on two indexes, has one cookie with two entries:

```text
lucenesuite.test=5d3c1c8e2f6a4b7e9c0d1e2f3a4b5c6d.b~0a1b2c3d4e5f60718293a4b5c6d7e8f9.control
```

| Part | Value |
|---|---|
| Entry | `<test GUID as 32 hex digits>.<variant key>`, one per running test, joined by `~`. The variant keys are `control`, `b`, `c` and `d`. |
| Entries | At most 8. A visitor who already holds 8 running tests is not given a variant for another one. |
| Lifetime | 90 days from the last time the cookie was written |
| Attributes | `HttpOnly`, `SameSite=Lax`, `Path=/`, and `Secure` when the request is HTTPS. Browser scripts can't read it. Behind a proxy or load balancer that ends TLS, run the forwarded headers middleware with `X-Forwarded-Proto` (`UseForwardedHeaders`, [Browser endpoints › Rate limits and proxies](endpoints#rate-limits-and-proxies)) so the request counts as HTTPS and the cookie gets `Secure`. |

**When it is set.** The first tracked search ([Tracking](#tracking)) on an index with a running test gives the visitor a variant at random, each as likely as its traffic percent, and writes the cookie. Later searches read the variant from the cookie, so the visitor keeps it while the test runs. Several searches in one request (a page with widgets, a search and its suggestions) share one variant, and the cookie is written once. A variant is given only when:

- the visitor's current Kentico cookie level is at least `LuceneSuite:Tests:CookieLevel` (200, *Visitor*, by default; [Configuration › A/B tests](configuration#ab-tests)). That is the level the visitor chose, or the site's default cookie level for a visitor who hasn't chosen, so a default of *Visitor* or higher gives variants before any choice;
- the response has not started yet, so the cookie can still be sent.

**Untracked searches never assign.** A search that is not tracked never assigns a variant, never writes, renews or deletes the cookie, and is not counted. That covers every case in [Tracking](#tracking) where nothing is recorded, such as cross-site requests (a headless front end on another domain), bots and prefetches, Kentico preview, endpoints with `Track` off, type-ahead requests without `sid`, and requests with `Lucene-Suite-Record: off`. When the request carries the cookie with an entry for the running test, and the visitor's cookie level is at least the configured level (the site's default level counts for visitors who never chose), the search uses that variant, so every section of a page searches the same way ([JavaScript search › Several sections on one page](javascript#several-sections-on-one-page)). Without such an entry it searches with the control. A client that doesn't send the cookie, such as a headless front end on another domain, always gets the control. The admin's query tester and rule previews ignore the cookie: they search with the index as it is, or with the variant chosen under **Search settings** → **Test variant** ([A/B tests › Check a variant in the query tester](ab-tests#check-a-variant-in-the-query-tester)).

**When it ends.** When a test stops, its entry is dropped the next time the cookie is written, and a search on an index without a running test deletes the cookie when none of its entries belongs to a running test. Below the configured cookie level the cookie is ignored: the visitor searches with the control and isn't counted, and the cookie is never written or renewed, so a visitor who withdraws consent is no longer tracked by it. The Suite registers the cookie with Kentico at that level.

**What it holds.** Only test GUIDs and variant keys: no search text, no session id and no contact. Counted searches record their test and variant (`SearchEventInfo.TestGuid` and `VariantKey`) in the Suite's own tables, next to the search text they already hold ([Configuration › Where search text is stored](configuration#where-search-text-is-stored)); nothing leaves the site.

## Endpoint options

Set them in the third argument; they apply to that endpoint only:

```csharp
app.MapLuceneSuiteSearch("/api/store", StoreSearches.Store, options =>
{
    options.PageSize = 20;
    options.Track = false;
    options.SummaryField = "Summary";
});
```

| Option | Default | Range | Meaning |
|---|---|---|---|
| `PageSize` | `null`: `SuiteWidgetsOptions.PageSize` (10) | 1 – 100 | Results per page. |
| `Track` | `true` | | Whether searches are recorded and responses carry `searchId`, `sequence` and `sr`. Turn it off for requests that are not visitor searches, such as listing saved items. |
| `SearchOnEmptyQuery` | `null`: `SuiteWidgetsOptions.SearchOnEmptyQuery` (`false`) | | Whether a request without text and without a filter value searches everything. |
| `TitleField` | `Title` | not blank | Stored field read for the default projection's `data.title`. |
| `UrlField` | `Url` | not blank | Stored field read for the default projection's `data.url`, and the link that decides `sr`. |
| `SummaryField` | `null` (no summary) | a field name or `null` | Stored field read for the default projection's `data.summary`. |
| `IncludeRuleData` | `false` | | Whether `rules.data` lists the fired rules' custom data. Anyone who can call the endpoint can read it; see [Rule output](#rule-output). |

`UseProjector<T>()` sets a projector for every hit of the endpoint; see [Projectors](#projectors). `UseTypeAhead(field)` makes the last typed word match as a prefix; see [Type-ahead](#type-ahead). `ShowOnly(field, values)` restricts every result; see [Show only](#show-only).

An option out of range throws at mapping. The site-wide options are in [Configuration › Widgets](configuration#widgets-suitewidgetsoptions).

### Show only

`ShowOnly(field, params values)` keeps a search to documents whose field holds one of the values, for example a journal search over an index that also holds products:

```csharp
builder.Services.AddLuceneSuiteSearch("Journal", StoreSearches.Store, options =>
    options.ShowOnly("ContentTypeName", "Shop.ArticlePage"));
```

- **Every request of the search applies it:** pages, widgets, the endpoint and its type-ahead. Pins (even pins with **Pinned items must match the applied filters** off), the total, filter counts and Did you mean respect it. It is AND-ed with the [access filters](custom-search-code#decide-what-visitors-may-see), and an `OnSearching` hook cannot remove it, whether it replaces `Filters` or returns a new request.
- **Visitors never see it.** It is not a filter: it stays out of the filters, links, the JSON envelope and the query string, no request value can change it, and Search reports record the filter count without it. A request without text and without a filter value is still not searched unless `SearchOnEmptyQuery` is on.
- **Fields:** a Keyword string field of the document type (`[SuiteKeywordField]`, or a string collection), or Kentico's `ContentTypeName`. Values match exactly and case-sensitively. A text field is refused, even with `Facet`, because an exact value never matches analyzed text.
- **Limits:** call it once per field, at most 5 fields; a result must match every field. Each field takes 1 to 20 values (any one matches) of 1 to 256 characters. A field outside these rules throws `InvalidOperationException` when the search is mapped or declared.
- **Query suggestions stay per index:** the [suggest endpoint](suggestions) is not restricted, so it can suggest searches whose results lie outside the restriction.
- **Replacing the search service:** the restriction is enforced inside `SuiteSearchService`. Subclass it ([A search service for one endpoint](#a-search-service-for-one-endpoint)); a host that replaces `ISuiteSearchService` entirely does not apply it.

### A search service for one endpoint

To change the request or the response of one endpoint only, derive from `SuiteSearchService` ([Custom search code › Customize the Suite's search](custom-search-code#customize-the-suites-search)) and name it with `UseSearch<T>()`:

```csharp
public sealed class MembersOnlySearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
{
    protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
        request with { Filters = [.. request.Filters, SuiteFilter.Equal("Audience", "members")] };
}

app.MapLuceneSuiteSearch("/api/members", StoreSearches.Store, options => options.UseSearch<MembersOnlySearch>());
```

The endpoint creates one instance when it is mapped, from the application's services; do not register the class yourself. Its hooks run for this endpoint only, other endpoints and pages keep the site-wide service, and its searches are still recorded. The class is shared by every request, so it must be thread-safe and read per-request data through `IHttpContextAccessor`.

## Type-ahead

A type-ahead endpoint lists items while the visitor is still typing: the last typed word also matches as the start of a word, so `gou` finds gouges. Page searches and your other endpoints keep matching words as typed.

1. Map the same definition a second time, on its own path, and call `UseTypeAhead` in the options:

   ```csharp
   app.MapLuceneSuiteSearch("/api/autocomplete", StoreSearches.Store, o =>
   {
       o.PageSize = 6;
       o.UseTypeAhead("Title");
   }).WithName("Header search");
   ```

   `UseTypeAhead(string? field = null)` names the indexed text field the last word matches as a prefix. Without a field (or with `null`) it uses the endpoint's `TitleField`, which defaults to `Title` ([Endpoint options](#endpoint-options)). The example store's header search maps its type-ahead endpoint this way ([Example store scenarios › Global autocomplete](example-store-scenarios#global-autocomplete)).
2. From the search box, send each keystroke's text as `q`, with `sid` and `seq` from the Suite's search tracker so the keystrokes are recorded ([What is recorded](#what-is-recorded)). The Suite's [autocomplete](autocomplete) does this with `typeAheadSource`; for a box of your own, the tracker and its `beforeSend` call are in [Analytics from code › Custom front end with analytics](analytics-from-code#custom-front-end-with-analytics).
3. Open `/api/autocomplete?q=gou`. The response's `hits` include the items whose `Title` has a word starting with `gou`, such as gouges. The example store's search page, `/search?q=gou`, does not list them: it matches words as typed.

The response has the same shape as on any endpoint ([Response](#response)), with the same filters, projectors and `didYouMean`. Every keystroke request takes a permit from the type-ahead budget, `SuiteWidgetsOptions.TypeAheadPerMinute`, which all type-ahead endpoints share and which is separate from the search endpoints' `SearchesPerMinute`, so typing never uses up a search page's budget ([Rate limit](#rate-limit)).

### How the prefix is matched

- **The last word.** The prefix is the last whitespace-separated word of `q` as typed. The earlier words are searched as on any endpoint.
- **Analyzed like the field.** The word is analyzed with the index's analyzer for the type-ahead field, and the last token it produces is the prefix. On a standard analyzer, `Gou` becomes `gou`.
- **At least 2 characters.** A token shorter than 2 characters adds no prefix, and neither does a word the analyzer drops entirely, such as a stopword it removes. The search then runs on the text alone.
- **Either one matches.** A document matches when it matches the text as on any endpoint, or when its type-ahead field has a word starting with the prefix. A document can match through the prefix alone, even when it matches none of the earlier words.
- **Prefix matches score alike.** The prefix adds the same score to every document it matches, whichever word completes it (`gouge` and `gouges` alike). A document that also matches the text gets both scores.
- **Tuning still applies.** The prefix is added to the text query before rule boosts and the [`BuildQuery` hook](custom-search-code#change-how-the-query-text-matches), so boosts score prefix matches too, and pins, hides, filters, `FilterQuery` and [access filters](custom-search-code#decide-what-visitors-may-see) apply to the result as on any search.
- **Did you mean.** Whether a response gets `didYouMean` depends on `totalHits`, which includes the prefix matches. A proposed correction is checked by counting the matches of its text without the prefix.

**When analysis fails.** If the analyzer throws on the last word, the search runs without the prefix and the Suite logs a warning naming the index: *Lucene Suite could not analyze the last word for a type-ahead prefix on index {Index}; searching without the prefix*. Further failures are not logged for 1 minute.

### Fields that can be used

Mapping checks the type-ahead field against the endpoint's document type:

- A blank field name throws `InvalidOperationException` with *The UseTypeAhead field must not be blank.* among the endpoint's invalid settings.
- A field the document class declares must hold strings and be indexed as text or keyword ([Typed documents › Field kinds](typed-documents#field-kinds)). Any other declared field, such as a number, date, boolean, GUID or stored-only field, throws `InvalidOperationException`: *Lucene Suite search endpoint {pattern} cannot use type-ahead on field '{field}': {document type} indexes it as {kind} {value type}, not as text.*
- A field the document class does not declare, such as a field Kentico adds or one your indexing strategy writes itself, is accepted without a check. Name a field that is indexed as text, or no document matches the prefix.

A keyword field holds exact, case-sensitive values, while the prefix is analyzed (lower-cased on a standard analyzer), so on a keyword field only values stored in the analyzer's form match. Prefer a text field.

### What is recorded

A type-ahead endpoint records keystrokes only as steps of a search the browser already tracks:

- **With `sid` and `seq`,** the request is recorded as that step of the search, never as the visitor's submit: `submit=1` is ignored. The search the visitor submits is the one the browser sends on Enter, for example the search page continued with the same `sid`.
- **Without `sid` and `seq`,** nothing is recorded, and `searchId`, `sequence` and every `sr` are `null`. Typing never counts as new searches.
- **`Track = false`** turns recording off as on any endpoint, and the other conditions in [Tracking](#tracking) apply too.

The steps carry the endpoint's name as their source. A search takes the source of its first step, so a search that starts in a type-ahead box and is submitted on the search page counts under the type-ahead endpoint's name in Search reports ([Tracking](#tracking)).

## Authorization, CORS and names

The Suite never changes the host's configuration. Apply conventions to the returned builder:

```csharp
app.MapLuceneSuiteSearch("/api/members", StoreSearches.Store)
    .RequireAuthorization()
    .RequireCors("partner-site")
    .WithName("members");
```

- `RequireAuthorization` and `RequireCors` work as on any minimal API endpoint.
- `WithName` names the endpoint for ASP.NET Core link generation, and is the name analytics records ([Tracking](#tracking)), except on an endpoint mapped from a [declared search](#map-a-declared-search), which records the declared name. `LinkGenerator.GetPathByName` throws when any two endpoints in the application share a name, which happens on sites that map the Kentico Management API, so on those sites keep the path in a constant used by both the mapping and the links ([the example store does this](example-store-scenarios#wishlist-and-conversions)).
- `CacheOutput` has no effect: every response refuses output cache storage ([Tracking](#tracking)).

## Rate limit

Search endpoints take each request from one of two per-IP budgets, counted in memory by the Suite. The host's own rate limiter is not involved.

| Budget | Endpoints | Set by |
|---|---|---|
| `searches` | Every search endpoint mapped without `UseTypeAhead`, and every page that runs a declared search (one permit per request), together | `SuiteWidgetsOptions.SearchesPerMinute` |
| `typeahead` | Every endpoint mapped with [`UseTypeAhead`](#type-ahead), together | `SuiteWidgetsOptions.TypeAheadPerMinute` |

The defaults and ranges are in [Configuration › Widgets](configuration#widgets-suitewidgetsoptions). The events and suggest endpoints have budgets of their own, `events` and `suggestions` ([Browser endpoints › Rate limits and proxies](endpoints#rate-limits-and-proxies)), counted the same way.

**How a budget counts.** A budget of N per minute holds up to N permits for each client IP, and each request takes one. Spent permits come back one at a time, one every 60 ÷ N seconds. A visitor can therefore send a burst of up to N requests at once, then N a minute for as long as they keep going, and an idle minute refills the budget. 0 turns the budget off.

**The 429 answer.** A request with no permit left gets `429` with `Cache-Control: no-store` and these headers, on the search, type-ahead, suggest and events endpoints alike:

| Header | Value |
|---|---|
| `Retry-After` | The wait for the client IP's next permit, about 60 ÷ N seconds, rounded up to whole seconds and at least 1. With N = 120 a spent budget answers `1`; with N = 2, `30`. |
| `Lucene-Suite-Limit` | The budget that ran out: `searches`, `typeahead`, `suggestions` or `events`. Every endpoint with the same value shares that budget. |

The Suite's search roots and type-ahead sources read both and stop calling every endpoint of the same origin with that budget until `Retry-After` has passed ([JavaScript search › Waiting after a 429](javascript#waiting-after-a-429)). A page on another origin can read them only when your CORS policy exposes them; the same section shows the policy.

The first rejection in a minute logs a warning naming the option. Behind a proxy or CDN, configure forwarded headers so each visitor has their own IP ([Browser endpoints › Rate limits and proxies](endpoints#rate-limits-and-proxies)).

## See it in the example store

The [wishlist page](example-store-scenarios#wishlist-and-conversions) lists the saved products from an untracked endpoint on the `Store` definition, with a [product projector](example-store-scenarios#product-projector) for their image, price and stock. Journal articles on the same endpoint get a [Listing card projector](example-store-scenarios#listing-card-schema) registered for a reusable field schema.

The [JavaScript search page](example-store#one-search-page-five-interfaces), `/search/js`, runs on the [JavaScript core](javascript) against `/api/search`, a tracked endpoint mapped from the declared search "Store" with `IncludeRuleData` on, and shows the rule banner, synonyms and stopwords from `rules`. The [tag helpers page](example-store#the-tag-helpers-interface), `/search/tag-helpers`, renders the same declared search on the server.

The [header search box](example-store-scenarios#global-autocomplete) lists product and journal hits from a type-ahead endpoint on the same definition, and [records the typing and the search page as one search](example-store-scenarios#header-search-analytics).
