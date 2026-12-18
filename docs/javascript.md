---
title: JavaScript search
parent: Developers
nav_order: 65
---

# JavaScript search

Attach a search page to a [search endpoint](search-endpoint) with markup and a few render functions. The Suite's `lucene-suite-search.js` reads the search from the page URL, sends it to the endpoint with the analytics IDs, keeps the browser history in step and calls your plugins to render each answer. Plugins never build endpoint URLs and never see the analytics protocol.

This page is the reference for the module. The Suite ships one plugin, the hit list of [`createHitsPlugin`](#render-hits); you write the others with [`definePlugin`](#plugins). The same plugins run on a page the server renders with the [server components](components): they render the server's answer without a second request ([Server-rendered pages](javascript-server-pages)), and [Write a component for a server page](javascript-server-pages#write-a-component-for-a-server-page) walks through one from start to finish. The shipped scripts also announce result clicks and picked suggestions as [DOM events](#dom-events).

For a search box that lists suggestions, recent searches and item previews as the visitor types, on any page, see [Autocomplete](autocomplete). It hands its search over to a search page on this module ([A search handed over in the URL](#a-search-handed-over-in-the-url)).

## Attach a search

1. Map a search endpoint ([Search endpoint › Map an endpoint](search-endpoint#map-an-endpoint)), for example `/api/store` on a definition with the filters `brand` and `price`. To record the searches in Search reports, also map the events endpoint with `MapLuceneSuiteEvents()` ([Browser endpoints](endpoints)).
2. In the Razor view of the search page, add the root element. Every element a plugin renders goes inside it, and so does the search form:

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Search
   @inject SuiteSearchPages SearchPages

   <div data-lucene-suite-endpoint="@(Context.Request.PathBase + "/api/store")"
        data-lucene-suite-filters="brand price"
        data-lucene-suite-events="@SearchPages.EventsUrl(Context)"
        data-lucene-suite-initial="none">
       <form method="get" role="search">
           <input type="search" name="q" maxlength="256" aria-label="Search" data-lucene-suite-plugin="site-query" />
           <button type="submit">Search</button>
       </form>
       <p data-lucene-suite-plugin="site-status"></p>
       <ol data-lucene-suite-plugin="site-hits"></ol>
       <section data-lucene-suite-filter="brand"></section>
   </div>
   <script type="module" src="~/js/site-search.js" asp-append-version="true"></script>
   ```

3. Write the plugins in `wwwroot/js/site-search.js`. The module imports the Suite's core, which starts every root on the page by itself:

   ```js
   import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

   // The search box shows the searched text, also after Back and Forward.
   definePlugin("site-query", {
     render(input, view) {
       input.value = view.state.q;
     },
   });

   // One line about the state of the search.
   definePlugin("site-status", {
     render(element, view) {
       const texts = { notSearched: "Type to search.", loading: "Searching…", invalid: "This search could not be run.", unavailable: "Search is unavailable." };
       element.textContent = view.status === "ok" ? `${view.response.totalHits} results` : texts[view.status];
     },
   });

   // The hits as text.
   definePlugin("site-hits", {
     render(list, view) {
       if (view.status === "loading") return;
       const hits = view.status === "ok" ? view.response.hits : [];
       list.replaceChildren(...hits.map((hit) => {
         const item = document.createElement("li");
         item.textContent = hit.data?.title ?? "";
         return item;
       }));
     },
   });

   // Every facet filter: a check box per value; checking one refines the search.
   definePlugin("XperienceCommunity.LuceneSuite.Facet", {
     render(section, view, store) {
       if (view.status === "loading") return;
       const filter = view.filter;
       section.replaceChildren(...(view.status === "ok" && filter?.options ? filter.options : []).map((option) => {
         const label = document.createElement("label");
         const box = document.createElement("input");
         box.type = "checkbox";
         box.checked = option.selected;
         // The list is rebuilt on every answer; keyboard focus moves to the new box with the same key.
         box.setAttribute("data-lucene-suite-focus", `${filter.name}:${option.value}`);
         box.addEventListener("change", () => {
           const current = store.state.filters[filter.name] ?? [];
           store.refine(filter.name, box.checked ? [...current, option.value] : current.filter((value) => value !== option.value));
         });
         label.append(box, ` ${option.label} (${option.count})`);
         return label;
       }));
     },
   });
   ```

4. Open the page with `?q=lathe`. The box shows `lathe`, the status line shows the number of results, the list shows the hit titles and the `brand` section lists its values. Check a brand: the URL becomes `?q=lathe&brand=…` without reloading, and the list changes. Press Back: the previous results come back.

Plugins write text with `textContent`, never `innerHTML`: titles, labels and rule data in the response are visitor or editor input.

### Root attributes

The root is the element with `data-lucene-suite-endpoint`. Its attributes are read once, when the root starts:

| Attribute | Value | Meaning |
|---|---|---|
| `data-lucene-suite-endpoint` | URL | The search endpoint, with the application's path base. Marks the element as a root. |
| `data-lucene-suite-filters` | Filter names separated by spaces | The declared filters of the endpoint's definition that this page reads from its URL and sends. Missing: no filters. A name the definition does not declare makes the endpoint answer 400 as soon as it has a value ([Requests that get 400](search-endpoint#requests-that-get-400)). |
| `data-lucene-suite-events` | URL | The events endpoint, from `SuiteSearchPages.EventsUrl(Context)`. The analytics settings are read from `{value}/settings`. Missing (as when `EventsUrl` returns null because `MapLuceneSuiteEvents` was not called): requests carry no search ID ([What is recorded](#what-is-recorded)). |
| `data-lucene-suite-initial` | `none` | The server rendered no results in the root, so the root searches on load when the URL holds text or a filter value. Without this attribute the root holds server-rendered results and sends nothing on load ([What is recorded](#what-is-recorded)). |
| `data-lucene-suite-search-id` | The search ID of the server-rendered results | Read only without `data-lucene-suite-initial="none"`: the first request continues this search. |
| `data-lucene-suite-sequence` | A whole number from 1 | The sequence of the server-rendered results; the first request sends it + 1. Needs `data-lucene-suite-search-id`. |
| `data-lucene-suite-history` | `none` | The root reads its state from the page URL on load and never writes the URL; after load its state lives in memory only ([URL and history](#url-and-history)). |
| `data-lucene-suite-history` | `ignore` | The root neither reads nor writes the page URL: its state starts empty and lives in memory only. For lists whose state lives elsewhere, such as saved items ([URL and history](#url-and-history)). |
| `data-lucene-suite-follow` | `q` and filter names separated by spaces | The root is a section that follows the page's main search for those keys. It is never recorded, and its `data-lucene-suite-events`, `-initial` and `-history` are ignored ([Several sections on one page](#several-sections-on-one-page)). |

While a request is in flight the root carries `aria-busy="true"`. It turns `false` when the latest request has rendered its answer, failed or been aborted.

Inside the root, a form with an input named `q` is a search form: submitting it searches without reloading the page ([What is recorded](#what-is-recorded)). A form without an input named `q` submits normally.

### Load the script

The core is `~/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js`, a dependency-free ES module with no inline script, so a strict Content-Security-Policy works. Import it from your own module, as in step 3; that is all a page needs. The module has types for your editor and for TypeScript ([Use the types](#use-the-types-in-typescript-or-checked-javascript)).

A page can load the core more than once, for example from a script tag with `asp-append-version` next to your module's import, or from a bundle next to the served file. Every copy shares one registry, so each root starts once, each search is sent once, and a plugin defined through any copy binds in every root. A plugin name defined twice still throws, whichever copy defines it.

**With a bundler.** The modules ship in the NuGet package only; there is no npm package. Code that a bundler builds imports them from the served URL, and the bundler is told to leave that import to the browser, so the bundle always uses the files, and the version, of the installed package:

```js
import { start, definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
```

- Vite, in `vite.config.js`: `build: { rollupOptions: { external: [/^\/_content\//] } }`. The dev server serves only its own files, so also send `/_content` to the site: `server: { proxy: { "/_content": "https://localhost:5001" } }`, with your site's address.
- Rollup, in `rollup.config.js`: `external: [/^\/_content\//]`.
- esbuild: `--external:/_content/*`.

The built bundle then still contains the `import … from "/_content/…"` line. The page must be served by the Kentico site (or a proxy in front of it), because the files are only there, and a front end on another origin records no searches ([Search endpoint › Tracking](search-endpoint#tracking)).

Roots start on `DOMContentLoaded`, endpoint roots and [page roots](javascript-server-pages) alike. When the core is first imported later, they start on `load`, or at once when the page has already finished loading. Module scripts run before `DOMContentLoaded`, so plugins defined in page modules are registered before the first render.

## The store

`start(root)` returns the root's store. Your plugins receive it as their third argument, and code outside plugins gets it from `start`:

```js
import { start } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

const store = start(document.querySelector("[data-lucene-suite-endpoint]"));
store.on("afterSearch", (view) => {
  if (view.status === "ok") document.title = `${view.response.totalHits} results for ${view.state.q}`;
});
```

`start` is idempotent: a root that already started, by the Suite or by your code, returns the same store. It defers the load search by one microtask, so hooks added right after `start` at a module's top level see the load search. Call it yourself for a root added to the page after load.

A change made before that microtask replaces the load step. With `start(root).refine("sku", saved)` at a module's top level, the root sends only the `refine` request: no load search, and no `notSearched` render that could overwrite its answer.

| Member | What it does |
|---|---|
| `state` | The current search: `{ q, page, filters }`. `q` is the trimmed text, `page` the 1-based page, `filters` the values of each declared filter that has any (`{ brand: ["Hart", "Anvil"] }`); a filter without values is absent. `nl: "off"` is present when the text is searched as typed: after [natural-language filters](chat-features#what-the-search-returns) turned it into filters (the state is then the interpreted search) or with `nl=off` in the URL. |
| `refine(name, values)` | Sets a declared filter's values and goes to page 1. `values` is a string, an array of strings, or `null` (clears the filter); empty strings are dropped. Throws `Error` for a name not in `data-lucene-suite-filters`. |
| `clear(name?)` | Clears one declared filter, or every filter when no name is given, and goes to page 1. The text stays. Throws like `refine` for an undeclared name. |
| `setPage(page)` | Goes to a 1-based page. Throws `RangeError` for anything but a whole number from 1. A page beyond the endpoint's result window gets status `invalid`. |
| `followDidYouMean()` | Searches the latest response's `didYouMean.text` as a new submitted search, without filters, marked with the `dym` of `didYouMean.query`. Does nothing when the latest response has no Did you mean. |
| `url(state)` | The page URL (path and query string) of a state, for a link's `href`, so a link opens the same search in a new tab. Keys the root does not own are kept. |
| `on(hook, callback)` | Adds a hook ([Hooks](#hooks)) and returns a function that removes it. Throws `Error` for an unknown hook name. |

`refine`, `clear`, `setPage` and `followDidYouMean` return a promise that settles when the answer has rendered or been dropped; it never rejects. A change that leaves the search as it is sends nothing, adds no history entry and fires no hook: `refine` to the current values, `clear` of an empty filter, `setPage` to the current page.

Every change sends one request. A newer request aborts the one in flight, and the older answer is never rendered. Failed requests are not retried, except a `429`: the root waits out the answer's `Retry-After` and sends the change again once ([Waiting after a 429](#waiting-after-a-429)).

## Plugins

`definePlugin(name, plugin)` registers a plugin for every root on the page:

```js
definePlugin("site-count", {
  mount(element, store) {
    // Runs once, when the element binds: add listeners here.
  },
  render(element, view, store) {
    element.textContent = view.status === "ok" ? String(view.response.totalHits) : "";
  },
});
```

- `render` is required; `definePlugin` throws `TypeError` without it.
- A second `definePlugin` with the same name throws `Error`.
- A plugin defined after the roots started binds to the elements already on the page and renders the current view at once, when there is one.
- A plugin that throws is logged with `console.error`; the other plugins still render.

### Bind an element

An element inside a root binds to a plugin in one of two ways:

| Markup | Binds to |
|---|---|
| `data-lucene-suite-plugin="site-count"` | The plugin defined under that name. |
| `data-lucene-suite-filter="brand"` | The plugin defined under the `identifier` of the response's `brand` filter, such as `XperienceCommunity.LuceneSuite.Facet` for a `FacetFilter` ([Response](search-endpoint#response)). The view carries that filter's entry as `view.filter`. |

A filter element binds once a response lists its filter, so it renders from the first answer on. An element whose plugin is not defined stays as it is. Each element binds once; `mount` runs then.

### The view

`render(element, view, store)` receives:

| Field | Meaning |
|---|---|
| `status` | `notSearched`, `loading`, `ok`, `invalid` or `unavailable` ([Statuses](#statuses)). |
| `response` | The endpoint's JSON ([Response](search-endpoint#response)). While `loading`, the previous response, or `null` when there is none. `null` for `invalid` and for `unavailable` without a JSON body. |
| `state` | The search this view belongs to, as in `store.state`. |
| `filter` | Only for elements bound by `data-lucene-suite-filter`: the response's entry for that filter, or `undefined` when the response does not list it. |

### Statuses

| Status | When |
|---|---|
| `notSearched` | On load of a `data-lucene-suite-initial="none"` root whose URL has no text and no filter value; nothing is sent. Also an endpoint answer with that status, for example after the form is submitted empty. |
| `loading` | A request was sent and has not been answered. |
| `ok` | The endpoint answered with results. |
| `invalid` | The endpoint answered `400`: the URL holds a value the definition refuses, such as `price=abc`. |
| `unavailable` | The endpoint answered an error status (a `429` only when the one retry after its `Retry-After` was refused too), the network failed, the body was not JSON, or the endpoint reported `unavailable` ([Waiting after a 429](#waiting-after-a-429)). |

### When plugins render

Every bound element renders:

- with `loading` when a request is sent, and again with its answer;
- on load of a `data-lucene-suite-initial="none"` root without text or filter values, once with `notSearched`, unless your code changed the search before the load step ([The store](#the-store)).

A root without `data-lucene-suite-initial="none"` holds the server's results: its plugins mount on load but render nothing until the first request.

### Keep keyboard focus

A plugin that rebuilds its controls removes the one the visitor just used, and the browser then drops the keyboard focus. Give each rebuilt control (a link, button, input or select) a `data-lucene-suite-focus` with a value that is unique in the root and the same in every render, such as `brand:Hart` or `page:2`:

```js
link.setAttribute("data-lucene-suite-focus", `page:${page}`);
```

When the focused element is gone after the plugins of a root rendered, the core moves the focus inside that root, without scrolling, to the first of these that can take it:

1. the element with the same `data-lucene-suite-focus` value;
2. the element with the same `id`;
3. the plugin's element that held the control, which gets `tabindex="-1"` when it needs one.

Focus that is outside the root, on an element that is still in the page, or already moved by a plugin or the visitor stays where it is.

## Render hits

`createHitsPlugin` renders the hits of each response as one list, with one renderer per content type. The plugin builds the list and each hit's link, with the result reference and the attributes the click script reads, so your code never writes `sr` or a `data-lucene-suite-*` attribute.

1. In the root, add a container for the list. Use a `div` or `section`, not an `ol`: the plugin puts its own `ol` inside.

   ```html
   <div data-lucene-suite-plugin="site-hits"></div>
   ```

2. In your module, define the plugin with a renderer per content type and a default:

   ```js
   import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
   import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";

   /** The hit's title as a heading, inside the hit's link when its URL is safe. */
   function card(hit, { document, link }) {
     const title = hit.data?.title;
     if (typeof title !== "string" || title === "") return null;
     const heading = document.createElement("h3");
     const anchor = link();
     if (anchor) {
       anchor.textContent = title;
       heading.append(anchor);
     } else {
       heading.textContent = title;
     }
     return heading;
   }

   /** A product: the card, then its price. */
   function product(hit, context) {
     const heading = card(hit, context);
     if (!heading) return null;
     const price = context.document.createElement("p");
     price.textContent = typeof hit.data.price === "string" ? hit.data.price : "";
     const content = context.document.createDocumentFragment();
     content.append(heading, price);
     return content;
   }

   definePlugin("site-hits", createHitsPlugin({
     renderers: { "Acme.ProductPage": product },
     render: card,
     empty: () => "Nothing matched. Try fewer words.",
     listClass: "site-hits",
   }));
   ```

3. Open the page with `?q=gouge`. The container holds one list:

   ```html
   <ol class="site-hits" role="list" data-lucene-suite-results data-lucene-suite-events="/lucenesuite/events"
       data-lucene-suite-search="8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b" data-lucene-suite-sequence="2" data-lucene-suite-query="gouge">
     <li>
       <h3><a href="/shop/spindle-gouge?sr=8b7e1f6c2a3d4e5f9a1b0c2d3e4f5a6b.2.1" data-lucene-suite-item="1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b"
              data-lucene-suite-position="1" data-lucene-suite-title="Spindle gouge">Spindle gouge</a></h3>
       <p>$42.00</p>
     </li>
     <li>
       <h3><a href="/journal/sharpening?sr=8b7e1f6c2a3d4e5f9a1b0c2d3e4f5a6b.2.2#angles" …>Sharpening a gouge</a></h3>
     </li>
   </ol>
   ```

   Click a result: the browser's network tab shows one `POST` to the events endpoint (`/lucenesuite/events` by default) before the page opens.

The module is `~/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js`. It imports the click script `lucene-suite-results.js` itself, so the page needs no other script tag for clicks.

### Options

`createHitsPlugin(options)` returns a plugin object for `definePlugin`. Every option is optional:

| Option | Default | Meaning |
|---|---|---|
| `renderers` | `{}` | Renderers by the hit's `type`, the content type code name ([Response](search-endpoint#response)), such as `{ "Acme.ProductPage": product }`. |
| `render` | none | The renderer for hits whose `type` has no entry in `renderers`, a `null` type included. Without it, those hits are skipped. |
| `empty` | none | `(view, document) => string \| Node \| null`: the content shown when the status is `ok` and no hit rendered (no hits, or every renderer returned `null` or threw). Without it, or when it returns `null`, the container is emptied. |
| `listClass` | none | The `class` of the `ol`. |

Two containers on one page can use two plugins made by two `createHitsPlugin` calls, each with its own renderers.

### Renderers

A renderer is `renderer(hit, context)`. `hit` is one entry of the response's `hits`, unchanged. The renderer returns the content of the hit's `li`: an element, a text node or a `DocumentFragment`. It returns `null` to skip the hit. `context` holds:

| Member | What it is |
|---|---|
| `link(url?)` | A new `a` element for the hit, made by [`hitLink`](#hitlink), with no content: append the title or card to it. `url` defaults to `hit.data.url`. Returns `null` when the URL is not safe, so the renderer shows the hit unlinked. |
| `document` | The document of the container, for `createElement`, `createTextNode` and `createDocumentFragment`. |
| `response` | The endpoint's whole response ([Response](search-endpoint#response)). |
| `store` | The root's [store](#the-store). |

- Each rendered hit gets one `li`, without a class, in the order of the response.
- A renderer that throws is logged with `console.error` ("Lucene Suite hits: a renderer failed; its hit is skipped.") and its hit is skipped; the others render. Positions are the server's, so a click on the hit after it still records the right position.
- `hit.data` is projector output that can hold text visitors or editors entered. Write it with `textContent`, `append` of strings, or `setAttribute`, never with `innerHTML` or `insertAdjacentHTML`. The plugin itself never parses HTML.

### hitLink

`hitLink(hit, document, url = hit.data.url)`, exported by `lucene-suite-hits.js`, returns a new `a` element without content, or `null` when the URL is missing or not safe. Use it in a hits plugin of your own; `context.link` calls it for you.

- **Safe URLs** are site paths that start with one `/` (not `//host`) and `http://` or `https://` URLs. Anything else, `javascript:` included, returns `null`.
- **A tracked hit** has a string `sr`, an `itemGuid` that is a GUID and a `position` that is a whole number from 1. Its link gets `sr` in the query string: an `sr` already in the URL is replaced, a `#fragment` stays last, and a relative URL stays relative (`/journal/sharpening#angles` becomes `/journal/sharpening?sr=…#angles`). It also gets `data-lucene-suite-item` (the `itemGuid`), `data-lucene-suite-position` (the `position`) and, when `hit.data.title` is a non-empty string, `data-lucene-suite-title` with that title.
- **Any other hit**, such as every hit of an endpoint with `Track` off, gets a plain link: `href` only, no click attribute.

### Statuses of the hit list

| Status | The container |
|---|---|
| `ok` | The list of rendered hits, or the `empty` content when none rendered. |
| `loading` | Unchanged: the previous list stays while the root has `aria-busy="true"`. |
| `notSearched`, `invalid`, `unavailable` | Emptied. Showing a status message is another plugin's job, as `site-status` in [Attach a search](#attach-a-search). |

### What a click records

The list is marked for the click script only when the response has a non-empty string `searchId` and a whole-number `sequence`, that is, when the endpoint recorded the search. It then gets:

| Attribute on the `ol` | Value |
|---|---|
| `data-lucene-suite-results` | none (marks the list) |
| `data-lucene-suite-events` | The root's `data-lucene-suite-events`; left out when the root has none, and then no click is sent |
| `data-lucene-suite-search` | The response's `searchId` |
| `data-lucene-suite-sequence` | The response's `sequence` |
| `data-lucene-suite-query` | The response's `query`; left out when empty |

An untracked response gives a list with no `data-lucene-suite-*` attribute.

A click or middle-click on a tracked link inside a marked list sends one click beacon with the list's search ID, sequence and query and the link's item and position ([Analytics client contract](analytics-client-contract)). The click's title, used for the contact's *Search result clicked* activity, is the link's `data-lucene-suite-title`, else its text. `hitLink` sets the attribute from `hit.data.title`, so a price or category the renderer puts inside the link never becomes part of the title.

A page can load `lucene-suite-results.js` twice, for example from the shipped results view (`<script>` with `asp-append-version`) and from this module's import. Only the first copy listens, so a click still sends one beacon.

### Hits in the example store

`/search/js` renders its hits with this plugin, and `/wishlist` renders saved products with it on an untracked root: [Example store › The JavaScript interface](example-store#the-javascript-interface), [Wishlist and conversions](example-store-scenarios#wishlist-and-conversions).

## Hooks

`store.on(hook, callback)` adds a hook:

| Hook | Argument | Fires |
|---|---|---|
| `stateChange` | The new state | When the search changes: `refine`, `clear`, `setPage`, `followDidYouMean`, a form submit, Back or Forward. Not for the load search. |
| `beforeSearch` | The state about to be sent | Before every request, the load search included. |
| `afterSearch` | The view (`{ status, response, state }`) | After every answer has rendered. Not for a request that a newer one replaced. |

For one change they fire in the order `stateChange`, `beforeSearch`, `afterSearch`. A hook that throws is logged with `console.error`; the request and the other hooks go on.

## URL and history

The root reads and writes only its own keys in the page URL: `q`, `page` (left out on page 1) and the names in `data-lucene-suite-filters`, a repeated key giving several values. Everything else in the URL, such as `utm_source`, stays as it was and is never sent to the endpoint. `sid`, `seq`, `submit` and `dym` go to the endpoint only; they are never written to the page URL, and a root that finds them there on load uses them only as described in [A search handed over in the URL](#a-search-handed-over-in-the-url). `lang` goes to the endpoint only too ([The page's language](#the-pages-language)).

### The page's language

Every endpoint request of a root carries `lang`: the `lang` attribute of the root or its nearest ancestor that has one, else the document's (`<html lang>`), in its canonical form (`DE-de` is sent as `de-DE`). Without either, or when the value is no valid language tag (`de_DE`), the request has no `lang`. The value is read again for each request. On an index with several languages, the endpoint shows only the documents of that language ([Localization › Indexes with several languages](localization#indexes-with-several-languages)); on other indexes it ignores `lang`. The root never writes `lang` to the page URL or the history.

The suggestion requests of the [search box suggestions](suggestions-ui#suggestions-js-api) and of the autocomplete's [`suggestionsSource`](autocomplete#suggestionssource) carry the same value, read the same way from their form, so the [suggest endpoint](endpoints#language-of-the-suggestions) offers what visitors searched in the page's language.

- Each change adds one history entry with `history.pushState`.
- Back and Forward search the state in the URL without adding an entry. A Back or Forward that leaves the search keys as they are, such as a `#section` link, sends nothing. An entry that showed a recorded search sends that search's step again instead of a new one ([Back, reload and switching interface](#back-reload-and-switching-interface)).
- One root per page syncs the history. A second root without `data-lucene-suite-history="none"` or `"ignore"` logs a `console.error` and runs without history, so two roots never overwrite each other's keys. Mark every root but one with `none` or `ignore`, or make it a section with `data-lucene-suite-follow` ([Several sections on one page](#several-sections-on-one-page)).
- A root with `data-lucene-suite-history="none"` reads its state from the URL on load, then keeps it in memory; Back and Forward do not change it.
- A root with `data-lucene-suite-history="ignore"` never reads the URL: it starts with no text, page 1 and no filter values, even on `/wishlist?sku=HW-LA-302`, so it shows only what your code sets. It never writes the URL, and Back and Forward never change it.

### Links that carry the search

Links outside the root that should keep the visitor's search, such as an interface switcher or a "see all results" link, take `data-lucene-suite-carry` with the keys to carry: `q`, `page` or declared filter names, separated by spaces.

```html
<a href="/search/mvc?q=gouge" data-lucene-suite-carry="q page">Server-rendered search</a>
```

After each change of the root that syncs the history, every such link to a page of the same origin gets the new values of its keys. The link keeps its own path and its other query keys; a key the state has no value for is removed. When the answer arrives and was recorded, these links also get its `sid` and `seq`, so the target page continues the search ([Back, reload and switching interface](#back-reload-and-switching-interface)); an untracked answer removes them, and the root never adds `submit`. With `q=lathe` on page 2, the link above becomes `/search/mvc?q=lathe&page=2&sid=…&seq=2`. Links to another origin are never changed, so the visitor's search text does not leave your site. Roots marked `data-lucene-suite-history="none"` or `"ignore"` leave the links alone.

### Back, reload and switching interface

A visitor who goes Back to a results page, reloads it or switches interface with a carry link is still on the same search. The root that syncs the history therefore sends the step the page showed again, rather than starting a new search, and Search reports count it once: the reports keep one row per search ID and sequence, the first one received.

- **The history entry keeps its step.** After a recorded answer (one with `searchId` and `sequence`), the root stores them in the current entry's `history.state` under the key `XperienceCommunity.LuceneSuite.step`, with `history.replaceState`; the URL does not change. Other keys of `history.state` stay. An answer that a newer change replaced, or whose state the address bar no longer shows, stores nothing. When your code sets `history.state` to something other than a plain object, such as a string or an array, the root leaves it alone and stores nothing.
- **An entry shown again sends its step.** When a `data-lucene-suite-initial="none"` root loads on an entry that holds a step (Back or Forward from another page, a reload, a restored tab), or Back or Forward inside the page reaches one, the request sends that `sid` and `seq` without `submit` and without `dym`. The step was recorded with its submit the first time, so the endpoint logs no second On-site search activity. A root with server-rendered results ignores the stored step on load: the server recorded the page request itself.
- **A carry link continues the search.** The target page receives `sid` and `seq` as a [handover](#a-search-handed-over-in-the-url) without `submit`, and sends that step again in the same way.
- **The next change never reuses a sequence.** The tab may already have sent later steps of the search than the one shown. The root keeps the highest sequence it has sent or received for each search ID in `sessionStorage`, under `XperienceCommunity.LuceneSuite.marks`, for the 20 most recent search IDs, and the next change continues after it. When `sessionStorage` cannot be used or holds nothing for that search, the next change starts a new search.

Nested roots are not supported: a root's plugins and form are looked up in all of its descendants, an inner root's included.

### A search handed over in the URL

A search box on another page of the site, such as an [autocomplete](autocomplete) in the header, submits to the search page with its search ID and step in the URL: `/search/js?q=gouge&sid=8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b&seq=3&submit=1`. A `data-lucene-suite-initial="none"` root continues that search instead of starting a new one, so the box's steps and the page's search count as one search in Search reports.

The root accepts the handover only when all of these hold:

- the page was opened from a page of the same origin: `document.referrer` is a URL whose origin is the page's own (a form submit on the site);
- `sid` is a GUID other than the empty GUID (`00000000-0000-0000-0000-000000000000`), with or without hyphens;
- `seq` is a whole number from 1 to 2147483647;
- the URL holds text or a filter value, so the root searches on load ([What is recorded](#what-is-recorded)).

Then the load search sends exactly the URL's `sid` and `seq`, with `submit=1` only when the URL holds `submit=1` (a search box adds it; a [carry link](#links-that-carry-the-search) does not). The next change continues the search after the highest sequence the tab has used for it ([Back, reload and switching interface](#back-reload-and-switching-interface)). Otherwise the load search starts a new search, as if the keys were not there. A link from an email, another site, a bookmark or a typed address has no same-origin referrer, so a shared URL never adds steps to someone else's search. A site that sends `Referrer-Policy: no-referrer` gives no referrer at all, so on such a site every handover starts a new search.

**Did you mean from another page.** A `dym` in the URL, such as from the autocomplete's [Did you mean link](autocomplete#typeaheadsource), is sent with the load search when the page was opened from the same origin and `dym` is a GUID other than the empty GUID. The endpoint then credits the correction to the search that offered it ([Did you mean](suggestions#how-a-click-is-measured)). A `dym` from another origin is not sent.

**The address bar.** A `data-lucene-suite-initial="none"` root that syncs the history removes `sid`, `seq`, `submit` and `dym` from the address bar on load with `history.replaceState`, whether it accepted them or not; the other keys, such as `q` and `utm_source`, stay, and no history entry is added. With the URL above the address bar shows `/search/js?q=gouge`, so a copied link starts a new search; a reload sends the step the history entry keeps ([Back, reload and switching interface](#back-reload-and-switching-interface)). A root marked `data-lucene-suite-history="none"` leaves the address bar as it is, and a root marked `"ignore"` never reads the keys.

## What is recorded

The store records searches with the Suite's search tracker (`createSearchTracker` in `lucene-suite.js`), so the [analytics client contract](analytics-client-contract) decides when a search ID starts. Each request carries `sid` and `seq` from it, and the endpoint records it by the rules in [Search endpoint › Tracking](search-endpoint#tracking).

| What the visitor does | Request | Recorded as |
|---|---|---|
| Opens a `data-lucene-suite-initial="none"` page with text in the URL | `submit=1` | A new search, submitted. |
| Opens such a page with only filter values in the URL | no `submit` | A new search. |
| Opens such a page with neither | none | Nothing. |
| Opens such a page from a search box on the same site, with `sid`, `seq` and `submit=1` in the URL | The URL's `sid` and `seq`, `submit=1` | The box's search, continued: the page's search is its submit ([A search handed over in the URL](#a-search-handed-over-in-the-url)). |
| Opens such a page from a carry link on the same site, with `sid` and `seq` in the URL | The URL's `sid` and `seq`, no `submit` | The same step again, counted once ([Back, reload and switching interface](#back-reload-and-switching-interface)). |
| Goes Back or Forward to, or reloads, a page whose history entry showed a recorded search | The entry's `sid` and `seq`, no `submit` | The same step again, counted once. |
| Opens such a page from a Did you mean link on the same site, with `dym` in the URL | `submit=1` when there is text, and `dym` | A search that credits the Did you mean of the search that offered it. |
| Opens a page with server-rendered results (no `data-lucene-suite-initial="none"`) | none | Nothing more: the server already recorded it. The first change continues the server's search: `data-lucene-suite-search-id` at `data-lucene-suite-sequence` + 1. |
| Submits the search form | The text alone, on page 1, without filters; `submit=1` when the text is not empty | A submit. Submitting again after a submit starts a new search ID, even with the same text. |
| Refines, clears, pages, or goes Back or Forward to an entry that holds no step | no `submit` | The next step of the same search. Back or Forward to an entry with other text after a submitted search starts a new search ID, not submitted. |
| Follows Did you mean | The suggested text, `submit=1` and `dym` | A submit that credits the Did you mean of the search that offered it. |

For a root with server-rendered results, the store creates the tracker as `createSearchTracker(settings, { searchId, sequence, query })` from the root's attributes and the URL's text. Your own front end can pass the same optional seed to continue a search the server recorded: the next request with the same text continues it at `sequence` + 1. Without a seed the first request starts a new search.

The analytics settings are requested when the root starts, so the first search waits at most for that request. `loadSettings` in `lucene-suite.js` keeps one pending or successful request per settings URL for the page, so every root and [autocomplete box](autocomplete) on a page with the same events URL shares one `GET {events}/settings`. A failed request is not kept: the next caller requests again. Copies of `lucene-suite.js` loaded from different URLs, such as one with a version suffix, share it too. If they cannot be loaded, the request is tried again before each search. Until it succeeds, requests carry no `sid` and `seq` and the store logs one `console.warn`. The endpoint then records each such request as a search of its own, submitted when it has text.

A root without `data-lucene-suite-events` is untracked by intent: its requests carry no `sid` and `seq`, and it logs nothing while the endpoint records nothing (`Track` off, [Search endpoint › Endpoint options](search-endpoint#endpoint-options)). When a response carries a `searchId`, the endpoint records searches that this root cannot continue, so each request counts as a search of its own; the store then logs one `console.warn` for the root. Add `data-lucene-suite-events` to the root, or turn `Track` off on the endpoint.

Result clicks are recorded by the Suite's `lucene-suite-results.js`. The [hits plugin](#render-hits) sets everything it needs ([What a click records](#what-a-click-records)). A hits plugin of your own does it in three steps:

1. Load the script on the page:

   ```cshtml
   <script type="module" src="~/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-results.js" asp-append-version="true"></script>
   ```

2. Mark the list with `data-lucene-suite-results`, and set `data-lucene-suite-events` to the root's `data-lucene-suite-events`, `data-lucene-suite-search` to the response's `searchId` and `data-lucene-suite-sequence` to its `sequence` ([Server components › Attributes to keep](components#attributes-to-keep)). For the query text of the contact's click activity, set `data-lucene-suite-query` to the response's `query` when it is not empty; the events endpoint scrubs it on receipt ([Click text](analytics-client-contract#click-text-contract-v2)).
3. Build each hit's link with [`hitLink(hit, document)`](#hitlink). It adds `sr` to the URL (for [conversions](analytics-from-code#conversions-on-a-later-page)) and sets `data-lucene-suite-item`, `data-lucene-suite-position` and `data-lucene-suite-title` on tracked hits.

A click on such a link then sends a click beacon to the events endpoint. Importing `hitLink` from `lucene-suite-hits.js` also loads the click script, so step 1 is then not needed.

## Several sections on one page

One visitor search can fill several result sections, each from its own endpoint: products from one index and journal articles from another, or two definitions on the same index. The main section is an ordinary root: it owns the page URL and records the search. Every other section is a root marked `data-lucene-suite-follow`: it searches the main section's text, keeps its own paging and filters, and is never recorded.

1. Map an endpoint for each section ([Search endpoint › Map an endpoint](search-endpoint#map-an-endpoint)), for example `/api/store` for the main section and `/api/journal` for a journal section with the filter `year`. A section's endpoint can track searches or not: a section's requests are never recorded either way ([What a section records](#what-a-section-records)).
2. In the Razor view, add the main root as in [Attach a search](#attach-a-search), then one root per section with `data-lucene-suite-follow`. Put the search form in the main root:

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Search
   @inject SuiteSearchPages SearchPages

   <div data-lucene-suite-endpoint="@(Context.Request.PathBase + "/api/store")"
        data-lucene-suite-filters="brand price"
        data-lucene-suite-events="@SearchPages.EventsUrl(Context)"
        data-lucene-suite-initial="none">
       <form method="get" role="search">
           <input type="search" name="q" maxlength="256" aria-label="Search" data-lucene-suite-plugin="site-query" />
           <button type="submit">Search</button>
       </form>
       <p data-lucene-suite-plugin="site-status"></p>
       <div data-lucene-suite-plugin="site-hits"></div>
   </div>
   <section aria-label="From the journal"
            data-lucene-suite-endpoint="@(Context.Request.PathBase + "/api/journal")"
            data-lucene-suite-filters="year"
            data-lucene-suite-follow="q">
       <p data-lucene-suite-plugin="site-status"></p>
       <div data-lucene-suite-plugin="site-hits"></div>
   </section>
   <script type="module" src="~/js/site-search.js" asp-append-version="true"></script>
   ```

   A plugin defined once binds in every root, so the plugins of [Attach a search](#attach-a-search) and [Render hits](#render-hits) render both sections. Define another plugin when a section needs other markup, such as a hit list with other renderers.
3. Open the page with `?q=lathe`. The network tab shows two requests:
   - `/api/store?q=lathe&sid=…&seq=1&submit=1`, the visitor's search;
   - `/api/journal?q=lathe` with the request header `Lucene-Suite-Record: off`, and no `sid`, `seq` or `submit`.

   Check a brand: only `/api/store` is requested again, because the section follows only `q`. Submit `chisel`: both sections search `chisel`. Go to page 2 of the journal: only `/api/journal?q=chisel&page=2` is requested, and the address bar still shows `?q=chisel`.

### How a section follows the main search

The main section is the root that syncs the page's history: the root without `data-lucene-suite-history="none"` or `"ignore"` ([URL and history](#url-and-history)).

- **Followed keys.** `data-lucene-suite-follow` lists the keys to follow, separated by spaces: `q`, and filter names that both roots declare in `data-lucene-suite-filters`. Any other key logs one `console.error` naming it (*Lucene Suite search: "colour" cannot be followed: it is not q or a filter declared by both roots.*) and is ignored; the other keys still follow.
- **On load.** The section takes the main section's values of the followed keys, on page 1. It searches when it then has text or a filter value, and otherwise renders `notSearched`. It always behaves as `data-lucene-suite-initial="none"`, with or without the attribute: the script renders it and the server renders nothing in it.
- **After each change of the main section.** A refine, a clear, a page, a Did you mean, a form submit, Back or Forward: the section takes the new values of its followed keys, goes to page 1 and searches. When the followed values did not change, as when the main section only changes its page, the section sends nothing and keeps its own page.
- **Its own paging and filters.** `refine`, `clear` and `setPage` on the section's store search the section only. A filter the section does not follow keeps its value when the main section changes.
- **The page URL.** The section never reads or writes the page URL after load, adds no history entry and never updates [links that carry the search](#links-that-carry-the-search). Back and Forward reach it only through the main section.
- **Document order.** A section placed before the main section in the document behaves the same as one placed after it.
- **No main section.** When no root on the page syncs the history, the section logs one `console.error` (*Lucene Suite search: this root follows the page's search, but no root syncs the page's history; it reads the page URL once.*) and reads its state from the page URL once, like a root with `data-lucene-suite-history="none"`. It searches that state on load when it has text or a filter value.

### What a section records

Only the main section is recorded. A section has no search tracker, so its requests never carry `sid`, `seq`, `submit` or `dym`, even after the visitor submits or follows a Did you mean, and it ignores `data-lucene-suite-events`. When its endpoint is on the page's own origin, each request also carries the header `Lucene-Suite-Record: off`, and the endpoint records nothing for it even when it tracks searches ([Search endpoint › Tracking](search-endpoint#tracking)). Its responses therefore carry no `searchId`, `sequence` or `sr`, its Did you mean carries no `dym`, and the [hits plugin](#render-hits) renders its links without `sr` or click attributes.

| What the visitor does | Recorded |
|---|---|
| Searches, refines or pages in the main section | One search under the main endpoint's name, by the rules in [What is recorded](#what-is-recorded) |
| Pages or filters a section | Nothing |
| Clicks a result in a section | Nothing: no click beacon, and no `sr` for a later conversion |

Searches and clicks in a section are not in [Search reports](search-reports), so they count in no click-through rate, top clicked item or search activity. Make the section whose searches and clicks you want to measure the main section, for example the products on a shop's search page.

A section's endpoint on another origin gets no `Lucene-Suite-Record` header: a custom header would make the browser send a CORS preflight that the other host may refuse. Such a request is cross-site, and the endpoint does not record cross-site requests ([Search endpoint › Tracking](search-endpoint#tracking)).

### Request volume

Each change of the main section's text sends one request per root, and every search endpoint of the site takes them from the same per-IP budget, `SearchesPerMinute` ([Search endpoint › Rate limit](search-endpoint#rate-limit)). A main section with two sections takes 3 permits for each new text, so the default of 120 allows a burst of 40 searches, then 40 a minute. Raise `SearchesPerMinute` in `AddLuceneSuiteWidgets` ([Configuration › Widgets](configuration#widgets-suitewidgetsoptions)) by the number of roots on your busiest page.

## Waiting after a 429

When a Suite endpoint answers `429`, the page's scripts wait for the answer's `Retry-After` before they call it again, instead of sending one more rejected request for each change.

- **How long.** The answer's `Retry-After` in seconds, at most 60. A missing or invalid value, an HTTP date included, waits 5 seconds.
- **Which endpoints.** The endpoint that answered, and every endpoint of the same origin that shares the budget the answer's `Lucene-Suite-Limit` header names ([Search endpoint › Rate limit](search-endpoint#rate-limit)). A `429` from one search endpoint pauses every root whose endpoint is on the same origin; type-ahead endpoints, which have their own budget, keep working. Without the header only the answering endpoint waits.
- **Roots.** A visitor's change is never dropped. A root whose endpoint is waiting stays `loading`, with the previous results still shown, and sends the change when the wait ends; a root whose request is answered `429` waits out that answer's `Retry-After` and sends it again once. A newer change cancels the wait. Only a second `429` in a row renders `unavailable`.
- **Autocomplete.** A [`typeAheadSource`](autocomplete#typeaheadsource) whose endpoint is waiting fails for that text without a request: its group is listed as empty, the other sources still list, the answer is not cached and no tracking step is taken.
- **Not affected.** Click and conversion beacons, and the suggestions combobox of `lucene-suite-suggest.js`, do not wait.

The wait is kept once per page, under a `Symbol.for` key on `globalThis`, so every copy of `lucene-suite.js` on the page shares it.

**Your own front end.** `lucene-suite.js` exports the same wait:

- `isBackingOff(url, budget)` returns whether requests to `url` must wait; `backoffWait(url, budget)` returns how many milliseconds are left (0 when none). `budget` is the per-IP budget the endpoint takes from: `"searches"` for a search endpoint, `"typeahead"` for a type-ahead endpoint.
- `noteRateLimit(url, answer)` records a `429` answer for `url`, reading its `Retry-After` and `Lucene-Suite-Limit` headers.

`url` can be absolute or relative to the page.

```js
import { isBackingOff, noteRateLimit } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";

/** Searches the store endpoint; null while the Suite's endpoints wait after a 429, or when the search failed. */
async function searchStore(q) {
  const url = `/api/store?q=${encodeURIComponent(q)}`;
  if (isBackingOff(url, "searches")) return null;
  const answer = await fetch(url, { headers: { Accept: "application/json" } });
  if (answer.status === 429) noteRateLimit(url, answer);
  return answer.ok ? answer.json() : null;
}
```

After a `429` with `Retry-After: 2`, `searchStore` returns `null` without a request for 2 seconds, while every root of the page that searches an endpoint of the same origin holds its change and sends it when the 2 seconds have passed.

**Endpoints on another origin.** A browser hides `Retry-After` and `Lucene-Suite-Limit` from a cross-origin page unless the CORS policy exposes them, and the scripts then wait 5 seconds for that endpoint alone. When a page on another origin calls your endpoints, add both headers to the policy you apply with `RequireCors` ([Search endpoint › Authorization, CORS and names](search-endpoint#authorization-cors-and-names)):

```csharp
builder.Services.AddCors(options => options.AddPolicy("partner-site", policy => policy
    .WithOrigins("https://partner.example")
    .WithExposedHeaders("Retry-After", "Lucene-Suite-Limit")));
```

A `429` answer to a page on `https://partner.example` then carries `Access-Control-Expose-Headers: Retry-After,Lucene-Suite-Limit`.

## DOM events

The shipped scripts dispatch two bubbling `CustomEvent`s, so page code can react to a result click or a picked suggestion without changing the components. Listen on the element, an ancestor or `document`:

```js
document.addEventListener("lucene-suite:hit-click", (event) => {
  console.log(`Result ${event.detail.position} opened: ${event.detail.title ?? ""}`);
});
document.addEventListener("lucene-suite:suggestion", (event) => {
  console.log(`Suggestion "${event.detail.text}" from ${event.detail.source}`);
});
```

| Event | Dispatched on | When | `detail` |
|---|---|---|---|
| `lucene-suite:hit-click` | The result link | A click or middle-click on a tracked result link that the click script records (`lucene-suite-results.js`: the server components' hits, the [hits plugin](#render-hits), and autocomplete previews), right after the click beacon is queued ([What a click records](#what-a-click-records)) | The beacon's fields: `{ searchId, sequence, itemGuid, position, query?, title? }`; `query` and `title` are left out when empty |
| `lucene-suite:suggestion` | The search form | A visitor picks an option of the [suggestions box](suggestions-ui#search-box-suggestions) or of an [autocomplete](autocomplete) source, before the form submits or the option's link is followed | `{ text, source }`: the picked text (for an option that holds a link, the link's text with its whitespace collapsed) and `"suggest"` for the suggestions box, else the source's `name` (`suggestions`, `items`, `recent`, or your source's) |

An autocomplete source whose `choose` does not submit, such as clearing the recent searches, dispatches no event. The events cannot be cancelled, and they record nothing. A listener that throws is reported by the browser, and the beacon, the submit or the navigation still happens.

## Helper functions

The module also exports the functions the store uses, for tests and for code that builds the same URLs:

| Export | Returns |
|---|---|
| `filterNames(root)` | The names in the root's `data-lucene-suite-filters`; empty when the attribute is missing. |
| `readState(search, names)` | The state of a query string (with or without `?`): `q` trimmed, `page` (1 when missing or not a whole number above 1), and the values of `names`; empty values are dropped. |
| `searchParams(state, names)` | New `URLSearchParams` with `q` when not empty, `page` above 1, then each named filter's values in the order of `names`. |
| `endpointUrl(endpoint, state, names, tracking?)` | The endpoint request URL. `tracking` is `{ sid, seq, submit, dym, lang, relatedTo }`: `sid` and `seq` are added only together, `submit=1` when `submit` is true, `dym`, `lang` and `relatedTo` when given ([Related items](related-items#search-from-the-endpoint)). |
| `pageUrl(location, state, names)` | The path and query string of `location` (`{ pathname, search }`) with the search keys replaced and `sid`, `seq`, `submit` and `dym` removed. |
| `sameState(a, b, names)` | Whether two states would send the same request. |
| `carriedUrl(href, state, names, keys)` | `href` with the listed keys (`q`, `page`, declared filter names) set to the state's values; its path, other keys and origin stay. |

`startPage(root, win)` starts a server-rendered page's root ([Server-rendered pages](javascript-server-pages)); its optional second argument stands in for `window` (its `location`, with `assign`, and `FormData`).

`start(root, win)` takes an optional second argument that stands in for `window` (its `fetch`, `history`, `location`, `document` and `popstate` event), for tests without a browser.

## Use the types in TypeScript or checked JavaScript

Every Suite module ships with a type file beside it (`lucene-suite-search.js` has `lucene-suite-search.d.ts`). With one path mapping, your editor and the TypeScript compiler read them for the same `/_content/…` imports the browser loads. You then get completion, documentation on hover and an error for a wrong option, in TypeScript and in JavaScript files that start with `// @ts-check`.

The mapping is for types only. The compiled or plain JavaScript keeps the `/_content/…` import, and the browser loads the module from the site. A bundler needs its own setting as well ([Load the script › With a bundler](#load-the-script)).

### Map the import to the package folder

1. Print the folder NuGet unpacks packages into:

   ```powershell
   dotnet nuget locals global-packages --list
   ```

   The answer looks like `global-packages: C:\Users\you\.nuget\packages\`. The type files are below it, in `xperiencecommunity.lucene.suite.widgets/<version>/staticwebassets`. The package name is in lower case there, and `<version>` is the version your project references.

2. For JavaScript, create `jsconfig.json` in the site project's folder. Put your own folder and version in the path, with forward slashes. Write the full path: a path that starts with `~` is an error.

   ```json
   {
     "compilerOptions": {
       "target": "ES2022",
       "module": "ESNext",
       "moduleResolution": "bundler",
       "strict": true,
       "paths": {
         "/_content/XperienceCommunity.Lucene.Suite.Widgets/*": ["C:/Users/you/.nuget/packages/xperiencecommunity.lucene.suite.widgets/0.5.0-preview/staticwebassets/*"]
       }
     },
     "include": ["wwwroot/js"]
   }
   ```

   For TypeScript, put the same `paths` in your `tsconfig.json`. This one compiles the files in `Client` to `wwwroot/js`:

   ```json
   {
     "compilerOptions": {
       "target": "ES2022",
       "module": "ESNext",
       "moduleResolution": "bundler",
       "strict": true,
       "rootDir": "Client",
       "outDir": "wwwroot/js",
       "paths": {
         "/_content/XperienceCommunity.Lucene.Suite.Widgets/*": ["C:/Users/you/.nuget/packages/xperiencecommunity.lucene.suite.widgets/0.5.0-preview/staticwebassets/*"]
       }
     },
     "include": ["Client"]
   }
   ```

3. Import from the served URL, as on the rest of this page. In JavaScript, add `// @ts-check` as the first line:

   ```js
   // @ts-check
   import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

   definePlugin("site-status", {
     render(element, view) {
       element.textContent = view.status === "ok" ? `${view.response.totalHits} results` : "";
     },
   });
   ```

   In TypeScript, import the types by name too, for example in `Client/site-hits.ts`:

   ```ts
   import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
   import { createHitsPlugin, type HitRenderer } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";

   const card: HitRenderer = (hit, { link }) => {
     const anchor = link();
     anchor?.append(hit.data.title);
     return anchor;
   };

   definePlugin("site-hits", createHitsPlugin({ render: card }));
   ```

**What you see when it worked:** hovering over `definePlugin` shows `function definePlugin(name: string, plugin: SearchPlugin): void` and its description. Typing `view.` in `render` offers `filter`, `response`, `state` and `status`.

**What you see when it did not:** `Cannot find module '/_content/…/lucene-suite-search.js' or its corresponding type declarations` (TS2307) on the import. The mapping is missing, or its folder or version does not exist. A JavaScript file without `// @ts-check` shows no error; hovering over `definePlugin` then shows only `import definePlugin`.

### Keep the types in step with the package

The path above holds your user folder and the package version, so it is right on one computer and for one version. After an upgrade the old version's folder can stay on disk: the editor then keeps showing the old types, without an error. Change the version in the path with every upgrade, or let the build copy the types of the referenced version into the project:

1. In the site's project file, add `GeneratePathProperty="true"` to the package reference you already have, and add the target:

   ```xml
   <ItemGroup>
     <PackageReference Include="XperienceCommunity.Lucene.Suite.Widgets" Version="0.5.0-preview" GeneratePathProperty="true" />
   </ItemGroup>

   <Target Name="CopyLuceneSuiteTypes" BeforeTargets="BeforeBuild">
     <ItemGroup>
       <LuceneSuiteTypes Include="$(PkgXperienceCommunity_Lucene_Suite_Widgets)/staticwebassets/*.d.ts" />
     </ItemGroup>
     <Copy SourceFiles="@(LuceneSuiteTypes)" DestinationFolder="$(MSBuildProjectDirectory)/types/lucene-suite" SkipUnchangedFiles="true" />
   </Target>
   ```

   With central package management the reference has no `Version`; the rest is the same.

2. In `jsconfig.json` or `tsconfig.json`, map to the copy. The path is relative to that file:

   ```json
   "paths": {
     "/_content/XperienceCommunity.Lucene.Suite.Widgets/*": ["./types/lucene-suite/*"]
   }
   ```

3. Add `types/lucene-suite/` to `.gitignore`, and run `dotnet build` once.

**What you see when it worked:** `types/lucene-suite` holds seven `.d.ts` files. After a package upgrade, the next `dotnet build` replaces them. On a fresh clone, build before you run the type check.

### What the types do not cover

- **The endpoint's JSON is `any`.** `view.response`, `view.filter`, a hit and the value a [hook](#hooks) receives are not typed, because their content depends on your search. A misspelled `view.response.totalHit` is no error. The fields are listed in [Search endpoint › Response](search-endpoint#response).
- **A plugin's element is an `Element`.** `input.value` is the error `Property 'value' does not exist on type 'Element'`. Name the type first: `/** @type {HTMLInputElement} */ (input).value = view.state.q;` in JavaScript, `(input as HTMLInputElement).value = view.state.q;` in TypeScript.
- **The browser's types are needed.** They are there by default. If your configuration sets `lib`, include `"DOM"`.
- **TypeScript versions.** The configurations on this page were checked with TypeScript 5.9.3 and 6.0.3. The type files import each other with `.ts` extensions; those two versions read that without an extra option, also with `moduleResolution` `nodenext`.

## See it in the example store

`/search/js` runs on this module against the tracked `/api/search` endpoint: [Example store › The JavaScript interface](example-store#the-javascript-interface). `/search/sections` shows products with a journal section that follows their search: [Example store › The sections page](example-store#the-sections-page). The header's search box runs on the autocomplete: [Example store scenarios › Global autocomplete](example-store-scenarios#global-autocomplete).

### Related pages

- [Search endpoint](search-endpoint)
- [Analytics client contract](analytics-client-contract)
- [Widgets](widgets)
- [Public API](public-api)
- [JavaScript on server-rendered pages](javascript-server-pages)
- [Autocomplete](autocomplete)
