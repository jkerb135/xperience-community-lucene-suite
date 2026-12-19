---
title: Analytics from code
parent: Developers
nav_order: 95
---

# Analytics from code

Keep Suite analytics correct from your own code: a custom front end that records searches and clicks, searches your own code runs, and the search metrics read back. The walkthroughs assume the setup in [Getting started](getting-started#register-the-services) and use an index named `SiteSearch` with the stored field `Title`. Replace both with your own.

The C# files compile against the Suite (.NET 10, `ImplicitUsings` on, as in the `Microsoft.NET.Sdk.Web` template).

## Custom front end with analytics

See it in the example store: [Header search analytics](example-store-scenarios#header-search-analytics) tracks the header search box with `createSearchTracker`.

A JavaScript search UI over the endpoint from [A JSON endpoint](custom-search-code#a-json-endpoint) that keeps Suite analytics correct:

- it mints `searchId`/`sequence` the way the rollup expects;
- it marks submits;
- it reports clicks with the absolute position.

It uses the package's `lucene-suite.js`, so the `searchId` rules of the [Analytics client contract](analytics-client-contract) are already implemented and read from the server's settings. Needs the [setup in Getting started](getting-started#register-the-services) with `MapLuceneSuiteEvents()` and [A JSON endpoint](custom-search-code#a-json-endpoint).

`wwwroot/js/site-search.js`:

```js
import { createSearchTracker, loadSettings, sendClick } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";

const settings = await loadSettings("/lucenesuite/events/settings");
const tracker = createSearchTracker(settings);

/** The page on screen: clicks must refer to the request whose response listed the item. */
let shown = null;

/** Runs one request against the site's own /api/search endpoint (A JSON endpoint). isSubmit only for Enter or the button. */
export async function search(text, { isSubmit = false, page = 1 } = {}) {
  const { searchId, sequence } = tracker.beforeSend(text, isSubmit);
  const params = new URLSearchParams({ q: text, page: String(page), searchId, sequence: String(sequence), submit: String(isSubmit) });
  const response = await fetch(`/api/search?${params}`);
  if (!response.ok) throw new Error(`Search failed: HTTP ${response.status}`);
  const result = await response.json();
  shown = { searchId: result.searchId, sequence: result.sequence, page: result.page, pageSize: result.pageSize, query: text };
  return result;
}

/** Reports a click on the hit at indexOnPage (1-based) of the page on screen. */
export function trackClick(itemGuid, indexOnPage, title) {
  if (!shown) return;
  sendClick(settings.eventsUrl, {
    searchId: shown.searchId,
    sequence: shown.sequence,
    itemGuid,
    position: (shown.page - 1) * shown.pageSize + indexOnPage,
    query: shown.query.slice(0, 100),
    title: title.trim().slice(0, 100),
  });
}

/** Wires a form holding input[name=q] and an <ol> for the results. */
export function wire(form, list) {
  const input = form.querySelector("input[name=q]");
  let timer;
  const render = (result) => {
    list.replaceChildren(...result.hits.map((hit, i) => {
      const li = document.createElement("li");
      const a = document.createElement("a");
      if (hit.href) a.href = hit.href; // resolved on the server by /api/search; a hit without one stays unlinked
      a.textContent = hit.title ?? ""; // hit text is content, but never use innerHTML for it
      a.addEventListener("click", () => trackClick(hit.itemGuid, i + 1, a.textContent));
      li.append(a);
      return li;
    }));
  };
  input.addEventListener("input", () => {
    clearTimeout(timer);
    timer = setTimeout(() => search(input.value).then(render, console.warn), 250);
  });
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    clearTimeout(timer);
    search(input.value, { isSubmit: true }).then(render, console.warn);
  });
}
```

On the page:

```html
<form id="site-search" role="search">
  <input name="q" type="search" aria-label="Search" />
  <button type="submit">Search</button>
</form>
<ol id="site-search-results"></ol>
<script type="module">
  import { wire } from "/js/site-search.js";
  wire(document.getElementById("site-search"), document.getElementById("site-search-results"));
</script>
```

What the tracker does with a typical session. Typing `cof`, then `coffee`, pressing Enter, opening page 2, then typing `tea`, sends:

| Request | `searchId` | `sequence` | `submit` |
|---|---|---|---|
| `cof` | A | 1 | false |
| `coffee` | A | 2 | false |
| `coffee` (Enter) | A | 3 | true |
| `coffee`, page 2 | A | 4 | false |
| `tea` | B (new) | 1 | false |

The first four are one logical search in the reports; `tea` is another. Clicks are sent with `navigator.sendBeacon` (falling back to `fetch` with `keepalive`), so they survive navigation. The events endpoint answers 202.

A strict Content-Security-Policy blocks the inline module above. Put its two lines in a file of their own instead, such as `wwwroot/js/site-search-page.js`, and load it with `<script type="module" src="/js/site-search-page.js"></script>`.

### Conversions on a later page

To credit a goal (a sign-up, a purchase) to the search result that led there, pass the result reference along. The Widgets results component adds `?sr=<searchId>.<sequence>.<position>` to tracked links; a custom UI can build it with `formatResultReference(searchId, sequence, position)` from `lucene-suite.js`. Then log the conversion on the server:

```csharp
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Widgets.Events;

namespace MySite.Controllers;

public sealed class NewsletterController(ISearchInteractionLogger interactions) : Controller
{
    /// <summary>The form posts the sr value it was opened with (/newsletter?sr=...) and the item GUID of the page.</summary>
    [HttpPost("/newsletter/subscribe")]
    public IActionResult Subscribe(string email, Guid itemGuid, string? sr)
    {
        // ... subscribe the visitor ...

        if (SuiteResultReference.TryParse(sr, out var reference) && itemGuid != Guid.Empty)
        {
            interactions.LogConversion(reference.SearchId, reference.Sequence, itemGuid, reference.Position);
        }

        return Ok();
    }
}
```

- `SuiteResultReference.TryParse` never throws, and rejects anything but a valid reference (position 1–1000).
- `LogConversion` returns at once; the event is written in the background.
- A conversion counts only within the attribution window (1 hour by default) of the search response.
- Or send it from the browser with `sendConversion(settings.eventsUrl, { searchId, sequence, itemGuid, position })`.

See it in the example store: [Wishlist and conversions](example-store-scenarios#wishlist-and-conversions).

## Record searches from your own search code

See it in the example store: [Quick order](example-store-scenarios#quick-order).

Search reports, insights, query suggestions and the *Search performed* activity count searches made through `ISuiteSearchService` on their own. A search the site runs another way (its own Lucene query, another engine, an external API) is recorded with `ISearchEventRecorder` from `XperienceCommunity.Lucene.Suite.Analytics`. `AddLuceneSuite` registers it.

`Controllers/ProductSearchController.cs`:

```csharp
using System.Diagnostics;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace MySite.Controllers;

/// <summary>The site's own product search; any code that returns hits and a total works the same way.</summary>
public interface IProductSearch
{
    (IReadOnlyList<Guid> ItemGuids, int TotalHits) Search(string text, int page, int pageSize);
}

public sealed class ProductSearchController(IProductSearch products, ISearchEventRecorder recorder) : Controller
{
    private const int PageSize = 12;

    /// <summary>The first request has no searchId; next pages and refinements send back the id and sequence from the previous response.</summary>
    [HttpGet("/api/products/search")]
    public IActionResult Search(string q, int page = 1, Guid? searchId = null, int sequence = 1, bool submit = false)
    {
        var stopwatch = Stopwatch.StartNew();
        var (items, total) = products.Search(q ?? string.Empty, page, PageSize);

        var id = recorder.Record(new SearchRecord
        {
            IndexName = "products",          // a registered Kentico Lucene index
            Query = q ?? string.Empty,
            TotalHits = total,
            Elapsed = stopwatch.Elapsed,
            SearchId = searchId,             // null: a new submitted search
            Sequence = searchId is null ? null : sequence,
            IsSubmit = submit,
            Endpoint = null,                 // or a name, to count these searches apart in Search reports
            LanguageName = null,             // or the content language code name the search was limited to, such as "de"
            Page = page,
            PageSize = PageSize,
        });

        // The browser sends id and sequence + 1 with the next page, and uses them for click events.
        return Ok(new { searchId = id, sequence = searchId is null ? 1 : sequence, items, total });
    }
}
```

- `Record` returns at once; the event is written in the background. It returns the search id even when nothing is recorded (bots, prefetch requests, analytics turned off, Kentico read-only mode).
- **Next page and refinements:** send the returned `searchId` with `sequence` + 1 and `submit=false`. A call without a search id counts as a new submitted search, so recording page 2 without it counts the search twice.
- **Clicks:** pass the same `searchId` and `sequence` to `ISearchInteractionLogger.LogClick` or the browser's `sendClick` ([Custom front end with analytics](#custom-front-end-with-analytics)).
- **Language:** set `LanguageName` to the code name of the Kentico content language your search was limited to (the one you matched against the documents' language), so metrics can be read per language ([Read search metrics](#read-search-metrics)). Pass the resolved code name, never a language tag the visitor sent. Leave it null when the search covered every language.
- **Unknown values:**
  - Leave `TotalHits` null when the hit count is unknown: the search still counts, but never as a search without results.
  - Leave `Elapsed` null when the time is unknown: the search is left out of response times.
- **Activity:** a submitted search also logs the Kentico *Search performed* activity for tracked contacts, as the built-in search does. Set `LogActivity = false` to skip it for one call.
- **Errors:** wrong arguments throw before anything is recorded:
  - `ArgumentException` for an index name that is blank or isn't a registered Lucene index, an `Endpoint` that is blank or longer than 100 characters, a `LanguageName` that is blank or longer than 200 characters, an empty GUID as `SearchId` or `DidYouMeanOf`, or a `Sequence` without a `SearchId`;
  - `ArgumentOutOfRangeException` for a `Sequence` or `Page` below 1, a `PageSize` outside 1–100, or a negative `TotalHits`, `Elapsed` or `FacetFilterCount`.

  Storage failures are logged, never thrown.

## Read search metrics

See it in the example store: [Popular searches](example-store-scenarios#popular-searches).

`ISuiteSearchMetrics` (namespace `XperienceCommunity.Lucene.Suite.Analytics`) returns the numbers of [Search reports](search-reports) for one index and a range of UTC days. `AddLuceneSuite` registers it. It runs the same queries as the reports page, so its values match the page's.

| Method | Returns |
|---|---|
| `Overview(index, from, to)` | Totals and rates, the same for the previous period of equal length, the relative changes, `FirstDataDay`, `PreviousIsPartial` and `CompleteThrough` |
| `Trend(index, from, to)` | One `SuiteMetricsDay` per day of the range, with `IsComplete` |
| `Queries(index, from, to, sort, skip, take)` | A page of named queries in a `SuiteMetricsQuerySort` order (`Searches`, `NoResults`, `LowestCtr`, `Slowest`, `DidYouMean`), and the `Other` row |
| `TopItems(index, from, to, sort, skip, take)` | A page of clicked or converted items in a `SuiteMetricsItemSort` order (`ClickedSearches`, `Conversions`, `AvgPosition`), with the count and sums of all items |
| `Latency(index, from, to)` | p50, p95 and p99 response times, each a bucket bound in milliseconds or `IsOverTopBucket` |
| `Sources(index, from, to)` | `SuiteMetricsSources`: the endpoint names with searches in the range (names differing only by case listed once) and `HasPageSearches` |
| `Languages(index, from, to)` | `SuiteMetricsLanguages`: the content language code names with searches in the range (names differing only by case listed once) and `HasUnlimitedSearches`, true when the range has searches not limited to a language |

Every method except `Sources` and `Languages` takes two optional last arguments:

- `source`, of type `SuiteSearchSource`: `SuiteSearchSource.All` (the default) counts every search, `SuiteSearchSource.Pages` the searches recorded without an endpoint, and `SuiteSearchSource.Endpoint("/api/store")` one [search endpoint](search-endpoint#tracking)'s searches, its name compared ignoring case, and `SuiteSearchSource.Suggestible` every search except those of the sources in [`Suggestions:ExcludedSources`](configuration#suggestions), the searches suggestions are made from. `Endpoint` throws an `ArgumentException` for a blank name or one over 100 characters. Read anything you show visitors, such as a list of popular searches, with `Suggestible`, so a chat assistant's recorded questions never reach them.
- `languageName`: the code name of a content language, such as `"de"`, compared ignoring case, counts only the searches limited to that language. Null (the default) counts every search, including those not limited to a language. A blank name or one over 200 characters throws `ArgumentException`. A search not limited to a language can't be counted on its own; it counts only in the total.

Which queries `Queries` names is decided over all sources and languages, as on the reports page: a query searched 3 times in English and twice in German on another day meets the default threshold, and the German view names it with 2 searches. `Suggestible` is the exception: its queries must meet the threshold without the excluded sources' searches, so a query searched mostly through an excluded source is not named.

```csharp
var storeApi = metrics.Overview("products", from, to, SuiteSearchSource.Endpoint("/api/store"));
var german = metrics.Queries("products", from, to, SuiteMetricsQuerySort.NoResults, skip: 0, take: 10, languageName: "de");
```

This endpoint returns a 30-day summary and the ten queries that most often found nothing. `Search/SearchDashboardEndpoint.cs`:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace MySite.Search;

/// <summary>A dashboard endpoint with the last 30 days of search metrics, for signed-in staff only.</summary>
public static class SearchDashboardEndpoint
{
    /// <summary>Maps GET /api/search-dashboard, cached for 15 minutes: the numbers change only when the rollup runs.</summary>
    public static void MapSearchDashboard(this WebApplication app) =>
        app.MapGet("/api/search-dashboard", (ISuiteSearchMetrics metrics, IMemoryCache cache) =>
            cache.GetOrCreate("search-dashboard", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15);
                var to = DateOnly.FromDateTime(DateTime.UtcNow);
                var from = to.AddDays(-29);

                var overview = metrics.Overview("SiteSearch", from, to);
                var noResults = metrics.Queries("SiteSearch", from, to, SuiteMetricsQuerySort.NoResults, skip: 0, take: 10);
                return new
                {
                    overview.Current.Searches,
                    overview.Current.NoResultRate,
                    overview.Current.Ctr,
                    SearchesChange = overview.Deltas.Searches,
                    overview.CompleteThrough,
                    NoResultQueries = noResults.Rows
                        .Where(row => !row.HasPlaceholder)
                        .Select(row => new { row.QueryText, row.ZeroResultSearches }),
                };
            }))
        .RequireAuthorization("SearchDashboard");
}
```

In `Program.cs`, define the policy, add the memory cache and map the endpoint:

```csharp
builder.Services.AddMemoryCache();
builder.Services.AddAuthorization(options =>
    options.AddPolicy("SearchDashboard", policy => policy.RequireAuthenticatedUser()));

// after app is built
app.MapSearchDashboard();
```

- **Keep it private.** Query texts are what visitors typed. Emails and phone-like numbers are replaced by `{email}` and `{number}`, but other personal data can remain. Put any endpoint that returns them behind authorization, as above.
- **Ranges.** Days are UTC and both ends are included. `to` can't be after today, `from` can't be after `to`, and the range can't be longer than `LuceneSuite:Analytics:Retention:DailyRetention` (`762.00:00:00`, 25 months, by default; [Configuration › Analytics](configuration#analytics)). Each violation throws `ArgumentException` with the same message as the reports page. So does an index name that isn't a registered Kentico Lucene index.
- **Paging.** `skip` is at least 0 and `take` is 1 to 200; otherwise `ArgumentOutOfRangeException`.
- **Rolled-up days only.** The numbers come from the daily rollup. Days after `CompleteThrough` are not counted yet, and `Trend` marks them `IsComplete = false`.
- **Named queries and Other.** A query is named only when it reaches the surfacing threshold (`LuceneSuite:Analytics:Surfacing`, by default 5 searches on 2 different days). Every other query is summed into `Other`.
- **Did you mean texts.** `DidYouMeanText` and `DidYouMeanOtherTexts` are filled only in the `DidYouMean` order. In the other orders they are null and empty even when a suggestion was shown; the counts are always filled.
- **Placeholders.** `HasPlaceholder` is true for texts with `{email}` or `{number}`. A rule or synonym made from such a text would never match.
- **No caching.** Every call queries the database. Cache the result in your endpoint, as above; the numbers change only when the rollup runs (every 15 minutes by default).

### How the numbers are computed

- **Daily rollup.** Every number comes from the daily rows the rollup job writes (`LuceneSuite_SearchDaily`, and `LuceneSuite_ItemDaily` for items), never from raw events. The rollup merges as-you-type requests into logical searches by the rules of the [Analytics client contract](analytics-client-contract).
- **Segment rows.** Rows with `SegmentID` 0 count all searches. A row with another `SegmentID` repeats the counts of the searches that matched that [report segment](segments), so a query of your own against these tables must keep `SegmentID = 0`, or choose one segment, never sum both. Every number this page describes counts all searches.
- **When a day is rolled.** At the first run after the day's end plus 2 × `Attribution:AttributionWindow` + `FlushInterval` + 5 minutes: just after 02:05 UTC the next day with the defaults, and the job runs every `Job:RollupInterval` (15 minutes). The last rolled day is the watermark, which `CompleteThrough` returns; it is null before the first rollup.
- **Equal texts.** The database collation decides whether two query texts are the same. On the default case-insensitive collation, "Coffee" and "coffee" are one query.
- **Language.** A search is recorded with the language it was limited to: for the built-in search, `SuiteSearchRequest.LanguageName` as the search ran it, after any change in `OnSearching` ([Customize the Suite's search](custom-search-code#customize-the-suites-search)); for [your own search code](#record-searches-from-your-own-search-code), `SearchRecord.LanguageName`. A logical search counts under the language of its first request, as it counts under the source of its first request. Language names that the database collation equates, such as "de" and "DE", are one language.
- **Ties.** Queries with equal values are ordered by their text (ordinal, ascending), items by GUID.
- **Submitted searches.** `SubmittedSearches` counts the searches the visitor explicitly submitted. The reports page does not show it.
- **Rare queries.** `Retention:SubThresholdPruneAfter` folds the daily rows of queries still below the surfacing threshold into "(other)", with all their counts but without the query and Did you mean texts.
- **Did you mean source.** The columns `DidYouMeanPopularShownSearches`, `DidYouMeanPopularAcceptedSearches` and `DidYouMeanPopularHelpedSearches` of `LuceneSuite_SearchDaily` hold how many of those searches had a suggestion from popular searches rather than from index terms. Neither the reports page nor `ISuiteSearchMetrics` returns that split.
- **When a count starts.** Item rows are recorded from analytics schema version 8 on, Did you mean from version 13 on and languages from version 17 on. Days rolled up before the upgrade have no item rows, count 0 for Did you mean, count as not limited to a language, and are not backfilled. Version 7 installs the [activity types](activities#enabling).

**Response times** are stored per day in a fixed histogram, the columns `LatencyBucket0` to `LatencyBucket9`:

| Bucket | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|---|
| Upper bound (inclusive) | 10 ms | 25 ms | 50 ms | 100 ms | 250 ms | 500 ms | 1 s | 2.5 s | 5 s | overflow |

- **Percentile p.** The histogram is summed over the range, and the percentile is the upper bound of the first bucket whose cumulative count reaches ⌈p × total⌉. A p95 of 250 ms therefore means that 95 % of the searches took 250 ms or less; results are never finer than the bucket edges.
- **Overflow.** A percentile in bucket 9 has `IsOverTopBucket` set and no `Milliseconds`.
- **Empty histogram.** `P50`, `P95` and `P99` are null.

### Related pages

- [Analytics client contract](analytics-client-contract)
- [Search reports](search-reports)
- [Custom search code](custom-search-code)
- [Configuration](configuration)
- [Query suggestions](suggestions)
