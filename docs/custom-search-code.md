---
title: Custom search code
parent: Developers
nav_order: 45
---

# Custom search code

Search from your own code: call `ISuiteSearchService`, change how the query text matches, and customize the Suite's search. The walkthroughs assume the setup in [Getting started](getting-started#register-the-services) and use an index named `SiteSearch` with the stored field `Title`. Replace both with your own.

The C# files compile against the Suite (.NET 10, `ImplicitUsings` on, as in the `Microsoft.NET.Sdk.Web` template).

## Call `ISuiteSearchService` from your own code

`ISuiteSearchService.SearchAsync(SuiteSearchRequest, CancellationToken)` returns a `SuiteSearchResponse`. Pass the request's cancellation token: a canceled search throws `OperationCanceledException`. It records the search in analytics unless `TrackAnalytics = false`.

### A JSON endpoint

`Search/SiteSearchApi.cs`; add `app.MapSiteSearchApi();` to `Program.cs`:

```csharp
using Kentico.Xperience.Lucene.Core;

using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

public static class SiteSearchApi
{
    private const string IndexName = "SiteSearch";
    private const int PageSize = 10;

    /// <summary>GET /api/search?q=&amp;page=&amp;searchId=&amp;sequence=&amp;submit=&amp;f.ContentType=</summary>
    public static IEndpointRouteBuilder MapSiteSearchApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/search", async (HttpRequest http, ISuiteSearchService search,
            string? q, int? page, Guid? searchId, int? sequence, bool? submit, CancellationToken cancellationToken) =>
        {
            // f.{dimension}=value, repeatable: values of one dimension are OR'd, dimensions AND'd.
            var facets = http.Query
                .Where(p => p.Key.StartsWith("f.", StringComparison.Ordinal) && p.Key.Length > 2)
                .ToDictionary(p => p.Key[2..], p => (IReadOnlyList<string>)[.. p.Value.OfType<string>()]);

            SuiteSearchResponse response;
            try
            {
                response = await search.SearchAsync(new SuiteSearchRequest
                {
                    IndexName = IndexName,
                    Query = q,
                    Facets = facets,
                    Page = page ?? 1,
                    PageSize = PageSize,
                    SearchId = searchId,
                    Sequence = searchId is null ? null : sequence,
                    IsSubmit = submit ?? false,
                }, cancellationToken);
            }
            catch (ArgumentException exception)
            {
                // Page out of the 1000-result window, query over 256 characters, facets on an index without facets, ...
                return Results.BadRequest(exception.Message);
            }

            return Results.Ok(new
            {
                response.SearchId,
                // A server-minted search id starts at sequence 1.
                Sequence = searchId is null ? 1 : sequence ?? 1,
                Page = page ?? 1,
                PageSize,
                response.TotalHits,
                Hits = response.Hits.Select(hit => new
                {
                    hit.ItemGuid,
                    Title = hit.Fields.GetValueOrDefault("Title")?.FirstOrDefault(),
                    Href = Href(http, hit.Fields.GetValueOrDefault(BaseDocumentProperties.URL)?.FirstOrDefault()),
                    Pinned = hit.PinnedByRuleId is not null,
                }),
                Facets = response.Facets,
                response.UserData,
            });
        });

        return endpoints;
    }

    /// <summary>A link for the browser: Kentico stores page URLs as "~/path", which resolves against the app's path base; other values pass through.</summary>
    private static string? Href(HttpRequest http, string? url) =>
        url is not null && url.StartsWith("~/", StringComparison.Ordinal) ? http.PathBase + url[1..] : url;
}
```

`GET /api/search?q=coffee` answers with this shape (ASP.NET Core serializes camelCase; values elided):

```json
{ "searchId": "…", "sequence": 1, "page": 1, "pageSize": 10, "totalHits": 0, "hits": [ { "itemGuid": "…", "title": "…", "href": "…", "pinned": false } ], "facets": [ { "dimension": "ContentType", "values": [ { "label": "…", "count": 0 } ] } ], "userData": [ { "ruleId": 0, "data": { } } ] }
```

`href` is the page's URL resolved for the browser: Kentico stores `Url` as a `~/` path, which a browser would resolve against the current page. `Href` replaces the `~` with the request's path base, as `Url.Content` does in a controller or view. It is null for documents without `Url`, such as reusable content items.

