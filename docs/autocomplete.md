---
title: Autocomplete
parent: Developers
nav_order: 75
---

# Autocomplete

`lucene-suite-autocomplete.js` turns a search form into a search box that lists several sources while the visitor types: query suggestions, item previews from a [type-ahead endpoint](search-endpoint#type-ahead) and the visitor's recent searches, each as its own group, stacked or in columns. The module owns the combobox (keyboard, ARIA, debounce, aborts, cache), the analytics (type-ahead steps, click beacons, the handover to the search page) and the recent-search storage. Your code lists the sources and renders their items. It works on any page, with or without a [search root](javascript#attach-a-search).

## Add an autocomplete to a search box

1. Map the endpoints the box reads: a type-ahead endpoint ([Search endpoint › Type-ahead](search-endpoint#type-ahead)), for example `/api/autocomplete`; the suggest endpoint with `MapLuceneSuiteSuggestions()`, with the index listed among the suggestion indexes ([Suggestions and Did you mean UI › Search box suggestions](suggestions-ui#search-box-suggestions)); and the events endpoint with `MapLuceneSuiteEvents()` so the box's searches are recorded ([Browser endpoints](endpoints)).
2. In the layout, add the form. It needs an input named `q`, an element with `role="listbox"` and an element with `role="status"`, all inside the form. The `data-site-*` attributes pass the URLs to your module; `data-site-recent` is explained in [Recent searches and consent](#recent-searches-and-consent):

   ```cshtml
   @using XperienceCommunity.Lucene.Suite.Widgets.Search
   @inject SuiteSearchPages SearchPages
   @inject CMS.Helpers.ICurrentCookieLevelProvider CookieLevels

   <form role="search" method="get" action="/search" data-site-autocomplete="@(Context.Request.PathBase + "/api/autocomplete")"
         data-site-suggest="@SearchPages.SuggestUrl(Context)" data-site-index="Store" data-site-events="@SearchPages.EventsUrl(Context)"
         data-site-recent="@(CookieLevels.GetCurrentCookieLevel() >= Kentico.Web.Mvc.CookieLevel.Visitor.Level ? "on" : "off")">
       <label for="site-q">Search</label>
       <input id="site-q" type="search" name="q" maxlength="256" autocomplete="off" />
       <button type="submit">Search</button>
       <div role="listbox" aria-label="Suggestions" hidden></div>
       <div class="visually-hidden" role="status" aria-live="polite" aria-atomic="true"></div>
   </form>
   <script type="module" src="~/js/site-autocomplete.js" asp-append-version="true"></script>
   ```

   `SuggestUrl` and `EventsUrl` return `null` when their endpoint is not mapped, and Razor then leaves the attribute out. Without JavaScript the form still submits to `/search`.
3. Write `wwwroot/js/site-autocomplete.js`:

   ```js
   import { clearRecentSearches, createAutocomplete, recentSearchesSource, suggestionsSource, typeAheadSource } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js";

   /** A hit as its title inside the hit's link; plain text when the URL is not safe. */
   function preview(hit, { document, link }) {
     const title = hit.data?.title;
     if (typeof title !== "string" || title === "") return null;
     const content = link() ?? document.createElement("span");
     content.append(title);
     return content;
   }

   for (const form of document.querySelectorAll("form[data-site-autocomplete]")) {
     const { siteAutocomplete, siteSuggest, siteIndex, siteEvents, siteRecent } = form.dataset;
     // The server renders data-site-recent="on" only when the visitor's consent allows recent searches.
     const recentAllowed = siteRecent === "on";
     if (!recentAllowed) clearRecentSearches();

     createAutocomplete(form, {
       sources: [
         ...(recentAllowed ? [recentSearchesSource({ clearLabel: "Clear recent searches" })] : []),
         ...(siteSuggest ? [suggestionsSource({ url: siteSuggest, index: siteIndex, label: "Searches" })] : []),
         typeAheadSource({
           endpoint: siteAutocomplete,
           label: "Pages",
           groups: [{ name: "products", label: "Products", types: ["Acme.ProductPage"] }],
           render: preview,
         }),
       ],
       columns: [["recent", "suggestions"], ["items"]],
       events: siteEvents,
     });
   }
   ```

4. Open a page with the box, search for `gouge` once, then focus the empty box: the list shows **Recent searches** with `gouge` and **Clear recent searches**. Type `gou`: the left column lists **Recent searches** and **Searches** (suggestions starting with `gou`), the right column **Products** (hits of type `Acme.ProductPage`) and **Pages** (every other hit). Move to a product with Down and press Enter: one `POST /lucenesuite/events` appears in the network tab and the product page opens with `sr=…` in its URL. Press Enter in the box instead: `/search` opens with `q`, `sid`, `seq` and `submit=1` in its URL.

Write item content with `textContent`, `append` of strings or `setAttribute`, never `innerHTML`: suggestions, titles and recent searches are visitor or editor input. The module itself builds everything with DOM APIs and has no inline script, so a strict Content-Security-Policy works.

## createAutocomplete

`createAutocomplete(form, options)` returns `{ close(), destroy() }`. `close()` hides the list and cancels pending requests; `destroy()` also removes the box's listeners, the hidden tracking fields it added and the list's content.

| Option | Default | Meaning |
|---|---|---|
| `sources` | required | The [sources](#sources), in display order. |
| `columns` | none | Group names per column ([Columns](#columns)). Without it the groups stack. |
| `delayMs` | `150` | Milliseconds of quiet after the last keystroke before the sources are asked. |
| `minLength` | `2` | The shortest text, in characters after trimming, that a source is asked for, unless the source sets its own `minLength`. |
| `events` | none | The Suite's events URL, from `SuiteSearchPages.EventsUrl(Context)`. The settings are read from `{events}/settings`. Without it nothing is tracked ([What the box records](#what-the-box-records)). |
| `translations` | none | The box's visitor text by language, ahead of the form's `data-lucene-suite-strings` and the shipped English ([Localization › Strings in JavaScript](localization#strings-in-javascript)). |

`createAutocomplete` throws `Error`:

- when the form has no input named `q`, no `[role="listbox"]` or no `[role="status"]` element: *Lucene Suite autocomplete: the form needs an input named "q", a [role="listbox"] and a [role="status"] element.*
- when two sources, or a source and a group, use the same name ([Columns](#columns)): *Lucene Suite autocomplete: the group name "{name}" is used twice; give each source and group its own name.*

**How the sources are asked.** After each change of the text and `delayMs`, the box trims the text and collapses its whitespace, then asks every source whose minimum length the text meets, all at once. It lists the answers when all sources have answered. A change before then aborts the earlier requests (their `signal`), and their answers are never listed. A text over 100 characters, or one that no source is asked for, closes the list. Text being composed with an input method waits until the composition ends.

- **Focus.** Focusing the empty box asks at once the sources listed from 0 characters, such as recent searches. Focusing a box that holds text asks nothing, so focus records nothing.
- **Cache.** The answers are kept per text, case-insensitively, for the last 50 texts; going back to a kept text lists it without a request. An answer in which a source failed is listed but not kept. Every submit of the form, and every [refresh](#write-your-own-source), empties the cache.
- **Fail-soft.** A source whose `fetch` throws, rejects or returns something other than an array is listed as empty and logged with `console.warn`; the other groups still render. A `render` that throws is logged with `console.error` and its item is skipped.
- **Rate limit.** After a `429` from a type-ahead endpoint, `typeAheadSource` fails without a request until the answer's `Retry-After` has passed, so its group is listed as empty and the other sources still list ([Waiting after a 429](javascript#waiting-after-a-429)).
- **Blur.** Leaving the box closes the list and cancels pending requests.

## Keyboard and screen readers

The box follows the WAI-ARIA 1.2 combobox pattern. The module sets on the input `role="combobox"`, `aria-autocomplete="list"`, `aria-expanded` and `aria-controls` with the listbox's `id`. A listbox without an `id` gets `{input id}-listbox`, or `lucene-suite-autocomplete-{n}-listbox` when the input has no `id` either. Each option gets the `id` `{listbox id}-{n}`, counted from 0 across all groups, and `aria-selected`.

| Key | While the list is open | While it is closed |
|---|---|---|
| Down, Up | Moves to the next or previous option, through every group and column in document order, and wraps | Opens the last list, if there was one, on its first (Down) or last (Up) option |
| Home, End | Moves to the first or last option | Moves the caret |
| Enter | Chooses the active option ([Choosing an option](#choosing-an-option)); without one, closes the list and the form submits as typed | The form submits as typed |
| Escape | Closes the list | Clears the text |
| Tab | Closes the list; focus moves on | Focus moves on |
| Left, Right | Move the caret | Move the caret |

The active option has `aria-selected="true"`, the input's `aria-activedescendant` names it, and it is scrolled into view. The `role="status"` element announces the string `Suggestions.Available` ("1 suggestion available", "{n} suggestions available" in English) once all sources have answered, counting every option (the clear option included); it is emptied when nothing is listed. Pressing an option with the mouse or a finger keeps the focus in the input.

## Choosing an option

- **An option that holds a link** (`a[href]`), such as a type-ahead preview or Did you mean, is chosen by clicking the link: Enter closes the list and clicks it, and a mouse click on it is the link's own click. Either way the browser follows the link and the click script records it once ([What the box records](#what-the-box-records)). Ctrl-click and middle-click open it in a new tab as on any link.
- **Any other option** goes to its source's `choose`. Suggestions and recent searches put their text in the box and submit the form.

## Sources

All three return a source object for `sources`. Every option is optional unless marked required. Any member of the [source contract](#write-your-own-source) passed in the options, such as `name`, `label` or `minLength`, replaces the source's own.

### suggestionsSource

`suggestionsSource({ url, index, max, ...source })` lists query suggestions from the Suite's suggest endpoint ([Query suggestions](suggestions)). Choosing one submits it.

| Option | Default | Meaning |
|---|---|---|
| `url` | required | The suggest endpoint, from `SuiteSearchPages.SuggestUrl(Context)`. |
| `index` | required | The index to suggest from; it must be one of the suggestion indexes. |
| `max` | `4` | The most suggestions listed. |
| `name` | `"suggestions"` | The source's name, for `columns`. |
| `label` | the string `Autocomplete.Suggestions` ("Suggested searches") | The group's accessible name and heading. |
| `render` | the text | `(text, context) => Node \| string \| null`: the option's content. |

Its requests (`{url}?index={index}&q={text}&lang={tag}`) never carry `sid` or `seq`: showing suggestions records nothing. They carry the box's page language as `lang`, as `typeAheadSource` requests do, and none when the page has no language ([The page's language](javascript#the-pages-language)). A failed request lists the group as empty.

### typeAheadSource

`typeAheadSource({ endpoint, renderers, render, max, groups, ...source })` lists hits from a type-ahead endpoint as previews. Each request carries the box's page language as `lang`: the `lang` of the form or its nearest ancestor that has one, else the document's ([The page's language](javascript#the-pages-language)).

| Option | Default | Meaning |
|---|---|---|
| `endpoint` | required | The type-ahead endpoint URL, with the application's path base. |
| `renderers` | `{}` | Renderers by the hit's `type`, the content type code name, such as `{ "Acme.ProductPage": product }`. |
| `render` | none | The renderer for hits whose `type` has no entry in `renderers`. Without it those hits are skipped. |
| `max` | all | The most hits listed, of the endpoint's page (`PageSize`). |
| `groups` | `[]` | `{ name, label, types }` entries: hits whose `type` is in `types` are listed in a group of their own, with that `label`. Hits of other types go to the source's own group, listed after them. Positions stay the server's. |
| `name` | `"items"` | The source's name, for `columns`. |
| `label` | the string `Autocomplete.Results` ("Results") | The own group's accessible name and heading. |

A renderer is `renderer(hit, context)` and returns the option's content, or `null` to skip the hit. `context` holds the [render context](#write-your-own-source) and:

| Member | What it is |
|---|---|
| `link(url?)` | A new `a` element for the hit, made by [`hitLink`](javascript#hitlink), with no content: `sr` in its URL and the click attributes for a tracked hit. `url` defaults to `hit.data.url`. Returns `null` when the URL is not safe. |
| `response` | The endpoint's whole response ([Response](search-endpoint#response)). |

Each request is `{endpoint}?q={text}`, plus `sid` and `seq` when the box is tracked, with `Accept: application/json`. A response with status `notSearched` lists nothing; a non-2xx answer, or any status other than `ok`, lists the group as empty.

When a response is tracked (a non-empty `searchId` and a whole-number `sequence`), every group of the source that renders a hit is marked for the click script like a [hit list](javascript#what-a-click-records): `data-lucene-suite-results`, `data-lucene-suite-events` (the box's `events`), `data-lucene-suite-search`, `data-lucene-suite-sequence` and `data-lucene-suite-query` (when not empty). The module loads the click script `lucene-suite-results.js` itself.

**Did you mean.** When the response has no hits but a `didYouMean`, the source lists one option instead, in a group named `{name}.did-you-mean` (`items.did-you-mean` by default): a link with the class `lucene-suite-autocomplete__did-you-mean` and the string `DidYouMean` ("Did you mean {text}?"), the suggested text in a `mark`. The group has no visible heading; its accessible name is the string `Autocomplete.DidYouMeanLabel`. Its `href` is the form's `action` with its query string replaced by `q={text}` and, when `didYouMean.query` holds a GUID `dym`, that `dym`. The search page credits it when it is on the same site ([A search handed over in the URL](javascript#a-search-handed-over-in-the-url)).

### recentSearchesSource

`recentSearchesSource({ key, max, clearLabel, render, ...source })` lists the visitor's own submitted searches, newest first. It is listed from 0 characters, so focusing the empty box shows it, and once the visitor types it lists only the searches that start with the text, ignoring case. Choosing one submits it.

| Option | Default | Meaning |
|---|---|---|
| `key` | `"lucene-suite.recent"` | The `localStorage` key. |
| `max` | `5` | The most searches kept and listed. |
| `clearLabel` | none | The text of a last option that clears the list. Without it there is no clear option. |
| `render` | the text | `(text, context) => Node \| string \| null`: a search's content. The clear option always shows `clearLabel`. |
| `name` | `"recent"` | The source's name, for `columns`. |
| `label` | the string `Autocomplete.Recent` ("Recent searches") | The group's accessible name and heading. |
| `minLength` | `0` | The shortest text the list is shown for. |

**What is stored.** Every submit of the form, by Enter, the search button or a chosen suggestion, saves its text under `key` as a JSON array of strings:

- trimmed, whitespace collapsed, and cut to its first 100 characters; an empty text is not saved;
- newest first; an earlier entry with the same text, ignoring case, is removed, so `LATHE TOOLS` replaces `lathe tools`;
- at most `max` entries; the oldest drops off.

The list stays in the visitor's browser. The module never puts it in a request; a chosen entry is submitted as a new search, as if typed. Storage that is unavailable or throws (private browsing, a full quota, storage turned off), invalid JSON and anything other than an array count as an empty list; a write that fails is skipped, and the search still submits. The box reads and writes `localStorage` only through this source, under its `key`: a box without it never touches storage.

**Clearing.** The clear option is listed after the searches when there are any. Choosing it, by Enter or the mouse, removes the key and lists the box again for the same text without the recent searches; the other groups stay as they were, and the list closes when none is left. The focus stays in the input and the status element announces the string `Autocomplete.RecentCleared` ("Recent searches cleared"). The option has the class `lucene-suite-autocomplete__clear`.

`clearRecentSearches(key = "lucene-suite.recent")` removes the list from the device; a storage that throws is ignored. Call it from a "forget my searches" button, or when the visitor withdraws consent.

## Recent searches and consent

Recent searches are a preference stored on the visitor's device. Where your consent policy requires agreement before such storage, add the source only for visitors who agreed:

1. Decide on the server whether the visitor agreed. The form in [Add an autocomplete to a search box](#add-an-autocomplete-to-a-search-box) treats Kentico's cookie level *Visitor* or *All* as agreement: `ICurrentCookieLevelProvider.GetCurrentCookieLevel() >= Kentico.Web.Mvc.CookieLevel.Visitor.Level` renders `data-site-recent="on"`, anything lower `"off"`. Use the check your consent banner sets if it is another one.
2. In the module, add `recentSearchesSource` to `sources` only when the attribute is `on`, and call `clearRecentSearches()` when it is not, so a withdrawn agreement also removes the stored list. Step 3 of the same procedure shows both.
3. Check it: with the cookie level below *Visitor*, submit a search and focus the empty box. No **Recent searches** group appears, and the browser's developer tools show no `lucene-suite.recent` key under **Local storage**. Raise the level, reload, submit a search: the key appears and the group lists it.

Page output cached across visitors (output cache, `<cache>` tag helper) must vary by the cookie level, or one visitor's `data-site-recent` value is served to others ([Kentico: Output caching › Request cookie levels](https://docs.kentico.com/documentation/developers-and-admins/development/caching/output-caching)).

## Columns

`columns` lists the group names of each column, left to right: `[["recent", "suggestions"], ["items"]]`.

- A source's `name` stands for all of its groups that no earlier name took: `"items"` takes the type-ahead source's `groups`, its Did you mean group and its own group, in that order.
- Any other name is one group: a `groups` entry (`"products"`) or a Did you mean group (`"items.did-you-mean"`), so a group can be placed in another column than its source.
- Groups that no column lists get a last column of their own. A column with no listed group is left out.

Each column is a `div` with the class `lucene-suite-autocomplete__column` and `role="presentation"` inside the listbox; laying the columns side by side is your CSS (for example `display: grid; grid-auto-flow: column` on the listbox). Without `columns` the groups follow each other in source order, each source's `groups` before its own group.

![Heartwood's header autocomplete after typing "bow", in two columns: Searches on the left, Shop previews with image, category and price above Pages on the right](assets/images/components/autocomplete-panel.png)

## Markup and classes

The module builds the listbox's content as:

| Element | Class | Attributes |
|---|---|---|
| Column (only with `columns`) | `lucene-suite-autocomplete__column` | `role="presentation"` |
| Group | `lucene-suite-autocomplete__group` | `role="group"`, `aria-label` with the label; the type-ahead marks for clicks when tracked |
| Heading, first in a group with a label | `lucene-suite-autocomplete__heading` | `aria-hidden="true"`, since the group's `aria-label` already names it |
| Option | none (yours, set through `context.option`) | `role="option"`, `id`, `aria-selected` |
| Clear option | `lucene-suite-autocomplete__clear` | as an option |
| Did you mean link | `lucene-suite-autocomplete__did-you-mean` | `href` |

A group without items is left out. The Suite ships no stylesheet for the autocomplete: style these classes and the listbox yourself. Hide the listbox while it has the `hidden` attribute; the module sets and removes it.

## What the box records

With `events`, the box records its search with the Suite's search tracker, by the [analytics client contract](analytics-client-contract):

- **Settings.** The box requests `{events}/settings` when it is created, shared with every other caller on the page ([What is recorded](javascript#what-is-recorded)). A failed request is tried again before the next type-ahead request.
- **Type-ahead steps.** Each type-ahead request carries `sid` and `seq` from the box's tracker: the endpoint records it as a step of that search, never as its submit ([Search endpoint › What is recorded](search-endpoint#what-is-recorded)). Suggestion requests and recent searches carry nothing.
- **Submit.** Every submit of the form adds hidden inputs `sid`, `seq` (the tracker's next step) and `submit` (`1`) to the form, replacing any hidden `sid`, `seq` or `submit` input already in the form, whether the markup or an earlier submit put it there. The search page continues the box's search as the visitor's submit: a page on a declared search reads them on the server ([Server components › Declare a search](components#declare-a-search)), and a page on this module continues it in the browser ([A search handed over in the URL](javascript#a-search-handed-over-in-the-url)).
- **Preview clicks.** A preview chosen by mouse or by keyboard sends one click beacon with the search, the request's sequence, the hit's position from the server, the item, the query and the hit's title. The preview's link carries `sr`, so a [conversion on a later page](analytics-from-code#conversions-on-a-later-page) is attributed to it.

Without `events`, or while the settings cannot be loaded, the requests and the submit carry no `sid` and `seq`, and the type-ahead endpoint records nothing.

| Do | What Search reports count |
|---|---|
| Type `gou`, then `gouge`, press Enter | One search for `gouge`, submitted: two type-ahead steps and the search page's submit, with one search ID, under the type-ahead endpoint's name |
| Type `gou` and choose a product preview | One search for `gou` with a click at the product's position |
| Choose a suggestion or a recent search | A search for that text, submitted. It continues the box's search when the text extends or corrects what was typed (`gou`, then the suggestion `gouge set`); otherwise it is a new search, by the [contract's rules](analytics-client-contract) |

## Write your own source

A source is a plain object; any object with these members goes in `sources`, as the three shipped sources do.

| Member | Required | What it is |
|---|---|---|
| `name` | yes | The source's name: its own group's name, for `columns`. Unique across all sources and groups. |
| `label` | yes | The own group's accessible name and visible heading; `""` for neither. A function `(strings) => string` is called at every render with the box's strings, for a label in the form's language. |
| `groups` | no | `{ name, label, heading? }[]`: further groups the items are split into, listed before the own group. `label` is a string or a function as above. `heading: false` keeps the label as the accessible name only. |
| `groupOf(item)` | no | The name of an item's group; an item it names no group for goes to the own group. |
| `minLength` | no | The shortest text the source is asked for; the box's `minLength` by default. `0` lists it on focus of the empty box. |
| `fetch(q, context)` | yes | The items for the normalized text, as an array or a promise of one. `context` is `{ signal, tracking, document, lang }`. |
| `render(item, context)` | yes | The option's content: a `Node`, a string, or `null` to skip the item. `context` is `{ document, q, option, group, form, events, strings }`. |
| `choose(item, context)` | no | Chooses an item by Enter or mouse. `context` is `{ submit, refresh, strings }`. Not called for an option that holds a link. |
| `onSubmit(text)` | no | Called with the normalized text on every submit of the form. |

`fetch` context:

| Member | What it is |
|---|---|
| `signal` | An `AbortSignal`, aborted when a newer text replaces this one. Pass it to `fetch`. |
| `tracking()` | Returns a promise of `{ searchId, sequence }`, the step of this request in the box's search, or `null` when the box is untracked or the text was replaced. Call it once, and only for a request to an endpoint that records searches; each call takes a step. |
| `document` | The box's document. |
| `lang` | The box's page language: the `lang` of the form or its nearest ancestor that has one, else the document's, in its canonical form; `""` when neither is set or the value is no valid language tag. Send it as `lang` to a search endpoint ([The page's language](javascript#the-pages-language)). |

`render` context:

| Member | What it is |
|---|---|
| `document` | The box's document, for `createElement` and `createDocumentFragment`. |
| `q` | The text the items were fetched for. |
| `option` | The `role="option"` element the content goes into, for its class. |
| `group` | The item's `role="group"` element, for attributes that apply to the whole group. |
| `form` | The search form. |
| `events` | The box's `events` URL, or `undefined`. |
| `strings` | The box's visitor strings: `strings.text(key, values)` returns the string of a [script key](localization#keys) in the form's language, as text; `strings.lang` is that language. |

`choose` context:

| Member | What it is |
|---|---|
| `submit(text)` | Puts the text in the box, closes the list and submits the form (with `requestSubmit`, so the box's submit handling runs). |
| `refresh(message?)` | Asks this source again for the listed text, lists its new items with the other sources' items unchanged, keeps the focus in the box and empties the cache. `message` is announced instead of the option count. |
| `strings` | The box's visitor strings, as in the render context. |

### Related pages

- [JavaScript search](javascript)
- [Search endpoint › Type-ahead](search-endpoint#type-ahead)
- [Browser endpoints](endpoints)
- [Example store scenarios › Global autocomplete](example-store-scenarios#global-autocomplete)
