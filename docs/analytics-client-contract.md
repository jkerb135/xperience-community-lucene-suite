---
title: Analytics client contract
parent: Developers
nav_order: 100
---

# Analytics client contract

How a custom search UI (or your own endpoint) feeds Lucene Suite analytics. The browser decides where one logical search ends and the next begins, by minting a `searchId`. The server stores one raw row per answered request, and the rollup then merges rows into logical searches. Between requests, each instance keeps only the steps it recorded recently, in memory, to recognize a repeated or reused step ([Search endpoint › Repeated and reused steps](search-endpoint#repeated-and-reused-steps)). The rows merge the same way whichever instance answered, so this works on a web farm, and nothing about the visitor is stored.

The executable form of these rules is [`analytics-test-vectors.json`](analytics-test-vectors.json). The Suite tests, the rollup and the Widgets JS client all check against it, so if this page and the file disagree, the file wins. The file's `settings` hold the defaults; a case may override some of them.

## Settings

Every number below is a server setting, bound from the `LuceneSuite` configuration section (for example `appsettings.json`) and validated at startup. **A client must use the values the server is configured with, not these defaults.** The optional Widgets package serves them as JSON from `GET /lucenesuite/events/settings` (same names as the vectors' `settings`, plus `eventsUrl`); its JS client reads them with `loadSettings`. A client that does not use the package must be kept in step by hand. The numbers in the rest of this page are the defaults.

| Setting | Default | Configuration key | Used by |
|---|---|---|---|
| Text-change window | 30 s | `LuceneSuite:Analytics:Merge:TextChangeWindow` | client rule 2; rollup split |
| One-edit typo minimum length | 4 | `LuceneSuite:Analytics:Merge:TypoOneEditMinLength` | client rule 5 |
| Two-edit typo minimum length | 8 (must exceed the one-edit length) | `LuceneSuite:Analytics:Merge:TypoTwoEditMinLength` | client rule 5 |
| Deep-backspace ratio | 0.5, range (0, 1) | `LuceneSuite:Analytics:Merge:DeepBackspaceRatio` | client rule 6 |
| Attribution window | 1 h | `LuceneSuite:Analytics:Attribution:AttributionWindow` | §3; also the longest a logical search lasts |

The other `LuceneSuite:Analytics` settings (recording, retention, surfacing and the rollup job) have no client impact; their defaults and limits are in [Configuration › Analytics](configuration#analytics).

Two things are deliberately **not** configurable, because changing them would make stored daily history incomparable: days are UTC days (a logical search belongs to the UTC day of its first request; reports may convert for display), and the latency histogram buckets are fixed at 10, 25, 50, 100, 250, 500, 1000, 2500 and 5000 ms (inclusive upper bounds) plus an overflow bucket.

## Widgets package

`XperienceCommunity.Lucene.Suite.Widgets` implements the browser side of this page:

- `services.AddLuceneSuiteWidgets()` and `app.MapLuceneSuiteEvents()` map `POST /lucenesuite/events`, which takes the clicks and conversions of §3 as JSON, and `GET /lucenesuite/events/settings`. Their bodies, limits and answers are in [Browser endpoints › Events](endpoints#events-maplucenesuiteeventspattern--lucenesuiteevents).
- `_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js` is a dependency-free ES module: `createSearchTracker(settings).beforeSend(input, isSubmit, now)` implements §2, `sendClick`/`sendConversion` implement §3, and `formatResultReference`/`parseResultReference` handle the `sr` parameter (`SuiteResultReference` on the server). It is tested against the vectors.

### Server-rendered search components

The [server components](components) (`<lucene-suite-search-box>`, `<lucene-suite-hits>` and the others), the Page Builder widgets and a page built on `SuiteSearchPages.GetAsync` ([Server components › Your own search page](components#your-own-search-page)) render a tracked search page without client code. All of them that name one declared search share **one** search per request, driven by the URL as a [search endpoint](search-endpoint#query-string) reads its query string: `q`, `page`, the definition's filter names, and `sid` and `seq`, the continuation of a search that paging and filter links carry (the search's `SearchId` and `seq + 1`).

- The search box form carries no `sid`, so a submit starts a new server-minted search (`IsSubmit = true` when `q` is not empty).
- `sid`/`seq` are honoured only on same-origin navigation (`Sec-Fetch-Site: same-origin`, or no header). A pasted, bookmarked or cross-site link starts a new search instead of colliding with the original visitor's rows.
- Result links get `sr=` and click-beacon attributes only when they stay on the site; other URLs are linked plainly, and anything that is not a relative path or http/https URL is not linked.
- A page that ran a search is sent with `Cache-Control: no-store` and is never stored by ASP.NET output caching. Do not cache search URLs in a CDN either: cached HTML replays one visitor's `sid`/`seq` and context-specific results to everyone. Add `X-Robots-Tag: noindex` yourself if results pages should not be indexed.
- The declared search's settings ([Server components › Declare a search](components#declare-a-search)) set the page size and browse-all; the site-wide defaults are `PageSize` and `SearchOnEmptyQuery` ([Configuration › Widgets](configuration#widgets-suitewidgetsoptions)). *Contact group* rule conditions read the current contact's groups themselves ([Rules and synonyms › Contact groups](rules-and-synonyms#contact-groups)); a contact is never created for this.
- Override the markup with views at `Views/Shared/LuceneSuite/` in the site ([Server components › Overriding the component markup](components#overriding-the-component-markup)).

### Plugins on server-rendered pages

A declared search rendered with the server components inside a [search root](components#search-root) records its search on the server, as above. Plugins on that page ([JavaScript on server-rendered pages](javascript-server-pages)) send no search request. Their store's `refine`, `clear` and `setPage` load the next page with `sid` (the recorded search ID as 32 hexadecimal digits, without hyphens, as the server's links write it) and `seq` (the recorded sequence + 1), never `submit` or `dym`. The server records that step as a continuation of the same search, under the same same-origin rule as its own links. `followDidYouMean` loads the answer's `didYouMean.query`, which carries `dym` when the search was recorded. A URL that already held an older `sid`, `seq`, `submit` or `dym` loses them first, so each step is sent once.

The DOM events `lucene-suite:hit-click` and `lucene-suite:suggestion` ([JavaScript search › DOM events](javascript#dom-events)) send nothing. `lucene-suite:hit-click` follows the click beacon of §3, which is unchanged.

### Page Builder widgets

The search box, filters and results widgets ([Widgets › Page Builder widgets](widgets#page-builder-widgets)) render the [server components](components) of the search they name, so they read the URL and record searches as a [search endpoint](search-endpoint#tracking) does, under the search's name.

- **Preview and Page Builder edit mode are never tracked.** Searches there send `TrackAnalytics = false`, *Contact group* rule conditions see no contact groups, and result links carry no `sr=` or beacon data. If the preview state cannot be read, the search is treated as preview: it is not tracked. Projectors still get `IsPreview` `false` then, and the search box widget resolves its results page as published, so no draft content reaches visitors.
- **Do not cache pages that contain these widgets.** That means no `<cache>` tag helper around them, no Kentico page output caching and no CDN caching of search URLs. Cached HTML replays one visitor's `sid`/`seq` links and context-specific results to everyone, and skips analytics.

## 1. Search requests

Send these on every `SuiteSearchRequest`:

| Field | Value |
|---|---|
| `SearchId` | The current `searchId` (see §2). Leave it null only for server-rendered or no-JS requests; the server then mints one and returns it in `SuiteSearchResponse.SearchId`. Adopt it and continue at `Sequence = 2`. |
| `Sequence` | 1-based counter within the `searchId`, incremented on every request you send. |
| `IsSubmit` | `true` only for an explicit submit (Enter or the search button). Typing, paging, filtering and sorting send `false`. |
| `TrackAnalytics` | `false` for anything that is not a visitor's search: count probes ("Show 12 results"), previews, admin tools, health checks. |

Only the results instance logs. As-you-type dropdowns that preview results should send `TrackAnalytics = false`; otherwise a header box plus the results page count the same search twice.

## 2. When to mint a new `searchId`

Keep the state per search-UI instance in **page memory only**: no cookie, no `localStorage`. Normalize with `norm(q)` = trim, collapse whitespace, lower-case.

Before sending a debounced search with `q = norm(input)`, mint a new id (16 random bytes from `crypto.getRandomValues`, formatted as a GUID) and reset `seq = 0` when **any** of these holds:

1. There is no `searchId` yet (new page, new tab, reload).
2. `q ≠ lastQ` and more than the **text-change window** (30 s) has passed since the last request. A page, filter or sort change with an unchanged `q` never times out. (The rollup still ends a logical search one attribution window after its first request and counts later requests as a new one; the client does not need to rotate the id for that.)
3. The search was submitted and (`q ≠ lastQ` or this request is itself a submit). After Enter, paging and filtering keep the id; new text or a re-submit starts a new one.
   When Enter opens a server-rendered search page instead, send the submit's `searchId` and `sequence` to it as `sid`, `seq` and `submit=1` ([page search URL](components#declare-a-search)).
4. `q` is empty and `lastQ` is not, or the other way round. An empty (match-all) query never continues anything and is never continued.
5. `q ≠ lastQ` and `q` is not a continuation of `lastQ`. A continuation is either string being a prefix of the other, or a typo:
   - shorter than the one-edit minimum (4; measured on the shorter string): no typo tolerance (`tv` → `pc` is two searches);
   - from the one-edit minimum up to the two-edit minimum (4–7 characters): at most 1 edit (`ipad` → `ipod` continues, `ipad` → `imac` does not);
   - the two-edit minimum (8) or more: at most 2 edits.
   Edits are optimal-string-alignment distance, so a transposition counts as one edit (`grinder` → `grindre`).
6. **Deep backspace:** `q` extends `lastQ` or is a typo of it, the visitor had backspaced to less than the deep-backspace ratio (half) of the text they started from (`minLen < ratio · len(anchor)`), and `q` is not a prefix of that text. For example, `laptop` → … → `l` → `la` → `lam` splits at `lam`.

```js
function beforeSend(input, isSubmit, now) {
  const q = norm(input), changed = q !== s.lastQ;
  const mint = s.searchId == null
    || (changed && now - s.lastSentAt > cfg.textChangeTimeoutMs)
    || (s.submitted && (changed || isSubmit))
    || ((q === "") !== (s.lastQ === ""))
    || (changed && !continues(s.lastQ, q))
    || (changed && (q.startsWith(s.lastQ) || typo(s.lastQ, q))
        && s.minLen < cfg.deepBackspaceRatio * s.anchor.length && !s.anchor.startsWith(q));
  if (mint) Object.assign(s, { searchId: newGuid(), seq: 0, anchor: q, minLen: q.length, submitted: false });
  if (q.length < s.lastQ.length && s.lastQ.startsWith(q)) s.minLen = Math.min(s.minLen, q.length);
  if (!s.anchor.startsWith(q)) Object.assign(s, { anchor: q, minLen: q.length });
  s.seq++; s.lastQ = q; s.lastSentAt = now; s.submitted ||= isSubmit;
  return { searchId: s.searchId, sequence: s.seq, isSubmit };
}
```

This is `beforeSend` of `createSearchTracker` in `lucene-suite.js`, reduced: the module passes `cfg` to `typo` as a third argument. Use a monotonic clock (`performance.now()`) for `now`. `cfg` holds the server's settings; `typo(a, b)` uses `cfg.typoOneEditMinLength` and `cfg.typoTwoEditMinLength`.

## 3. Clicks and conversions

Call `ISearchInteractionLogger` from your endpoint or controller:

```csharp
logger.LogClick(new SearchClick(searchId, sequence, itemGuid, position, eventId)); // the visitor opened a result
logger.LogConversion(searchId, sequence, itemGuid, position, eventId);              // a goal attributed to a result; position optional
```

- `sequence` is the `Sequence` of the request whose **response** listed the item, not the latest one sent.
- `position` is 1-based and absolute: `(page − 1) · pageSize + indexOnPage`, from 1 to 1000.
- `eventId` is a random GUID you mint **once per event** and resend unchanged on retry, so a retried beacon is counted once. If you leave it null, the server mints one, and a retry then counts twice.
- Invalid arguments (empty GUIDs, `sequence < 1`, position out of range) throw `ArgumentException` synchronously. Return HTTP 400 for them. Storage problems are never thrown.
- The logger skips bots, prefetch/prerender requests and disabled analytics on its own. It does **not** check whether the search or position really existed. The rollup checks that, and it only counts an interaction that arrives within the **attribution window** (1 hour) of the response it refers to, and a click only when its position was on the page that response returned.
- Send clicks with `navigator.sendBeacon`, with a `fetch(..., { keepalive: true })` fallback, so that navigating away does not cancel them.
- **Rate limiting is yours.** A custom endpoint must apply its own rate limit (for example ASP.NET Core's rate limiter, keyed in memory by IP, which is never stored). The optional Widgets package adds one to its endpoint (`EventsPerMinute`, default 60 per IP; 0 turns it off when a proxy or CDN limits requests).

### Click text (contract v2)

A click may also carry the query of the result list and the title of the clicked result, for the contact's **Search result clicked** activity (see [Search activities](activities#what-is-logged)):

```csharp
logger.LogClick(new SearchClick(searchId, sequence, itemGuid, position, eventId, queryText, resultTitle));
```

- Both are optional. v1 calls and beacon bodies without them keep working unchanged; the click is recorded exactly as before.
- Both are **untrusted** client input. The query is scrubbed like stored query text (emails and long numbers replaced), the title only has its whitespace collapsed and control characters removed, and both are used only as the activity's value and title. Neither is ever stored in the Suite's analytics tables. A forged beacon can only write text into the activities of the forging visitor's own contact.
- Widgets beacon fields: `query` (the results list's `data-lucene-suite-query`, which the results view renders already scrubbed) and `title` (the link's `data-lucene-suite-title` when present, else its text, trimmed, whitespace collapsed). The client cuts each to 100 UTF-16 units without splitting a surrogate pair and omits empty ones, so a click with both stays under the 1 KB body limit. The endpoint drops a field that is not a string or is longer than 100 characters instead of rejecting the event.
- `docs/analytics-test-vectors.json` is unchanged: the vectors define when a search id is minted and whether a click is attributed, and the click text affects neither.

### Conversions on a later page

A conversion usually happens after the visitor has left the results page (a product page, the cart, a form). The Suite adds no device storage, so the ids have to travel with the visitor:

- **On result links:** put the ids in the URL, for example `/products/grinder?sr=<searchId>.<sequence>.<position>`. The parameter holds only random ids, nothing about the visitor. On the target page, parse and validate it, and pass it to `LogConversion` when the goal completes. Validate it like any other input; tampered values only produce an unattributed or rejected event.
- **Or in server-side state the site already has** (for example a cart line or an existing session) that is carried to the point of conversion.

If neither is available, conversions cannot be attributed. That is the cost of storing no identity.

## 4. Sessions and privacy

- No contact id, IP, user agent or hash is ever stored.
- When the Kentico cookie level is Visitor or All, the Suite sets a random `lucenesuite.session` cookie (30-minute sliding expiry, HttpOnly, no contact link) and stores its value with searches and interactions. Below Visitor, events carry no session id. You need to do nothing for this.
- Calls made outside a request (background jobs) are recorded without a session id.

## 5. Known gaps

- The server trusts the client's boundary decisions. A client that reuses one id across unrelated queries under-counts searches; one that mints an id on every keystroke over-counts them.
- The deep-backspace rule is a length-ratio heuristic. With the default ratio 0.5, and because trailing spaces are trimmed, `coffee grinder` → `coffee ` → `coffee beans` is two searches; a ratio of 0.4 keeps it one (see the vectors).
- Without JavaScript, every paginated link is a new server-minted search.