The request fields:

| Field | Default | Notes |
|---|---|---|
| `IndexName` | required | An unknown index throws `ArgumentException` |
| `Query` | null | Null, empty or whitespace matches every document (browse). At most 256 characters. |
| `RelatedTo` | null | An item's `ItemGuid`: searches the items related to it instead of text, with `Query` empty ([Related items](related-items)) |
| `Facets` | empty | Dimension → values. At most 20 dimensions and 50 values in total. Facet filters on an index without facets throw `ArgumentException`. |
| `Page`, `PageSize` | 1, 10 | `PageSize` 1–100; `Page × PageSize` ≤ 1 000 |
| `SearchId`, `Sequence`, `IsSubmit` | null, null, false | Analytics: see [Analytics client contract](analytics-client-contract) §1. Not `Guid.Empty`; `Sequence` ≥ 1. |
| `TrackAnalytics` | true | `false` for probes, previews and admin tools |
| `Source` | null | The name [Search reports](search-reports#source) list the search under, such as `Chat` for a chat assistant's searches; null records a page search. Recorded trimmed; a blank name or one over 100 characters is recorded as null. Use one fixed name per caller, never anything about the visitor. The Suite's search endpoints set their own name. |
| `RecordedQuery` | null | The text analytics record instead of `Query`, such as the visitor's question when a chat assistant searches its own keywords; never searched. Normalized, with emails and long digit runs replaced, and cut to 256 characters like `Query` ([Where search text is stored](configuration#where-search-text-is-stored)). Null records `Query`. |
| `ApplyRules`, `ApplySynonyms` | true, true | See [Rules and synonyms](rules-and-synonyms) |
| `ApplyStopwords` | true | `false` searches the full text, without the index's stopword sets |
| `ApplyTypoTolerance` | true | `false` searches without the typo-corrected variant on an index that has typo tolerance on |

The request carries nothing about the visitor for rules: a *Contact group* condition reads the current contact's groups itself, whatever code runs the search ([Rules and synonyms › Contact groups](rules-and-synonyms#contact-groups)).

`InvalidOperationException` means configuration is missing (no `SearchFields` for the index). Let it surface as a 500 rather than a 400.

### Response fields

What the rules, synonyms, stopwords and typo tolerance that marketers set up in the admin did to a search:

| Member | Meaning |
|---|---|
| `Hits`, `TotalHits`, `Facets`, `Elapsed`, `SearchId` | The page of hits, best first; all matching documents; facet counts; wall-clock time; the logical search id |
| `FiredRuleIds` | Ids of the rules that fired, in run order |
| `UserData` | One `SuiteRuleUserData` (`RuleId`, `Data` as `JsonElement`) per fired rule with custom data, in run order. The JSON object is returned unchanged. |
| `SkippedRules` | One `SuiteSkippedRule` (`RuleId`, `Type`, `Reason`) per rule the search skipped because a condition or action a developer added could not run, in evaluation order. A skipped rule does not fire; the other rules and the search are unaffected. The reasons: [Rules in code › Failures skip the rule](rules-in-code#failures-skip-the-rule). |
| `SuiteSearchHit.PinnedByRuleId` | The rule that pinned this hit, or null for an organic hit. A pinned hit that did not rank by itself within the fetched window has `Score` 0. |
| `AppliedSynonyms` | One `SuiteAppliedSynonym` per synonym variant searched: `SynonymId`, `Term` (the query words as typed) and `Replacement` |
| `RemovedStopwords` | Stopwords removed from the visitor's text, as typed, in query order, without duplicates. Words removed only from synonym variants are not listed. |
| `AppliedCorrections` | One `SuiteAppliedCorrection` per corrected word, in query order: `Word` (as typed) and `Correction` (the index term). Empty when typo tolerance is off or nothing was corrected. |
| `RulesFailed`, `SynonymsFailed`, `StopwordsFailed`, `TypoToleranceFailed` | The feature could not be loaded or applied, so the search ran without it. A warning is logged at most once a minute. |
| `DidYouMean` | A `SuiteDidYouMean` (`Text`, `Source`: `PopularSearch` or `IndexTerms`) to offer as "Did you mean …?", or null. Set only for a search with text whose `TotalHits` is below the index's **Offer Did you mean below (results)** threshold ([Configuration › Suggestions](configuration#suggestions)); the hits are never replaced. Render `Text` as text. Where it comes from: [Query suggestions › Did you mean](suggestions#did-you-mean). |
| `DidYouMeanFailed` | A correction was due but could not be computed; the search itself succeeded and `DidYouMean` is null. A warning is logged at most once a minute. A canceled request is not flagged. |
| `LanguageName` | The content language code name the search was limited to, after any change `OnSearching` made ([Customize the Suite's search](#customize-the-suites-search)); null when it searched every language. Analytics records this language. |

Invalid requests (`ArgumentException`) still reach the caller; they are not rule failures. Reading `UserData` and `AppliedSynonyms` is shown in [Reading rule output](#reading-rule-output).

### Link hits so their clicks count

`SuiteSearchUrl.HitLink(response, hit, position, url, request)` (Widgets package, namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`) returns the link a hit's result row should use: the safe link of `url` (see `SuiteSearchUrl.SafeLink`) with the hit's result reference `sr=<searchId>.<sequence>.<position>` added. The Suite's own result lists build their links the same way. Pass the hit's 1-based position across pages: its index in `response.Hits` plus 1, plus `(Page - 1) × PageSize`. The reference is added only when the search was recorded, the hit has an `ItemGuid` and the link stays on the site; otherwise the plain link is returned, and null when `url` is missing or unsafe. A position below 1 or above 1,000 throws `ArgumentOutOfRangeException`.

```csharp
var response = await search.SearchAsync(request, cancellationToken);
var rows = response.Hits.Bind<ProductDocument>(logger).Select((hit, index) => new
{
    hit.Document.Title,
    Url = SuiteSearchUrl.HitLink(response, hit.Hit, index + 1, hit.Document.Url, httpContext.Request),
    hit.Hit.ItemGuid,
});
```

The reference lets the landing page credit a conversion to the search ([Conversions on a later page](analytics-from-code#conversions-on-a-later-page)). A click counts when the browser sends the click beacon: in a page script, read the reference with `parseResultReference` and send it with the hit's item GUID through `sendClick`, both from `lucene-suite.js` ([Analytics client contract](analytics-client-contract)). When it works, opening a row sends one `POST /lucenesuite/events`, and the click shows under the search's source in [Search reports](search-reports) after the next rollup.

### An MVC controller

Server-rendered, without JavaScript. With no `SearchId`, the server mints one and records the search as submitted:

```csharp
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Controllers;

public sealed class SearchController(ISuiteSearchService search) : Controller
{
    [HttpGet("/search")]
    public async Task<IActionResult> Index(string? q, CancellationToken cancellationToken, int page = 1)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return View((SuiteSearchResponse?)null);
        }

        try
        {
            // No SearchId: the server mints one and records the search as submitted.
            var response = await search.SearchAsync(new SuiteSearchRequest { IndexName = "SiteSearch", Query = q, Page = page }, cancellationToken);
            return View(response);
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
    }
}
```

The view needs a model of type `SuiteSearchResponse?`. If you render paging links yourself, keep in mind that each page then counts as a new search, unless the links carry the search id. A [declared search](components#declare-a-search) handles that for you: its links carry it ([Server components › Your own search page](components#your-own-search-page)).

### Reading rule output

See it in the example store: [Example store scenarios › Rule output on results](example-store-scenarios#rule-output-on-results).

Custom data and applied synonyms come back with every response:

```csharp
using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

public sealed record SearchPage(SuiteSearchResponse Response, string? BannerText, IReadOnlyList<string> UsedSynonyms);

public sealed class CampaignSearch(ISuiteSearchService search)
{
    public async Task<SearchPage> RunAsync(string query, CancellationToken cancellationToken)
    {
        // Rules with a Contact group condition read the current contact's groups themselves.
        var response = await search.SearchAsync(new SuiteSearchRequest { IndexName = "SiteSearch", Query = query }, cancellationToken);

        // Custom data of every fired rule, in run order; take the first "banner".
        string? banner = response.UserData
            .Select(data => data.Data.TryGetProperty("banner", out var value) ? value.GetString() : null)
            .FirstOrDefault(text => text is not null);

        // "laptop → notebook" for each synonym variant that was searched.
        var synonyms = response.AppliedSynonyms.Select(s => $"{s.Term} → {s.Replacement}").ToList();

        return new SearchPage(response, banner, synonyms);
    }
}
```

Register it with `builder.Services.AddSingleton<CampaignSearch>();` (`ISuiteSearchService` is a singleton).

### Filters and sort

`SuiteSearchRequest` narrows and orders results beyond facets. Rules, synonyms, typo tolerance, analytics and pins keep working:

| Member | What it does |
|---|---|
| `Filters` | Typed filters (at most 20), created with `SuiteFilter.Equal`, `Exists`, `IntRange`, `LongRange`, `FloatRange`, `DoubleRange` and `TextRange`. They combine with AND, with each other and with `Facets`, and leave scores unchanged. |
| `FilterQuery` | A raw Lucene `Query`, treated exactly like `Filters`. |
| `Sort` | A Lucene `Sort`. `null` (the default) orders by relevance. Pins keep their positions, and every hit still carries its score. |

To decide what a visitor may see at all, register an [access filter](#decide-what-visitors-may-see) instead: filters on a request don't reach suggestions, and a pin can be set to ignore them.

```csharp
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

public sealed class ProductSearch(ISuiteSearchService search)
{
    public Task<SuiteSearchResponse> RunAsync(string? query, double? maxPrice, int page, CancellationToken cancellationToken)
    {
        return search.SearchAsync(new SuiteSearchRequest
        {
            IndexName = "Products",
            Query = query,
            Page = page,
            Filters =
            [
                SuiteFilter.IntRange("Stock", 1, null),          // in stock: an Int32Field
                SuiteFilter.DoubleRange("Price", null, maxPrice), // a DoubleField; null leaves the end open
            ],
            Sort = new Sort(new SortField("Price", SortFieldType.DOUBLE)),
        }, cancellationToken);
    }
}
```

- **The numeric type must match the field.** Lucene does not record which numeric type a field holds. Use `IntRange` for a field your indexing strategy adds as `Int32Field`, `LongRange` for `Int64Field`, `FloatRange` for `SingleField` and `DoubleRange` for `DoubleField`. A range of the wrong type matches nothing and raises no error. The same applies to the `SortFieldType` of a sort.
- **`Equal` matches an exact term.** Use it on untokenized fields, such as a `StringField`. It is case-sensitive.
- **Unknown fields throw.** A filter or sort field that is not an indexed field of the index throws `ArgumentException` naming the field. So do more than 20 filters and a blank field name. A text value over 256 characters throws `ArgumentOutOfRangeException`. A range whose minimum is greater than its maximum throws `ArgumentException` when it is created.
- **No unfiltered fallback.** If a `FilterQuery` fails while searching, the search throws. It never returns unfiltered results.
- **Pins.** A pinned item outside `Filters` or `FilterQuery` is left out unless the pin has **Pinned items must match the applied filters** off, as with facet filters (see [Rules and synonyms › Pins](rules-and-synonyms#pins)). An item the site's [access filters](#decide-what-visitors-may-see) hide is never pinned or counted, whatever the rule says.
- **Reports.** Search reports count typed filters together with facet values in the filter count. `FilterQuery` is not counted.
- **Sorting needs an untokenized, single-value field**, such as a `StringField` or a numeric field. A tokenized `TextField` sorts by one of its terms, not by its full text, and raises no error.

#### Reproduce in the query tester

To see what a request with filters returns, including its pins, open **Site search → Indexes → (index) → Query tester** and select **Developer filters**:

![The Developer filters side panel of the query tester with one filter row: Field 1 InStock, Condition equals, and Value of InStock true, then Add filter; the Sort section with Sort by empty, Sort type Text and Direction Lowest first; and Clear all, Cancel and Apply at the bottom]({{ "/assets/images/admin/query-tester-developer-filters.png" | relative_url }})

- **Field.** Choose the field from the index's indexed fields. If the index files can't be read, type the field name instead.
- **Condition.**
  - **equals** matches an exact term, like `SuiteFilter.Equal`.
  - **has a value** is `SuiteFilter.Exists`.
  - **between** is a range. Pick its **Type** (Text, Int32, Int64, Single or Double) to match the field your indexing strategy adds (StringField, Int32Field, Int64Field, SingleField or DoubleField), then enter **From**, **To** or both. To match one number, use **between** with the same From and To.
- **Sort.** Choose **Sort by**, **Sort type** and **Direction**. Leave **Sort by** empty to order by relevance.

**Apply** searches again from page 1. Each filter and the sort show as a tag above the results; remove one with its ×, or remove them all with **Clear all**. **Compare** sends them in both columns. A row the server rejects, for example a field the index doesn't have, shows its message under **Search rejected**. The tester has no equivalent of `FilterQuery`.

## Decide what visitors may see

See it in the example store: [Example store scenarios › Hiding future articles](example-store-scenarios#hiding-future-articles).

When what a visitor may see depends on something Kentico's page security doesn't know, such as a tenant, a price list or a publication date, write an **access filter**: one class that says which documents the current visitor may see. The Suite applies it everywhere a visitor could learn about a document:

- searches from every surface: widgets, pages, search endpoints, type-ahead, related items and your own `ISuiteSearchService` calls. It binds the hits, the total, the facet counts and pinned items;
- [suggestions](suggestions), and Did you mean, on a search and asked on its own: they offer a text only when every word of it is in a document the visitor may see;
- typo corrections, which correct only to words of such documents;
- embeddings for [semantic search](semantic-search#secured-and-hidden-documents): only documents a visitor who is not signed in may see are sent to the embedding generator.

`Search/TenantAccess.cs`:

```csharp
using Microsoft.AspNetCore.Http;

using MySite.Search;

using XperienceCommunity.Lucene.Suite.Access;

[assembly: RegisterAccessFilter(typeof(TenantAccess), IndexName = "Products")]

namespace MySite.Search;

/// <summary>Shows each visitor the shared products and those of their own tenant.</summary>
public sealed class TenantAccess(IHttpContextAccessor httpContextAccessor) : ISuiteAccessFilter
{
    /// <inheritdoc/>
    public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
    {
        string? tenant = httpContextAccessor.HttpContext?.User.FindFirst("tenant")?.Value;
        access.AnyOf(any =>
        {
            any.Field("Tenant", "shared");
            if (!string.IsNullOrEmpty(tenant))
            {
                any.Field("Tenant", tenant);
            }
        });
    }
}
```

The attribute is the whole registration. It is read from the site's project and every class library of it that uses the Suite, marked with Kentico's `AssemblyDiscoverable` or not. Leave `IndexName` out to apply the filter to every index; repeat the attribute to name several. A registration that cannot work, for example a class that doesn't implement `ISuiteAccessFilter` or the same filter twice for an index, throws `InvalidOperationException` naming the type at each search, and no document is embedded. An `IndexName` no index has is logged as an error, since the filter then protects nothing.

`Build` runs on each search, suggestion or Did you mean request, and for each document that is about to be embedded. The class is created for that call in a service scope of its own, so its constructor can take scoped services (new instances, not the request's), and it is disposed afterwards when it is disposable. `Build` is synchronous and runs often, so read only what the request already knows or a cached value. The context holds `IndexName`, `LanguageName` (null for every language) and `Fields`, the names of the fields the index holds. It never holds what the visitor typed.

**Admin searches and AI features ask for an anonymous visitor.** In the query tester and the admin's other searches, `HttpContext` is an empty request: only the scheme, the host and the website channel (`IWebsiteChannelContext`) are kept, without a user, cookies, path, query string, other headers or session, and never as a preview. In the admin there is no website channel, so a filter that decides by channel must restrict when it doesn't know the channel. A filter that opens for signed-in users or staff therefore doesn't open for an administrator's search. A filter that can't do without one of these, such as one that reads `Session`, throws there, and nothing is shown.

**Text sent to an AI service fails closed.** For the words, titles and facet values that [chat features](chat-features) and the [Relevance page](relevance-grades) send to an AI service, the filter sees the same visitor, but every value that visitor's request doesn't have throws instead of being empty: the path, the query string, the other headers, the items and the session. Where the request has no website channel, as in the admin, the channel, the scheme and the host throw too, since the admin's host is not a visitor's. Nothing of the index is then sent, also when the filter catches the exception. A filter that restricts one channel and opens for the others therefore sends nothing from the admin, where no channel is known, and on the site sends only what the current channel's visitors may see. This covers the Suite's own AI features; your own code that sends search results to an AI service gets the access of the request it searches for, so search there as a visitor who is not signed in when the text leaves the site.

**While a document is indexed for semantic search** there is no visitor's request. The filter is asked about that one document, for a visitor of the page's website channel who is not signed in ([What a filter sees](semantic-search#secured-and-hidden-documents)). Anything else, such as the host, or the channel of a reusable content item, is not known: asking for it throws, and the document is not embedded. It is indexed as usual. The same holds for text your own code builds for an AI service outside a web request, such as in a scheduled task: there the channel isn't known either, and nothing is sent.

| Builder method | Lets through |
|---|---|
| `Field(name, value)` | Documents whose keyword field holds exactly `value`, in the same letter case; for a field with several values, one of them. The field is one your strategy adds untokenized, such as a `[SuiteKeywordField]` property, a `StringField`, or your own `FieldType` with `IndexOptions.DOCS_ONLY` |
| `Range(name, from, to)` | Documents whose date field is between the two `DateTime` bounds, both included; null leaves one end open. The field is a `DateTime` property of your [document class](typed-documents). Dates are compared in UTC: a bound of the kind `Local` is converted, one without a kind is taken as UTC. A document without a date is left out |
| `AnyOf(any => …)` | Documents that meet at least one of the conditions added inside |
| `AllOf(all => …)` | Documents that meet every condition added inside, for use within `AnyOf` |
| `Everything()` | Every document: how a filter says it hides nothing, for example from staff. It doesn't cancel other conditions |

Conditions added directly to the builder must all be met. So must all the filters registered for an index, and Kentico's own [member access](secured-content#who-sees-what): a filter can hide a document a member may see, but never show one they may not.

### When a filter can't be applied

Nothing is shown, rather than everything. The search, its suggestions and its corrections come back empty when a filter:

- throws, for example for a blank value;
- adds no condition at all. Call `Everything()` when nothing is to be hidden;
- adds a group without conditions, such as `AnyOf` over an empty list of tenants, or fills a group from an `async` lambda. Don't add conditions from an `async` method that such a lambda calls: what it adds after its first `await` is lost without an error;
- names a field no document of the index holds. Check the name, letter case included, or rebuild the index;
- asks with `Field` for a value of a tokenized field, such as a `[SuiteTextField]` property, where one word would be enough to match;
- adds more conditions to one group than Lucene allows, 1,024 by default.

Except for an empty group, which is a valid answer, the reason is in the site's log as an error with the filter's class name, at most once a minute for each reason. The log has the exception's type but not its message, which may hold visitor data.

### Caching

Answers for an index with an access filter differ between visitors, so the suggest and did-you-mean endpoints send them with `Cache-Control: private, no-store`, and the facet values offered to a chat model ([Chat features](chat-features)) are read again for each call instead of kept for 10 minutes. Cache search responses of such an index in your own code only per visitor.

### See it in the query tester

After a search in **Site search → Indexes → (index) → Query tester**, the **Access** step names each filter with its rule in words, or says why it shows nothing. The tester runs with no signed-in visitor, so a filter that reads the visitor gives what an anonymous one sees. To see what another visitor gets, open **Search settings** and enter other values under **Access filters**:

![The query tester's Search settings panel with the Access filters section: the PublishedArticles filter and its rule, Type = Product or Published up to the end of today, then Values assumed for Type with a box for one value per line, and Published from and Published to as date boxes]({{ "/assets/images/admin/query-tester-access-filters.png" | relative_url }})

- **Values assumed for (field)** replaces the values of every condition on that field, one per line.
- **(field) from** and **(field) to** replace the dates of every condition on a date field, in whole UTC days.

Only the query tester can assume values, and only for access filters: member access follows [Assume visitor](rules-and-synonyms#assume-visitor).

## Change how the query text matches

See it in the example store: [Example store scenarios › Out-of-stock products rank lower](example-store-scenarios#out-of-stock-products-rank-lower) demotes out-of-stock products this way.

To add clauses to every search, derive from `SuiteSearchService` (namespace `XperienceCommunity.Lucene.Suite.Search`), override `protected virtual Query BuildQuery(Query rankedQuery, SuiteSearchRequest request)`, and register the class with `AddLuceneSuiteSearchService<T>()`. `rankedQuery` is the query the Suite built from the index's field weights, with synonym and typo variants and rule boosts, so field weights saved in the admin keep applying, and the Query tester's draft field weights keep working.

This service keeps the Suite's query and scores out-of-stock products lower, so in-stock products rank first for similar text. `Search/StockSearchService.cs`:

```csharp
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

/// <summary>The Suite's search, with out-of-stock products scored at a fifth, so in-stock products rank first for similar text.</summary>
public sealed class StockSearchService(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
{
    protected override Query BuildQuery(Query rankedQuery, SuiteSearchRequest request) =>
        // InStock is a bool field, indexed as the keyword "true" or "false"; documents without it keep their scores.
        new BoostingQuery(rankedQuery, new TermQuery(new Term("InStock", "false")), 0.2f);
}
```

Register it in `Program.cs`, before or after `AddLuceneSuite`:

```csharp
builder.Services.AddLuceneSuiteSearchService<StockSearchService>();
```

**What you see when it worked:** in **Site search → Indexes → SiteSearch → Query tester**, a search that matches an in-stock and an out-of-stock product with similar text lists the in-stock one first. This is a demotion, not a strict order: the out-of-stock product's score is multiplied by 0.2, so a much stronger match, such as the only product with the word in its title, can still rank first.

`BoostingQuery` matches the same documents as `rankedQuery`; only the scores change.

To match the last typed word as a prefix while the visitor types, map a type-ahead endpoint ([Search endpoint › Type-ahead](search-endpoint#type-ahead)) rather than adding a prefix clause here: a `BuildQuery` clause changes every search, the search page included.

- **Did you mean and typo correction count matches without `BuildQuery`.** Whether a search gets a Did you mean line depends on its result count, which counts what the returned query matches. A proposed correction is then checked by counting the Suite's query for it, without `BuildQuery`. A demotion matches the same documents, so it changes neither count; a hook that adds matching clauses raises the first count only. To leave documents out of results, use filters in `OnSearching` ([Customize the Suite's search](#customize-the-suites-search)), not `BuildQuery`.
- **Pins, hides, filters and the access filter** apply to the returned query, so it changes scores but cannot show what they exclude.
- The other hooks, the constructor and the service's lifetime are described in [Customize the Suite's search](#customize-the-suites-search).

### Replacing `ISearchQueryFactory`

`ISearchQueryFactory.Create(string indexName, string queryText, Analyzer analyzer)` turns query text into the Lucene query that `BuildQuery` later receives. Replace it only to parse query text a different way altogether.

Replacing it has two costs:
- **A factory built as `new DefaultSearchQueryFactory(options)` ignores the field weights saved in the admin** (Index settings). That public constructor reads `LuceneSuite:SearchFields` only; the default the Suite registers reads the saved weights first.
- **Any registered factory other than the Suite's default turns off the Query tester's draft weight comparison**: the **Draft field weights** switch is disabled ([Configuration › Per-index settings](configuration#per-index-settings)).

To replace it, implement `ISearchQueryFactory` and register it as a **singleton**, before or after `AddLuceneSuite` (the Suite only adds its default when none is registered, and the last registration wins anyway):

```csharp
builder.Services.AddSingleton<ISearchQueryFactory, MyQueryFactory>();
```

What to know when you write one:

- **When it is called:** only for non-empty query text. Browse searches use a match-all query.
- **Called per variant:** it is called once more for each synonym variant, and the Suite multiplies that query's `Boost` by `Synonyms:Weight`. Do not rely on `Boost` staying 1.
- **Index name:** `indexName` is the request's, as given (case preserved).
- **Lifetime:** the search service is a singleton and keeps the factory for the life of the app. A scoped or transient factory is captured once.
- **Errors:** an exception from the factory fails the search. The search is retried without rules and synonyms only when rules or synonyms were active.

## Customize the Suite's search

See it in the example store: [Example store scenarios › Out-of-stock products rank lower](example-store-scenarios#out-of-stock-products-rank-lower).

To change every search the Suite runs, derive from `SuiteSearchService` (namespace `XperienceCommunity.Lucene.Suite.Search`) and override one or more hooks:

| Hook | Runs | Use it to |
|---|---|---|
| `OnSearching(request)` | First, before the request is checked | Return a changed request: add `Filters` or a `Sort` for the current visitor. Rules, pins, the search and Did you mean all use the returned request. |
| `BuildQuery(rankedQuery, request)` | After the text query, synonym and typo variants, and rule boosts are built | Return a query that scores differently. Pins, rule hides, `Filters`, `FilterQuery` and [access filters](#decide-what-visitors-may-see) are applied to what you return, so it cannot show what they exclude or drop a pinned item. |
| `OnSearched(request, response)` | Last | Return a changed response: map hits, remove fields. `Elapsed` is set afterwards and includes all three hooks. |

`Search/SiteSearchService.cs`:

```csharp
using Lucene.Net.Index;
using Lucene.Net.Queries;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

/// <summary>The Suite's search, limited to the visitor's region, favoring new products, without internal fields in the response.</summary>
public sealed class SiteSearchService(SuiteSearchServiceDependencies dependencies, IHttpContextAccessor httpContextAccessor)
    : SuiteSearchService(dependencies)
{
    /// <summary>Adds the region the visitor chose to the filters the caller set.</summary>
    protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
        httpContextAccessor.HttpContext?.Request.Cookies["region"] is { Length: > 0 and <= 20 } region
            ? request with { Filters = [.. request.Filters, SuiteFilter.Equal("Region", region)] }
            : request;

    /// <summary>Scores new products 1.5 times higher; filters, pins and hides still apply afterwards.</summary>
    protected override Query BuildQuery(Query rankedQuery, SuiteSearchRequest request) =>
        new BoostingQuery(rankedQuery, new TermQuery(new Term("IsNew", "true")), 1.5f);

    /// <summary>Removes the stored InternalNotes field from every hit.</summary>
    protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
        response with
        {
            Hits = [.. response.Hits.Select(hit => hit with
            {
                Fields = hit.Fields.Where(field => field.Key != "InternalNotes").ToDictionary(field => field.Key, field => field.Value),
            })],
        };
}
```

Register it in `Program.cs`, before or after `AddLuceneSuite`:

```csharp
builder.Services.AddLuceneSuiteSearchService<SiteSearchService>();
```

Every `ISuiteSearchService` call then runs through `SiteSearchService`, including the Search box and Search results widgets, the admin's query tester and the rule editor's preview.

- **Constructor.** Take `SuiteSearchServiceDependencies` and pass it to the base constructor. Add your own services after it.
- **Lifetime.** The service is a singleton, shared by all requests. Read per-request data, such as the signed-in member, through `IHttpContextAccessor` in the hook. Do not inject a scoped service: the first request's instance would be used for every later search.
- **Admin searches.** In the query tester and rule previews, `HttpContext` in `OnSearching` is the admin's request: no member is signed in, but `User` can be the administrator, so don't show more to every authenticated user. [Access filters](#decide-what-visitors-may-see) get an empty request there instead.
- **Narrow with filters, score with `BuildQuery`.** Did you mean and typo correction count matches without `BuildQuery`. To leave documents out, add `Filters` in `OnSearching`; use `BuildQuery` only to change the order. `OnSearching` doesn't run for suggestions, so what a visitor may not see belongs in an [access filter](#decide-what-visitors-may-see).
- **Errors.** An exception thrown by a hook reaches the caller; the search is not retried without it. A hook that returns null throws `InvalidOperationException`, and so does an `OnSearching` that changes `IndexName`.
- **Analytics.** Search reports record the request as the caller sent it, with one exception: the language is the one `OnSearching` returned, the language the search ran in (`SuiteSearchResponse.LanguageName`). Filters added in `OnSearching` are not in its filter count.
- **Compared with `ISearchQueryFactory`.** [Replacing `ISearchQueryFactory`](#replacing-isearchqueryfactory) changes only how the query text becomes a Lucene query. The hooks see the whole request, the final scored query and the response.

### Related pages

- [Getting started](getting-started)
- [Configuration](configuration)
- [Search endpoint](search-endpoint)
- [Rules and synonyms](rules-and-synonyms)
- [Analytics from code](analytics-from-code)
- [Public API](public-api)
