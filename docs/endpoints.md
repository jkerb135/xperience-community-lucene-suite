---
title: Browser endpoints
parent: Developers
nav_order: 90
---

# Browser endpoints

The endpoints the Widgets package maps for the browser: click and conversion events, suggestions and Did you mean, and the rate limits that protect them.

## Events: `MapLuceneSuiteEvents(pattern = "/lucenesuite/events")`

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
| 429 | Over `EventsPerMinute` for the client IP; with `Retry-After` and `Lucene-Suite-Limit: events` ([Rate limits and proxies](#rate-limits-and-proxies)) |

The full contract, including when to mint a `searchId`, is in [Analytics client contract](analytics-client-contract).

## Suggestions: `MapLuceneSuiteSuggestions(pattern = "/lucenesuite/suggest")`

```bash
curl -i "https://localhost/lucenesuite/suggest?index=DancingGoatSample&q=co"
```

```
HTTP/1.1 200 OK
Cache-Control: public, max-age=60

["colombia carlos imbachi","coffee processing techniques","coffee","colombia","coffee plunger"]
```

`GET {pattern}?index={index}&q={input}&lang={tag}`. Only the indexes in `SuggestionIndexes` are served; with the list empty (the default) the endpoint answers 404 to everything. `lang` is optional ([Language of the suggestions](#language-of-the-suggestions)).

| Case | Status | Body | Cache-Control |
|---|---|---|---|
| Suggestions (possibly none) | 200 | JSON array of strings | `public, max-age={SuggestionsMaxAgeSeconds}` (`no-store` when 0); `private, no-store` for a signed-in user, in Kentico's preview or on an index with an [access filter](custom-search-code#decide-what-visitors-may-see) |
| `q` missing or empty | 200 | `[]` | as above |
| `index` not in `SuggestionIndexes` | 404 | | `no-store` |
| `q` longer than 100 characters | 400 | | `no-store` |
| On an index with several languages, `lang` given more than once, empty, longer than 35 characters, with characters other than letters, digits and hyphens, or naming several languages none of which is Kentico's preferred language | 400 | Problem details whose `errors` name `lang`; the value sent is not repeated | `no-store` |
| Over `SuggestionsPerMinute` for the client IP; with `Retry-After` and `Lucene-Suite-Limit: suggestions` | 429 | | `no-store` |

Suggestions and corrections show only searches and words the visitor may see on an index that records access ([Secured content › Suggestions and corrections](secured-content#suggestions-and-corrections)), so a signed-in user's answer is never stored by a shared cache.

The endpoint never changes the host's rate limiter configuration, logs nothing per request (a rejected request logs a warning at most once a minute), and writes no analytics rows.

**Render the strings as text.** Suggestions are past visitor input, or texts added for the index ([Query suggestions › Suggestions you add](suggestions#suggestions-you-add)): untrusted text. Render them with `textContent` (or an HTML-encoding template), never `innerHTML`.

### Language of the suggestions

On an index with several languages, the endpoint suggests the searches visitors made in one language, decided exactly as the [search endpoint](search-endpoint) decides the language it shows ([Localization › Where the language comes from](localization#where-the-language-comes-from)):

- **With `lang`**, a BCP 47 tag such as `de-DE`: the index language the tag names. A well-formed tag that names none suggests from every search.
- **Without `lang`**: Kentico's preferred language of the request. On the endpoint's route, which has no language prefix, that is the language of the channel's domain, or else the channel's primary language.

Both come from the URL alone: the query string, or the host and path the channel is found by. No cookie or header decides the language, so `public, max-age` never lets a shared cache answer one language's request with another language's suggestions.

On an index with one language, or with `ScopeToLanguage` off ([Configuration › Widgets](configuration#widgets-suitewidgetsoptions)), `lang` is ignored and every search is suggested. The shipped scripts send the page's language: the search box suggestions and the autocomplete's `suggestionsSource` ([JavaScript search › The page's language](javascript#the-pages-language)). Which searches each language offers is described in [Query suggestions › On an index with several languages](suggestions#on-an-index-with-several-languages).

## Did you mean endpoint

`MapLuceneSuiteSuggestions` also maps `GET {pattern}/did-you-mean?index={index}&q={text}` on the same endpoint:

```bash
curl -i "https://localhost/lucenesuite/suggest/did-you-mean?index=DancingGoatSample&q=espreso"
```

```
HTTP/1.1 200 OK
Cache-Control: public, max-age=60

["espresso"]
```

- **Body:** a JSON array with zero or one string, the corrected query text from [`DidYouMeanAsync`](suggestions-ui#did-you-mean-in-your-own-ui). The source of the correction is not sent.
- **The threshold is not checked:** any text gets a correction when one exists, whatever its result count. The [result check](suggestions#where-suggestions-come-from) still applies: a correction is returned only when it finds more results than the text sent.
- **Same rules as suggestions:** the same `SuggestionIndexes` opt-in, 100-character input limit, [`lang`](#language-of-the-suggestions), `SuggestionsPerMinute` budget (shared with suggest requests) and `Cache-Control`, with the statuses in the table above. A last path segment other than `did-you-mean` answers 404. With a language, the past searches it corrects from are that language's, and the result check counts that language's documents only.
- Like suggestions, it writes no analytics rows. Render the string as text.

## Rate limits and proxies

POST events, suggest requests (Did you mean requests included), search endpoints and type-ahead endpoints are limited per client IP, each with its own budget: `EventsPerMinute`, `SuggestionsPerMinute`, `SearchesPerMinute` and `TypeAheadPerMinute` ([Configuration › Widgets](configuration#widgets-suitewidgetsoptions)). The budgets are counted in memory, without touching the host's own rate limiter configuration. A budget allows bursts of up to its value, then its value a minute, and every `429` carries `Retry-After` and `Lucene-Suite-Limit` ([Search endpoint › Rate limit](search-endpoint#rate-limit)).

Pages share the `SearchesPerMinute` budget with the search endpoints: a page that runs a declared search (the widgets, the components or `SuiteSearchPages.GetAsync`) takes one permit per request, however many components it has. A page whose query string asks for no search, and Page Builder edit mode, take none. Over the budget the page's search does not run and is not recorded: its status is `Unavailable`, and the components show their unavailable state.

The limit uses `HttpContext.Connection.RemoteIpAddress`. Behind a reverse proxy, load balancer or CDN that address is the proxy's, so every visitor shares one budget. To give each visitor their own:

1. In `Program.cs`, accept the proxy's `X-Forwarded-For` header from the proxy's address only, and run the forwarded headers middleware before everything else:

   ```csharp
   using System.Net;

   using Microsoft.AspNetCore.HttpOverrides;

   builder.Services.Configure<ForwardedHeadersOptions>(options =>
   {
       options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
       options.KnownProxies.Add(IPAddress.Parse("10.0.0.4")); // the proxy's address
   });

   var app = builder.Build();
   app.UseForwardedHeaders();
   ```

   For proxies that share a subnet, add the subnet instead: `options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/24"));`. The other settings are in Microsoft's [Configure ASP.NET Core to work with proxy servers and load balancers](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer).
2. Deploy, and have two visitors search through the proxy. When one goes over `SearchesPerMinute` and gets `429`, the other still gets answers.

If the proxy already rate-limits, turn the Suite's limit off by setting its budget to 0: `EventsPerMinute`, `SuggestionsPerMinute`, `SearchesPerMinute` or `TypeAheadPerMinute` in `AddLuceneSuiteWidgets(options => …)`.

`MapLuceneSuiteEvents` returns its `RouteGroupBuilder` and `MapLuceneSuiteSuggestions` its `RouteHandlerBuilder`, so you can add host conventions such as `.RequireRateLimiting(...)` or `.RequireHost(...)`.

### Related pages

- [Widgets › Setup](widgets#setup)
- [Search endpoint](search-endpoint)
- [Configuration › Widgets](configuration#widgets-suitewidgetsoptions)
- [Analytics client contract](analytics-client-contract)
