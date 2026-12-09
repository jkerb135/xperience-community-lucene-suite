---
title: Widgets
parent: Developers
nav_order: 40
---

# Widgets

Put a tracked search page on the site without writing search code. The `XperienceCommunity.Lucene.Suite.Widgets` package provides a search box, a results list and facet filters. Each comes as a Page Builder widget and as a view component. It also provides the browser endpoints for click tracking and suggestions.

```cshtml
@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets

<vc:lucene-suite-search-box label="Search" placeholder="Search the site" index-name="SiteSearch" />
<div class="search-layout">
    <aside><vc:lucene-suite-facets index-name="SiteSearch" dimension-labels="ContentType = Content type" /></aside>
    <main><vc:lucene-suite-results index-name="SiteSearch" title-field="Title" summary-field="Summary" /></main>
</div>
```

With the registration from [Getting started](getting-started), that view renders:

- a search form that submits `?q=` to the same page;
- facet links;
- results with paging;
- click beacons;
- suggestions as the visitor types (for an index listed in `SuggestionIndexes`).

## Setup

```csharp
builder.Services.AddLuceneSuite(options => options.SearchFields["SiteSearch"] = new() { ["Title"] = 3f, ["Body"] = 1f });
builder.Services.AddLuceneSuiteWidgets(options => options.SuggestionIndexes = ["SiteSearch"]);

// after app.Kentico().MapRoutes():
app.MapLuceneSuiteEvents();       // click beacons + client settings
app.MapLuceneSuiteSuggestions();  // as-you-type suggestions
```

