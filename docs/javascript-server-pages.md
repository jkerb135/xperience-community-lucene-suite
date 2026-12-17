---
title: JavaScript on server-rendered pages
parent: Developers
nav_order: 70
---

# JavaScript on server-rendered pages

A page rendered with the [server components](components) can host your plugins too. Its [search root](components#search-root) holds the search endpoint's answer for the page's own URL, so the plugins render that answer without a second request, and the store changes the search by loading the server's page for the next search. The server's markup stays as it is: the core never re-renders or re-fetches the components.

1. Wrap the components in the search root of the declared search, `<lucene-suite-search search="Store">` or `@using (await Html.LuceneSuite().BeginSearchAsync("Store"))` ([Server components › Search root](components#search-root)).
2. Put an element with `data-lucene-suite-plugin="name"` inside the root for each plugin, and define the plugins with [`definePlugin`](javascript#plugins) in your page module.
3. Load the core. With `AssetsInLayout` on, the layout's `<lucene-suite-scripts />` loads it ([Server components › Load them from the layout](components#load-them-from-the-layout)); with it off, the first search root of the page writes the core's script tag. Your module imports `definePlugin` from the core's URL, as in [Attach a search](javascript#attach-a-search), step 3.

When it worked, the plugin elements show the search on load, and the browser's network tab shows no request to a search endpoint.

## How plugins render on a server page

The core starts every element with `data-lucene-suite-page` when [roots start](javascript#load-the-script), except one inside a `data-lucene-suite-endpoint` root. Code can start a root added later with `startPage(root)`, which returns the root's store; a root that already started returns the same store.

One microtask after the root starts, so hooks added right after `startPage` see the load:

1. Each bound element inside the root mounts (`mount`), as on an endpoint page ([Bind an element](javascript#bind-an-element)). A hook a plugin adds in `mount` sees the load.
2. Each bound element renders once, with the view `{ status, response, state }`:
   - `status` is the answer's status: `ok`, `notSearched`, `unavailable` or `invalid`. There is no `loading`.
   - `response` is the answer, the endpoint's JSON ([Search endpoint › Response](search-endpoint#response)); `null` when the status is `invalid`.
   - `state` is read from the page URL with the names of the answer's `filters`, as [`readState`](javascript#helper-functions) reads it.
3. `afterSearch` fires once, with the same view.

A plugin defined after that renders once on each started root still in the page, with that root's view; a root removed from the page is dropped. Elements already rendered do not render again.

A root whose data block is missing, is not JSON, or holds a status other than these four renders `unavailable` with `response` `null`, and logs one `console.error`; nothing throws.

On a server page the core never sends a request, never writes the history and never intercepts a form submit. The only markup it changes outside plugin elements is the submit button of a [sort form that submits on change](#sort-that-submits-on-change).

## The store on a server page

`startPage(root)` and the plugins' third argument give a store with the [same members](javascript#the-store). The page reloads for every change, so the store's `state` is always the state of the page URL.

| Member | On a server page |
|---|---|
| `refine(name, values)`, `clear(name?)`, `setPage(page)` | Fire `stateChange`, then `beforeSearch`, with the next state, then go to its page URL with `location.assign`. The URL is [`pageUrl`](javascript#helper-functions) of the state: the page's path and its other query keys, the search keys replaced, and `sid`, `seq`, `submit` and `dym` removed. When the answer was recorded (it has a `searchId` and a `sequence`), `sid` is added with the search ID in the server's format (32 hexadecimal digits, no hyphens) and `seq` with the answer's sequence + 1, so the next page continues the search, as the server's own links do. A change that leaves the state as it is does nothing. They throw as on an endpoint page and return a promise that resolves once the navigation is asked for. |
| `followDidYouMean()` | Fires `stateChange` and `beforeSearch` with `{ q: didYouMean.text, page: 1, filters: {} }`, then goes to the answer's `didYouMean.query` exactly (`?q=…`, with `dym` when the search was recorded). Does nothing without a Did you mean. |
| `url(state)` | The URL `refine` and the others would go to, without navigating. |
| `on(hook, callback)` | As on an endpoint page. `afterSearch` fires once, on load. |

## Filter changes from server links

The server components change the search through links and GET forms: facet and Clear links, range and sort forms, pagination, Did you mean. Each loads the next page, and the root reports it before the browser leaves:

- A click on a link (`a[href]`) inside the root whose URL has the page's origin and path fires `stateChange` once with the state the link's query carries.
- A submit of a GET form inside the root whose `action` has the page's path (no `action` is the page itself) fires `stateChange` once with the state its fields carry. A range form's `{name}.min` and `{name}.max` count as `{name}=min..max`, as the server reads them ([Server components › Filters](components#filters)); both empty is no range.

The navigation is never stopped. Nothing fires for a click with Ctrl, Alt, Shift or ⌘ held, a button other than the primary one, a click a handler already stopped with `preventDefault`, a link to another path or origin, a POST form, or a form whose `action` is another path. `beforeSearch` and `afterSearch` fire on the next page.

## Sort that submits on change

A GET form with `data-lucene-suite-submit-on-change` submits (with `requestSubmit`) when one of its selects changes, and the core hides its `button[type="submit"]` elements (`hidden`). This holds for a form inside a page root, and for one anywhere else in the page as first loaded, such as the filters widget's sort next to the results widget's root. A page that loads the core twice still submits once per change. Without JavaScript the button stays and works. The shipped sort form carries the attribute when `SortSubmitsOnChange` is on ([Server components › Sort that submits on change](components#sort-that-submits-on-change)).

## Pages that swap the root (htmx)

The core starts the roots of the first load only. A page that replaces its search root without a full load, as htmx does with `hx-boost`, starts each new root itself. The example store's htmx page works this way ([Example store › The htmx interface](example-store#the-htmx-interface)).

1. On the server, answer htmx's requests (they carry the `HX-Request` header) with the region that holds the root, and send `Vary: HX-Request` so caches keep the full page and the region apart.
2. In your page module, start the roots after each swap:

   ```js
   import { startPage } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

   const startRoots = () => document.querySelectorAll("[data-lucene-suite-page]").forEach((root) => startPage(root));
   document.addEventListener("htmx:afterSettle", startRoots);
   ```

3. Turn htmx's history cache off on the page, in `<head>`:

   ```html
   <meta name="htmx-config" content='{"historyCacheSize":0,"refreshOnHistoryMiss":true}' />
   ```

   By default htmx keeps a snapshot of each page it leaves in `localStorage`, and those snapshots hold the visitor's typed queries and the search IDs. With the cache off, Back and Forward reload the page from the server, and the core starts its root as on any first load.

4. Put `hx-boost="false"` on the links inside the boosted element that leave the page: around the hits, and on any link to another page. With `hx-select`, htmx would otherwise load that page and swap in a region it does not have.

When it worked, a filter click loads one page request, the plugins in the new region show the new search, and a hit click sends one beacon.

- **The URL is current.** `startPage` reads the state from `location.search`. htmx 2 pushes the new URL before it swaps, so on `htmx:afterSettle` the new root reads its own URL.
- **Starting twice is safe.** A root that already started returns its store and binds nothing again, so the listener can start every root on each event.
- **A removed root is dropped.** A plugin defined later binds only in the roots still in the page.
- **Clicks record once.** The click script listens on the document, so hits in a swapped-in region send one beacon each.
- **No `stateChange` for a boosted link.** htmx calls `preventDefault` on the links it boosts, so the old root does not report them ([Filter changes from server links](#filter-changes-from-server-links)); the new root renders its plugins with the new state instead.

## Write a component for a server page

This walk-through adds a line above the results of a server-rendered search page that names the words synonyms added to the search, from the answer's `rules` ([Search endpoint › Rule output](search-endpoint#rule-output)). It assumes the declared search `Store` ([Server components › Declare a search](components#declare-a-search)) and `<lucene-suite-scripts />` in the layout with `AssetsInLayout` on.

1. In the search page's view, wrap the components in the root and add the plugin's element:

   ```cshtml
   @addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets

   <lucene-suite-search search="Store">
       <lucene-suite-search-box search="Store" />
       <div data-lucene-suite-plugin="site-also-searched"></div>
       <lucene-suite-stats search="Store" />
       <lucene-suite-hits search="Store" />
       <lucene-suite-pagination search="Store" />
   </lucene-suite-search>
   <script type="module" src="~/js/site-search-page.js" asp-append-version="true"></script>
   ```

2. Create `wwwroot/js/site-search-page.js`:

   ```js
   import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

   definePlugin("site-also-searched", {
     render(element, view) {
       const synonyms = view.status === "ok" ? view.response.rules.synonyms : [];
       // Text only, so no visitor input becomes markup.
       element.textContent = synonyms.length > 0 ? `Also searched: ${synonyms.join(", ")}` : "";
     },
   });
   ```

3. Open the page with a word that has a synonym ([Rules and synonyms › Synonyms](rules-and-synonyms#synonyms)). "Also searched: …" appears above the result count. The network tab shows the page and the scripts, and no request to a search endpoint. Choose a filter: the next page shows the line for its own search.

The same plugin runs unchanged on a page attached to an endpoint ([Attach a search](javascript#attach-a-search)), where it renders after every answer. The example store's `/search/tag-helpers` shows the rule banner, "Also searched" and "Ignored" this way: [Example store › The tag helpers interface](example-store#the-tag-helpers-interface).

### Related pages

- [JavaScript search](javascript)
- [Server components](components)
- [Server components › Search root](components#search-root)
