---
title: Suggestions and Did you mean UI
parent: Developers
nav_order: 60
---

# Suggestions and Did you mean UI

The search box's query suggestions and the Did you mean line: what the components show, how to style them, and how to show them in your own UI.

## Search box suggestions

The search box shows suggestions as the visitor types when all of these hold:

- the declared search's index is in `SuggestionIndexes`;
- `MapLuceneSuiteSuggestions` was called;
- the page is not in preview or Page Builder edit mode.

![The Suite's search box in Heartwood after typing "bow": the suggestion list under the input with bowl, bowls and five more queries, the typed letters in bold](assets/images/components/search-box-suggestions.png)

Otherwise the box renders without suggestions. Without JavaScript the form still submits normally.

When enabled, the form carries `data-lucene-suite-suggest` (endpoint URL), `data-lucene-suite-index` and `data-lucene-suite-min-length` (the suggestion index's minimum input length: its Index settings value, else `LuceneSuite:Suggestions:MinInputLength`). The first enhanced box of a page references `lucene-suite-suggest.js` (and `lucene-suite-suggest.css` unless `SuggestionStyles = false`). There is no inline script or style, so a strict Content-Security-Policy works.

Which queries are suggested, and how marketers block one, is described in [Query suggestions](suggestions#which-queries-are-suggested).

### Suggestions JS API

`~/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js` is a dependency-free ES module; it enhances every `form[data-lucene-suite-suggest]` on load.

| Export | Purpose |
|---|---|
| `fetchSuggestions(url, index, q, { signal, lang })` | `Promise<string[]>`; throws on a non-2xx answer (`error.status`). `lang`, a language tag such as `de-DE`, is sent as `lang` when not empty ([Browser endpoints › Suggest endpoint](endpoints#language-of-the-suggestions)) |
| `createSuggestState()` | Keyboard/selection state without DOM: `setItems`, `key(key)` → action, `pick(i)`, `close` |
| `enhanceSearchBox(form, { delayMs, minLength, url, index, fetcher, translations })` | Binds the combobox to a form holding the search input, an empty `[role="listbox"]` and a `[role="status"]`. The announcement is the string `Suggestions.Available` in the form's language ([Localization › Strings in JavaScript](localization#strings-in-javascript)). Each request carries the form's language as `lang`: the `lang` of the form or its nearest ancestor that has one, else the document's ([JavaScript search › The page's language](javascript#the-pages-language)) |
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

See it in the example store: [Suggestions on the JavaScript page](example-store-scenarios#suggestions-on-the-javascript-page).

Any layer works without the widget. For example, a custom box that only needs the strings:

```js
import { pageLanguage } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";
import { fetchSuggestions } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js";

const list = document.getElementById("site-suggestions"); // an empty <ul> on the page
const controller = new AbortController();
// lang: the page's language, so an index with several languages suggests what visitors searched in it.
const items = await fetchSuggestions("/lucenesuite/suggest", "DancingGoatSample", "coff", { signal: controller.signal, lang: pageLanguage(list) });
for (const text of items) {
  const li = document.createElement("li");
  li.textContent = text; // never innerHTML: suggestions are visitor-typed text
  list.append(li);
}
```

Render the endpoint URL from the server instead of writing `/lucenesuite/suggest` into the script. `SuiteSearchPages.SuggestUrl(HttpContext)` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`, registered by `AddLuceneSuiteWidgets`) returns the request's `PathBase` plus the path that `MapLuceneSuiteSuggestions` mapped, or null when it was not called. Razor leaves out an attribute whose value is null:

```cshtml
@inject SuiteSearchPages SearchPages
<form class="site-search" role="search" method="get" action="/search" data-site-suggest="@SearchPages.SuggestUrl(Context)">
    <input type="search" name="@SuiteSearchUrl.QueryParameter" aria-label="Search" />
</form>
```

The script then reads `form.dataset.siteSuggest` and skips suggestions when the attribute is missing. `SuiteSearchPages.EventsUrl(HttpContext)` does the same for the events endpoint (`MapLuceneSuiteEvents`).

Or skip the endpoint and call `ISuiteSuggestions` from your own controller or endpoint; see [Your own endpoint](#your-own-endpoint).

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
- **Strings:** the list's name (`SearchBox.SuggestionsLabel`, "Suggestions") and the announcement (`Suggestions.Available`, "3 suggestions available") are in the page's language: the server writes the name and the form's `data-lucene-suite-strings`, and the script reads the announcement from them ([Localization › Strings in JavaScript](localization#strings-in-javascript)). Without translations they are English.

## Did you mean

A search with text that finds fewer results than the index's **Offer Did you mean below (results)** threshold gets at most one corrected query. Which searches get one and where it comes from is described in [Query suggestions › Did you mean](suggestions#did-you-mean). The threshold is set per index ([Per-index settings](configuration#per-index-settings)) with a site default ([Suggestions](configuration#suggestions)).

### The results line

When the search has a correction, `<lucene-suite-did-you-mean>` ([Result count, Did you mean and pagination](components#result-count-did-you-mean-and-pagination)) renders this paragraph where it is placed:

```html
<p class="lucene-suite-did-you-mean">Did you mean <a href="?q=bleached&amp;dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e" rel="nofollow">bleached</a>?</p>
```

![The Did you mean line "Did you mean gouge?" after searching "gogue" in Heartwood, with gouge as a link](assets/images/components/did-you-mean.png)

- **The link starts a new search** on the same page: its query string carries `q`, with no filters, `page`, `sid` or `seq`. The search it runs is recorded as a new search, like a submitted query.
- **The link names the search that showed it:** when the search was tracked (not in preview or Page Builder edit mode), the link also carries `dym` (`SuiteSearchUrl.DidYouMeanParameter`) with the search's `SearchId`, for example `?q=bleached&dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e`. On same-origin navigation the declared search passes it on as `SuiteSearchRequest.DidYouMeanOf`, so the reports can count the click; see [Query suggestions › How a click is measured](suggestions#how-a-click-is-measured).
- **The text is HTML-encoded** by Razor. It is visitor input or indexed content.
- **Without a correction** the component renders nothing.

The paragraph is read from `SuiteSearchPage.DidYouMeanLink()` and `DidYouMean.Text`. Keep both when you [override the view](components#overriding-the-component-markup) (`Views/Shared/LuceneSuite/DidYouMean.cshtml`).

### Styling the Did you mean line

`lucene-suite-suggest.css` holds the only rule for the line:

```css
.lucene-suite-did-you-mean {
  margin: 0 0 var(--lucene-suite-did-you-mean-gap, 0.75em);
}
```

That file is referenced only by the first search box on a page that has suggestions on, and only while `SuggestionStyles` is `true` (the default). On a page without such a search box, the line has no Suite styling. With [`<lucene-suite-styles />`](components#load-them-from-the-layout) in the layout, every page references it.

The search box references the file where it renders, in the page body after the stylesheets in the layout's `<head>`, so a rule with the same selector in your stylesheet loses to it on those pages. Prefix the class with the [search root](components#search-root) to win on every page. With `<lucene-suite-styles />`, the file's place among your `<head>` stylesheets decides instead: put it before your own stylesheet.

To style the line on every results page:

1. Make sure the line is inside a [search root](components#search-root), `<div class="lucene-suite-search">`. The search results widget renders one around it; on a page of your own, put `<lucene-suite-did-you-mean>` inside `<lucene-suite-search>`. A tag outside a root needs an element of your own around it: use that element's class as the prefix.
2. Open the site's own stylesheet, the one the results page layout already references.
3. Add a rule for the class, prefixed with `.lucene-suite-search`:

   ```css
   .lucene-suite-search .lucene-suite-did-you-mean {
     margin: 0 0 1em;
   }

   .lucene-suite-search .lucene-suite-did-you-mean a {
     font-weight: 600;
   }
   ```

4. Open a results page with a misspelled query, for example `?q=espreso`. The Did you mean line is 1em above the result count and the suggestion is bold, on pages with and without a suggestions search box.

To change only the gap on pages that load the Suite file, set its custom property instead (default `0.75em`):

```css
.lucene-suite-search {
  --lucene-suite-did-you-mean-gap: 1.5rem;
}
```

### Did you mean in your own UI

Every search through `ISuiteSearchService` already carries the correction: `SuiteSearchResponse.DidYouMean` and `DidYouMeanFailed`, described in [Custom search code › Response fields](custom-search-code#response-fields). Below the threshold, checking that a correction finds more results costs one or two count-only queries, plus one for the visitor's text; above it nothing extra runs.

On a page that renders a [declared search](components#declare-a-search) with your own markup, link the correction with `DidYouMeanLink()` ([Your own search page](components#your-own-search-page)); it credits the click only when the search was tracked.

Elsewhere, build the link with `SuiteSearchUrl.NewSearchLink(string query, Guid? didYouMeanOf = null)` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`). It returns the query string of a new search for `query`: `q`, plus `dym` when `didYouMeanOf` is set, with no filters, `page`, `sid` or `seq`. For example `?q=coffee%20mug`, or `?q=coffee%20mug&dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e`. Pass the response's `SearchId` only when the search was recorded, so the reports [count the click](suggestions#how-a-click-is-measured).

A page that searches through `ISuiteSearchService` itself reads `dym` on its own and passes it as `SuiteSearchRequest.DidYouMeanOf`; see [Measure Did you mean on your own search page](#measure-did-you-mean-on-your-own-search-page).

For a UI that does not search through `ISuiteSearchService`, or that asks for a correction separately, call `ISuiteSuggestions.DidYouMeanAsync` (namespace `XperienceCommunity.Lucene.Suite.Suggestions`, registered by `AddLuceneSuite`):

```csharp
Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, string? languageName = null, CancellationToken cancellationToken = default);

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
            await suggestions.DidYouMeanAsync("SiteSearch", q, cancellationToken: cancellationToken) is { } correction
                ? Results.Ok(new { correction.Text, Source = correction.Source.ToString() })
                : Results.NoContent());

        return endpoints;
    }
}
```

- **The threshold is not checked.** `DidYouMeanAsync` proposes a correction for any text; call it after a search that found too few results.
- **`languageName`** limits it to one language the index lists, as `SuggestAsync`'s does ([Your own endpoint](#your-own-endpoint)): popular searches come from that language only, and the result check counts that language's documents only. Null, the default, uses every search and document.
- **Null** for an unknown index, for a `languageName` the index does not list, for null, blank or punctuation-only text, for text longer than `ISuiteSuggestions.MaxInputLength` (100 characters), and when neither source has a correction.
- **No allow-list or rate limit.** Unlike the [Did you mean endpoint](endpoints#did-you-mean-endpoint), it serves every Kentico Lucene index. It records no analytics.
- **Errors propagate.** Database and index read failures are thrown to the caller; the search path catches them and sets `DidYouMeanFailed` instead.
- **Render `Text` as text,** never as HTML: it is past visitor input or indexed content.

### Measure Did you mean on your own search page

A page on a [declared search](components#declare-a-search) needs none of this: the Did you mean component and `DidYouMeanLink()` build the link with the search's id, and the search it opens sets `DidYouMeanOf`.

A search page that searches through `ISuiteSearchService` itself gets **Shown** counted without any work: every search through `ISuiteSearchService` with `TrackAnalytics` on (the default) records the suggestion of its `SuiteSearchResponse.DidYouMean`. To count **Accepted** and **Helped** as well ([what they mean](suggestions#how-a-click-is-measured)):

1. Build the suggestion link with `SuiteSearchUrl.NewSearchLink(text, searchId)` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`), passing the showing response's `SearchId`. It adds the `SuiteSearchUrl.DidYouMeanParameter` parameter (`"dym"`) with the id formatted `"D"`.
2. On the search the link opens, set `SuiteSearchRequest.DidYouMeanOf` to that id.

An MVC controller (`Controllers/SearchController.cs`) with its view (`Views/Search/Index.cshtml`):

```csharp
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace MySite.Controllers;

public sealed record SearchPage(SuiteSearchResponse? Response, string? DidYouMeanLink);

public sealed class SearchController(ISuiteSearchService search) : Controller
{
    [HttpGet("/search")]
    public async Task<IActionResult> Index(string? q, CancellationToken cancellationToken, int page = 1, [FromQuery(Name = SuiteSearchUrl.DidYouMeanParameter)] Guid? didYouMeanOf = null)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return View(new SearchPage(null, null));
        }

        try
        {
            var response = await search.SearchAsync(new SuiteSearchRequest
            {
                IndexName = "SiteSearch",
                Query = q,
                Page = page,
                // Credit the suggestion only when the visitor followed it on this site, as the Widgets do.
                DidYouMeanOf = Request.Headers["Sec-Fetch-Site"].FirstOrDefault() is null or "same-origin" ? didYouMeanOf : null,
            }, cancellationToken);

            // The link carries the id this search was recorded under, so a click on it counts as accepted.
            string? link = response.DidYouMean is { } didYouMean ? SuiteSearchUrl.NewSearchLink(didYouMean.Text, response.SearchId) : null;
            return View(new SearchPage(response, link));
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
    }
}
```

```cshtml
@model MySite.Controllers.SearchPage

@if (Model.DidYouMeanLink is { } link)
{
    <p>Did you mean <a href="@link" rel="nofollow">@Model.Response!.DidYouMean!.Text</a>?</p>
}
```

For `bleachd`, the line links to `?q=bleached&dym=…` with the search's id; following it sends that id back as `DidYouMeanOf`.

- **The opened search is a new search.** Do not pass the showing search's id as its `SearchId`; `DidYouMeanOf` is the only link between the two.
- **Only `DidYouMeanOf` matters to analytics.** The parameter name is a convention: a page without the Widgets package can use the literal `dym`, and a JSON endpoint called by htmx or JavaScript can take the id however it likes, as long as the request it builds sets `DidYouMeanOf`.
- **The same-origin check is optional.** It keeps pasted and cross-site links from being credited, as on the widget's page. An id that matches no search that showed a suggestion on the same index within the attribution window counts nowhere either way.

## Serve suggestions from an endpoint

Turn on the packaged endpoint for an index:

```csharp
builder.Services.AddLuceneSuiteWidgets(options =>
{
    options.SuggestionIndexes = ["SiteSearch"];
    options.SuggestionsMaxAgeSeconds = 60; // browser/CDN cache; also how long a newly blocked text can linger
});

// ...
app.MapLuceneSuiteSuggestions(); // or MapLuceneSuiteSuggestions("/api/autocomplete")
```

Call it:

```bash
curl "https://localhost/lucenesuite/suggest?index=SiteSearch&q=co"
```

It answers with a JSON array of strings; its statuses, limits and caching are in [Browser endpoints › Suggestions](endpoints#suggestions-maplucenesuitesuggestionspattern--lucenesuitesuggest). On the Dancing Goat sample index, for example:

```json
["colombia carlos imbachi","coffee processing techniques","coffee","colombia","coffee plunger"]
```

The search box (a widget or `<lucene-suite-search-box>` whose declared search uses `SiteSearch`) now shows these as the visitor types.

See it in the example store: [Global autocomplete](example-store-scenarios#global-autocomplete) calls this endpoint for past searches and a [type-ahead endpoint](search-endpoint#type-ahead) for item hits, in parallel.

Suggestions come from what visitors searched successfully, so a new site returns `[]` until queries pass the thresholds. With the defaults, a query must be searched 5 times on 2 days, and the rollup must have run. See [Query suggestions](suggestions#which-queries-are-suggested).

### Your own endpoint

`ISuiteSuggestions` (namespace `XperienceCommunity.Lucene.Suite.Suggestions`) is registered by `AddLuceneSuite` and serves every Kentico Lucene index, with no allow-list or rate limit. It records no analytics: suggestions come from the daily rollup table `LuceneSuite_SearchDaily` and the curated suggestions. On an index that records who may see each document, each suggestion returned is counted against the index first and kept only when it finds a document the current visitor may see ([Secured content › Suggestions and corrections](secured-content#suggestions-and-corrections)); cache a signed-in visitor's suggestions for that visitor only.

```csharp
Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, string? languageName = null, CancellationToken cancellationToken = default);
```

- **An unknown index** returns an empty list. The name is checked against the Kentico Lucene indexes before anything is queried or cached.
- **Null input, or input longer than `ISuiteSuggestions.MaxInputLength` (100 characters) or shorter than the index's minimum input length,** returns an empty list.
- **`maxResults`** outside 1–`ISuiteSuggestions.MaxResultsLimit` (20) throws `ArgumentOutOfRangeException`; null uses the index's **Suggestions shown**, else `LuceneSuite:Suggestions:MaxResults`.
- **`languageName`** is a Kentico language code name the index lists, such as `de`, compared ignoring case: only searches recorded in that language are suggested, counted in that language. Null, the default, suggests from every search, whatever its language. A name the index does not list returns an empty list and is never cached. See [Query suggestions › On an index with several languages](suggestions#on-an-index-with-several-languages).

Use it to map your own endpoint, or to render suggestions on the server:

```csharp
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace MySite.Search;

public static class SuggestApi
{
    /// <summary>GET /api/suggest?q=co: at most 5 suggestions, no rate limit or index allow-list of the packaged endpoint.</summary>
    public static IEndpointRouteBuilder MapSiteSuggestApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/suggest", async (string? q, ISuiteSuggestions suggestions, CancellationToken cancellationToken) =>
            Results.Ok(await suggestions.SuggestAsync("SiteSearch", q, maxResults: 5, cancellationToken: cancellationToken)));

        return endpoints;
    }
}
```

Render suggestions as text, never as HTML: they are visitor-typed.

### Related pages

- [Query suggestions](suggestions)
- [Query suggestions › Did you mean](suggestions#did-you-mean)
- [Server components](components)
- [Browser endpoints](endpoints)
- [Configuration › Widgets](configuration#widgets-suitewidgetsoptions)