`app.UseStaticFiles()` must run, because the scripts and styles are served from `/_content/XperienceCommunity.Lucene.Suite.Widgets/`. The options of `AddLuceneSuiteWidgets` are listed in [Configuration](configuration#widgets-suitewidgetsoptions).

## Page Builder widgets

The package registers three widgets. Its assembly is `AssemblyDiscoverable`, so no registration code is needed. All of them have `AllowCache = false`.

| Widget | Identifier | Properties |
|---|---|---|
| Lucene Suite search box | `XperienceCommunity.LuceneSuite.SearchBox` | **Results page** (page selector, one page; empty = this page), **Label** (default `Search`; also the button text), **Placeholder**, **Suggestions index** (drop-down of Lucene indexes; empty = the only `SuggestionIndexes` entry, if there is exactly one) |
| Lucene Suite search results | `XperienceCommunity.LuceneSuite.SearchResults` | **Index** (required), **Title field** (default `Title`), **URL field** (default `Url`), **Summary field** (optional stored field shown under each title) |
| Lucene Suite search filters | `XperienceCommunity.LuceneSuite.SearchFilters` | **Index** (required), **Dimension labels** (one `Dimension = Label` per line, for example `ContentType = Content type`) |

A typical results page has the search box, filters and results widgets on the same page. Other pages carry a search box whose **Results page** points at it. The results page URL is resolved in the current page's language.

If a page template restricts widgets per editable area or section, allow the `XperienceCommunity.LuceneSuite.` identifiers there.

In the Page Builder:

- **Edit mode:** results and filters show a placeholder.
- **Missing index:** a widget whose index is empty or no longer exists shows editors "Lucene Suite: choose an existing index in this widget's properties." and renders nothing for visitors.
- **Preview:** the search box is disabled, because Kentico signs preview URLs and a submitted query would fail.
- **Never tracked:** searches in preview and edit mode record no analytics, send no contact-group contexts and render no click beacons.

## View components

| Tag | Parameters |
|---|---|
| `<vc:lucene-suite-search-box>` | `action-url` (default: the current path), `label` (default `Search`), `placeholder`, `index-name` (suggestions index; same fallback as the widget) |
| `<vc:lucene-suite-results>` | `index-name` (**required**), `title-field` (default `Title`), `url-field` (default `Url`), `summary-field` |
| `<vc:lucene-suite-facets>` | `index-name` (**required**), `dimension-labels` (`Dimension = Label` lines) |

`@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets` is needed in the view or in `_ViewImports.cshtml`. Without `index-name`, Razor does not recognize `<vc:lucene-suite-results>` or `<vc:lucene-suite-facets>` as components and outputs the tag as plain HTML, without an error. `@await Component.InvokeAsync("LuceneSuiteResults", new { indexName = "SiteSearch" })` works too.

## How the page search works

All components for one index on a page share **one** search per request. The search is driven by the URL:

| Parameter | Meaning |
|---|---|
| `q` | Query text, at most 256 characters |
| `page` | 1-based page, within the first 1 000 results |
| `f.{dimension}` | Selected facet values, repeatable (at most 10 dimensions × 20 values) |
| `sid`, `seq` | Continuation of a search, written into paging and facet links |
| `dym` | Id of the search that showed a Did you mean suggestion, written into the suggestion link ([how a click is measured](suggestions#how-a-click-is-measured)) |

- **Nothing to search:** with no `q` and no filter, nothing is searched unless `SearchOnEmptyQuery = true`.
- **Results per page:** `PageSize` (default 10).
- **Rules and contexts:** rules apply. With `ContactGroupContexts` on, the current contact's contact group code names are sent as [visitor contexts](rules-and-synonyms#visitor-contexts), cached 5 minutes per contact; a contact is never created for this.
- **Statuses:** the results component shows one of four:
  - nothing (not searched);
  - the results, with a [Did you mean](#did-you-mean) line above the result count when the search has a correction;
  - "This search could not be run" (the URL held values the search rejects);
  - "Search is unavailable right now" (the search threw; the error is logged). Unconfigured `SearchFields` for the index end up here.
- **Caching:** a page that ran a search is sent with `Cache-Control: no-store` and is excluded from ASP.NET output caching. Do not wrap the components in `<cache>` and do not cache search URLs in a CDN. Cached HTML would replay one visitor's `sid`/`seq` links and context-specific results to everyone.

The analytics side of these parameters is described in [Analytics client contract](analytics-client-contract#server-rendered-search-components).

### Result links

- **Link URL:** taken from the URL field. `~/` paths are resolved. Only relative paths and http/https URLs become links.
- **Tracked links:** same-site links of hits with an `ItemGuid` get `sr=<searchId>.<sequence>.<position>` (for [conversions on a later page](analytics-client-contract#conversions-on-a-later-page)) and click-beacon attributes.
- **Title:** the title falls back to the URL, then the item GUID.

## Overriding the markup

Copy a view into the site at the same path and edit it:

| View | Model |
|---|---|
| `Views/Shared/Components/LuceneSuiteSearchBox/Default.cshtml` | `LuceneSuiteSearchBoxModel` |
| `Views/Shared/Components/LuceneSuiteResults/Default.cshtml` | `LuceneSuiteResultsModel` |
| `Views/Shared/Components/LuceneSuiteFacets/Default.cshtml` | `LuceneSuiteFacetsModel` |

Keep the `data-lucene-suite-*` attributes if you want click tracking and suggestions to keep working.

### Class names

The results and filters ship **without CSS** (except the Did you mean line, see [Styling the Did you mean line](#styling-the-did-you-mean-line)); style these classes yourself:

| Component | Classes |
|---|---|
| Search box | `lucene-suite-search-box`, `__fields`, `__label`, `__label-text`, `__input`, `__submit` |
| Results | `lucene-suite-results`, `__status`, `__list`, `__item`, `__title`, `__summary`, `__placeholder`; Did you mean `lucene-suite-did-you-mean`; paging `lucene-suite-pagination`, `__list`, `__previous`, `__page`, `__next` |
| Filters | `lucene-suite-facets`, `__group`, `__title`, `__list`, `__item`, `__link`, `__link--selected`, `__label`, `__count`, `__state`, `__placeholder` |

Suggestions ship with `lucene-suite-suggest.css`; their classes and CSS custom properties are listed in [Suggestion classes and theming](#suggestion-classes-and-theming).

## Scripts and styles

All are under `/_content/XperienceCommunity.Lucene.Suite.Widgets/`. They are dependency-free ES modules with no inline script or style, so a strict Content-Security-Policy works.

| File | Referenced by | Purpose |
|---|---|---|
| `lucene-suite.js` | `lucene-suite-results.js`; your own UI | Analytics client: `loadSettings`, `createSearchTracker`, `sendClick`, `sendConversion`, `newGuid`, `formatResultReference`, `parseResultReference`, `norm`, `osa`, `typo` |
| `lucene-suite-results.js` | the results view, when it renders at least one tracked link and the events endpoint is mapped | Sends a click beacon when a tracked result link is clicked or middle-clicked. Exports `clickPayload`, `clip`. |
| `lucene-suite-suggest.js` | the first search box with suggestions on a page | Suggestions combobox: `fetchSuggestions`, `createSuggestState`, `enhanceSearchBox`, `autoInit`, `MAX_INPUT_LENGTH` |
| `lucene-suite-suggest.css` | the same, unless `SuggestionStyles = false` | Suggestion list styling and the spacing of the [Did you mean](#styling-the-did-you-mean-line) line |

Using `lucene-suite.js` from your own front end is walked through in [Samples](samples#e-custom-front-end-with-analytics).

## Search box suggestions

The search box shows suggestions as the visitor types when all of these hold:

- an index is chosen: the `index-name` parameter (`<vc:lucene-suite-search-box index-name="DancingGoatSample" />`) or the widget's **Suggestions index** property; when empty, the only `SuggestionIndexes` entry is used if exactly one is configured;
- that index is in `SuggestionIndexes`;
- `MapLuceneSuiteSuggestions` was called;
- the page is not in preview or Page Builder edit mode.

Otherwise the box renders without suggestions. Without JavaScript the form still submits normally.

When enabled, the form carries `data-lucene-suite-suggest` (endpoint URL), `data-lucene-suite-index` and `data-lucene-suite-min-length` (the suggestion index's minimum input length: its Index settings value, else `LuceneSuite:Suggestions:MinInputLength`). The first enhanced box of a page references `lucene-suite-suggest.js` (and `lucene-suite-suggest.css` unless `SuggestionStyles = false`). There is no inline script or style, so a strict Content-Security-Policy works.

Which queries are suggested, and how marketers block one, is described in [Query suggestions](suggestions#which-queries-are-suggested).

### Suggestions JS API

`~/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js` is a dependency-free ES module; it enhances every `form[data-lucene-suite-suggest]` on load.

| Export | Purpose |
|---|---|
| `fetchSuggestions(url, index, q, { signal })` | `Promise<string[]>`; throws on a non-2xx answer (`error.status`) |
| `createSuggestState()` | Keyboard/selection state without DOM: `setItems`, `key(key)` → action, `pick(i)`, `close` |
| `enhanceSearchBox(form, { delayMs, minLength, url, index, fetcher })` | Binds the combobox to a form holding the search input, an empty `[role="listbox"]` and a `[role="status"]` |
| `autoInit()` | Enhances every `form[data-lucene-suite-suggest]` once |
| `MAX_INPUT_LENGTH` | 100; longer input requests nothing |

Behavior: 150 ms debounce (`delayMs`), only the latest request is shown, answers cached per page (50), nothing requested below the minimum length or above 100 characters, 30 s pause after a 429, errors hide the list (one console warning per page).

### Suggestion classes and theming

| Class | Element |
|---|---|
| `lucene-suite-suggest` | Relative wrapper around the label, input and list |
| `lucene-suite-suggest__list` | The listbox (`hidden` when closed) |
| `lucene-suite-suggest__option` | An option; the active one has `aria-selected="true"` |
| `lucene-suite-suggest__match` | `<mark>` around the matched text |
| `lucene-suite-suggest__status` | Polite live region ("3 suggestions available"), visually hidden |

CSS custom properties: `--lucene-suite-suggest-bg`, `--lucene-suite-suggest-fg`, `--lucene-suite-suggest-active-bg`, `--lucene-suite-suggest-active-fg`, `--lucene-suite-suggest-border`, `--lucene-suite-suggest-radius` and `--lucene-suite-suggest-shadow`.

### Your own suggestions UI

Any layer works without the widget. For example, a custom box that only needs the strings:

```js
import { fetchSuggestions } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js";

const controller = new AbortController();
const items = await fetchSuggestions("/lucenesuite/suggest", "DancingGoatSample", "coff", { signal: controller.signal });
for (const text of items) {
  const li = document.createElement("li");
  li.textContent = text; // never innerHTML: suggestions are visitor-typed text
  list.append(li);
}
```

Or skip the endpoint and call `ISuiteSuggestions` from your own controller or endpoint; see [Samples](samples#your-own-endpoint).

### Suggestions accessibility

The box follows the WAI-ARIA 1.2 combobox pattern:

- **Roles and states:** the input gets `role="combobox"`, `aria-autocomplete="list"`, `aria-expanded`, `aria-controls` and `aria-activedescendant`. The list is a `listbox` of `option`s with `aria-selected`.
- **Keys:**
  - ↓/↑ open the list and move through it, wrapping around;
  - Enter on an active option fills the box and submits; Enter without one submits what was typed;
  - Escape closes the list, and a second Escape clears the box;
  - Tab or leaving the box closes it.
- **Announcements:** a polite live region announces the number of suggestions without moving focus.
- **Ids:** each box on a page gets its own ids, so several boxes don't collide.
- **Strings:** the strings ("Suggestions", "3 suggestions available") are English, like the rest of the Widgets package.

## Did you mean

A search with text that finds fewer results than the index's **Did you mean below** threshold gets at most one corrected query. Which searches get one and where it comes from is described in [Query suggestions › Did you mean](suggestions#did-you-mean). The threshold is set per index ([Per-index settings](configuration#per-index-settings)) with a site default ([Suggestions](configuration#suggestions)).

### The results line

When the search has a correction, the results view renders this paragraph above the `lucene-suite-results__status` line, inside `<section class="lucene-suite-results">`:

```html
<p class="lucene-suite-did-you-mean">Did you mean <a href="?q=bleached&amp;dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e" rel="nofollow">bleached</a>?</p>
<p class="lucene-suite-results__status">
    0 results for “bleachd”
</p>
```

- **The link starts a new search** on the same page: its query string carries `q`, with no `page`, `f.{dimension}`, `sid` or `seq`. The search it runs is recorded as a new search, like a submitted query.
- **The link names the search that showed it:** when the search was tracked (not in preview or Page Builder edit mode), the link also carries `dym` (`SuiteSearchUrl.DidYouMeanParameter`) with the response's `SearchId`, for example `?q=bleached&dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e`. On same-origin navigation the page search passes it on as `SuiteSearchRequest.DidYouMeanOf`, so the reports can count the click; see [Query suggestions › How a click is measured](suggestions#how-a-click-is-measured).
- **The text is HTML-encoded** by Razor. It is visitor input or indexed content.
- **Without a correction** the paragraph is left out and the rest of the markup is unchanged.

The paragraph is read from `LuceneSuiteResultsModel.DidYouMeanLink` (the link's query string, null when there is no correction) and `Search.Response.DidYouMean.Text`. Keep both when you [override the view](#overriding-the-markup).

### Styling the Did you mean line

`lucene-suite-suggest.css` holds the only rule for the line:

```css
.lucene-suite-did-you-mean {
  margin: 0 0 var(--lucene-suite-did-you-mean-gap, 0.75em);
}
```

That file is referenced only by the first search box on a page that has suggestions on, and only while `SuggestionStyles` is `true` (the default). On a page without such a search box, the line has no Suite styling.

The search box references the file where it renders, in the page body after the stylesheets in the layout's `<head>`, so a rule with the same selector in your stylesheet loses to it on those pages. Prefix the class with the results section to win on every page.

To style the line on every results page:

1. Open the site's own stylesheet, the one the results page layout already references.
2. Add a rule for the class, prefixed with `.lucene-suite-results`:

   ```css
   .lucene-suite-results .lucene-suite-did-you-mean {
     margin: 0 0 1em;
   }

   .lucene-suite-results .lucene-suite-did-you-mean a {
     font-weight: 600;
   }
   ```

3. Open a results page with a misspelled query, for example `?q=espreso`. The Did you mean line is 1em above the result count and the suggestion is bold, on pages with and without a suggestions search box.

To change only the gap on pages that load the Suite file, set its custom property instead (default `0.75em`):

```css
.lucene-suite-results {
  --lucene-suite-did-you-mean-gap: 1.5rem;
}
```

### Did you mean in your own UI

Every search through `ISuiteSearchService` already carries the correction: `SuiteSearchResponse.DidYouMean` and `DidYouMeanFailed`, described in [Samples › Response fields](samples#response-fields). Below the threshold, checking that a correction finds more results costs one or two count-only queries, plus one for the visitor's text; above it nothing extra runs.

For a UI that does not search through `ISuiteSearchService`, or that asks for a correction separately, call `ISuiteSuggestions.DidYouMeanAsync` (namespace `XperienceCommunity.Lucene.Suite.Suggestions`, registered by `AddLuceneSuite`):

```csharp
Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, CancellationToken cancellationToken = default);

public sealed record SuiteDidYouMean(string Text, SuiteDidYouMeanSource Source);
public enum SuiteDidYouMeanSource { PopularSearch, IndexTerms }
```

`Search/DidYouMeanApi.cs`; add `app.MapSiteDidYouMeanApi();` to `Program.cs`:

```csharp
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace MySite.Search;

public static class DidYouMeanApi
{
    /// <summary>GET /api/did-you-mean?q=espreso: {"text":"espresso","source":"IndexTerms"}, or 204 when there is no correction.</summary>
    public static IEndpointRouteBuilder MapSiteDidYouMeanApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/did-you-mean", async (string? q, ISuiteSuggestions suggestions, CancellationToken cancellationToken) =>
            await suggestions.DidYouMeanAsync("SiteSearch", q, cancellationToken) is { } correction
                ? Results.Ok(new { correction.Text, Source = correction.Source.ToString() })
                : Results.NoContent());

        return endpoints;
    }
}
```

- **The threshold is not checked.** `DidYouMeanAsync` proposes a correction for any text; call it after a search that found too few results.
- **Null** for an unknown index, for null, blank or punctuation-only text, for text longer than `ISuiteSuggestions.MaxInputLength` (100 characters), and when neither source has a correction.
- **No allow-list or rate limit.** Unlike the [Did you mean endpoint](#did-you-mean-endpoint), it serves every Kentico Lucene index. It records no analytics.
- **Errors propagate.** Database and index read failures are thrown to the caller; the search path catches them and sets `DidYouMeanFailed` instead.
- **Render `Text` as text,** never as HTML: it is past visitor input or indexed content.

## Endpoints

### Events: `MapLuceneSuiteEvents(pattern = "/lucenesuite/events")`

`GET {pattern}/settings` returns the analytics settings a client must use, cached for 5 minutes:

```bash
curl -i https://localhost/lucenesuite/events/settings
```

```
HTTP/1.1 200 OK
Cache-Control: public, max-age=300

{"textChangeTimeoutMs":30000,"typoOneEditMinLength":4,"typoTwoEditMinLength":8,"deepBackspaceRatio":0.5,"attributionWindowMs":3600000,"eventsUrl":"/lucenesuite/events"}
```

`POST {pattern}` takes one click or conversion as JSON (`application/json` or `text/plain`, as `navigator.sendBeacon` sends it), at most 1 024 bytes:

```bash
curl -i -X POST https://localhost/lucenesuite/events -H "Content-Type: text/plain" \
  -d '{"type":"click","searchId":"6f9619ff-8b86-4d01-b42d-00cf4fc964ff","sequence":1,"itemGuid":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","position":3,"eventId":"0b5bd4a2-35f3-4b8c-9d0e-6a1f3d8a7c11","query":"coffee grinder","title":"Hario V60"}'
```

| Field | Required | Meaning |
|---|---|---|
| `type` | yes | `click` or `conversion` |
| `searchId` | yes | The response's search id |
| `sequence` | yes | Sequence of the request whose response listed the item |
| `itemGuid` | yes | The hit's item GUID |
| `position` | clicks | 1-based absolute position, 1–1000 |
| `eventId` | no | GUID minted once per event and resent on retry, so a retry counts once |
| `query`, `title` | no | Clicks only; at most 100 characters each, used only for the contact's [search activity](activities). A wrong type or longer value is dropped, not rejected. |

| Answer | When |
|---|---|
| 202 | Accepted. The event is buffered; whether it is attributed is decided by the rollup. |
| 400 `Invalid event.` | Unknown `type`, a click without `position`, empty GUIDs, `sequence` < 1, position out of range, bad JSON |
| 413 | Body over 1 024 bytes |
| 429 | Over `EventsPerMinute` for the client IP |

The full contract, including when to mint a `searchId`, is in [Analytics client contract](analytics-client-contract).

### Suggestions: `MapLuceneSuiteSuggestions(pattern = "/lucenesuite/suggest")`

```bash
curl -i "https://localhost/lucenesuite/suggest?index=DancingGoatSample&q=co"
```

```
HTTP/1.1 200 OK
Cache-Control: public, max-age=60

["colombia carlos imbachi","coffee processing techniques","coffee","colombia","coffee plunger"]
```

`GET {pattern}?index={index}&q={input}`. Only the indexes in `SuggestionIndexes` are served; with the list empty (the default) the endpoint answers 404 to everything.

| Case | Status | Body | Cache-Control |
|---|---|---|---|
| Suggestions (possibly none) | 200 | JSON array of strings | `public, max-age={SuggestionsMaxAgeSeconds}` (`no-store` when 0) |
| `q` missing or empty | 200 | `[]` | as above |
| `index` not in `SuggestionIndexes` | 404 | | `no-store` |
| `q` longer than 100 characters | 400 | | `no-store` |
| Over `SuggestionsPerMinute` for the client IP | 429 | | `no-store` |

The endpoint never changes the host's rate limiter configuration, logs nothing per request (a rejected request logs a warning at most once a minute), and writes no analytics rows.

**Render the strings as text.** Suggestions are past visitor input: untrusted text. Render them with `textContent` (or an HTML-encoding template), never `innerHTML`.

### Did you mean endpoint

`MapLuceneSuiteSuggestions` also maps `GET {pattern}/did-you-mean?index={index}&q={text}` on the same endpoint:

```bash
curl -i "https://localhost/lucenesuite/suggest/did-you-mean?index=DancingGoatSample&q=espreso"
```

```
HTTP/1.1 200 OK
Cache-Control: public, max-age=60

["espresso"]
```

- **Body:** a JSON array with zero or one string, the corrected query text from [`DidYouMeanAsync`](#did-you-mean-in-your-own-ui). The source of the correction is not sent.
- **The threshold is not checked:** any text gets a correction when one exists, whatever its result count. The [result check](suggestions#where-suggestions-come-from) still applies: a correction is returned only when it finds more results than the text sent.
- **Same rules as suggestions:** the same `SuggestionIndexes` opt-in, 100-character input limit, `SuggestionsPerMinute` budget (shared with suggest requests) and `Cache-Control`, with the statuses in the table above. A last path segment other than `did-you-mean` answers 404.
- Like suggestions, it writes no analytics rows. Render the string as text.

### Rate limits and proxies

Both POST events and suggest requests (Did you mean requests included) are limited per client IP (`EventsPerMinute`, `SuggestionsPerMinute`), in memory, without touching the host's own rate limiter configuration. The limit uses `HttpContext.Connection.RemoteIpAddress`. Behind a reverse proxy, load balancer or CDN, configure ASP.NET Core forwarded headers. Otherwise every visitor shares the proxy's IP and one budget. If the proxy already rate-limits, set the option to 0.

Both mapping methods return the endpoint builder, so you can add host conventions such as `.RequireRateLimiting(...)` or `.RequireHost(...)`.

### Related pages

- [Getting started](getting-started)
- [Query suggestions](suggestions)
- [Query suggestions › Did you mean](suggestions#did-you-mean)
- [Search activities](activities)
- [Analytics client contract](analytics-client-contract)
- [Samples](samples)
