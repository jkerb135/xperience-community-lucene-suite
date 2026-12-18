/**
 * The search keys: text, 1-based page and the values of declared filters (a filter without values is absent); `nl: "off"` searches the text
 * as typed, without natural-language filters, as after an interpretation or the notice's link (absent otherwise).
 */
export type SearchState = {
    q: string;
    page: number;
    filters: Record<string, string[]>;
    nl?: "off";
};
/**
 * The endpoint answer's `interpretation`: the filters the site's chat client read from a sentence-like search, with their raw values, and the
 * words searched instead (empty for none). Absent when the search ran as typed.
 */
export type SearchInterpretation = {
    filters: {
        name: string;
        label: string;
        values: string[];
    }[];
    text: string;
};
/** What a search shows: nothing searched yet, waiting for an answer, or how the answer came out. */
export type SearchStatus = "notSearched" | "loading" | "ok" | "invalid" | "unavailable";
/**
 * What plugins render: `response` is the endpoint's JSON (the previous one while loading; null when there is none); `filter` is the
 * response's entry of the element's filter, for elements bound by filter.
 */
export type SearchView = {
    status: SearchStatus;
    response: any;
    state: SearchState;
    filter?: any;
};
/** Renders a search into the elements bound to it: `mount` runs once per element, `render` with every view. */
export type SearchPlugin = {
    mount?: (element: Element, store: SearchStore) => void;
    render: (element: Element, view: SearchView, store: SearchStore) => void;
};
/** The search of one root: its state and the changes plugins can ask for. */
export type SearchStore = {
    /** The current search keys. */
    state: SearchState;
    /** Sets a declared filter's values (none clears it) and goes to page 1. */
    refine: (name: string, values: string | string[] | null) => Promise<void>;
    /** Clears one declared filter, or every filter when no name is given, and goes to page 1. */
    clear: (name?: string) => Promise<void>;
    /** Goes to a 1-based page. */
    setPage: (page: number) => Promise<void>;
    /** Searches the latest response's Did you mean text as a new submitted search. */
    followDidYouMean: () => Promise<void>;
    /** The page URL (path and query) of a state, for link hrefs; foreign keys are kept. */
    url: (state: SearchState) => string;
    /** Adds a hook; returns its unsubscribe. */
    on: (hook: "beforeSearch" | "afterSearch" | "stateChange", callback: (value: any) => void) => () => void;
};
/**
 * Defines a plugin. Elements inside a root bind to it by `data-lucene-suite-plugin="name"`, or by `data-lucene-suite-filter="filterName"`
 * when `name` is the identifier of that filter's type in the endpoint's response. Elements already in started roots bind at once.
 * @param name The plugin name or filter identifier.
 * @param plugin `mount` runs once per element when it binds; `render` after every response and on the initial state.
 * @throws {Error} When a plugin with this name is already defined, or `render` is not a function.
 */
export declare function definePlugin(name: string, plugin: SearchPlugin): void;
/**
 * The declared filter names of a root.
 * @param root The search root.
 * @returns The space-separated names of `data-lucene-suite-filters`; empty when the attribute is missing.
 */
export declare const filterNames: (root: Element) => string[];
/**
 * Reads the search state from a query string: `q`, `page` and the declared filters (a repeated key gives several values). Other keys are ignored.
 * @param search The query string, with or without "?".
 * @param names The declared filter names.
 * @returns The state; page 1 when `page` is missing or not a whole number above 1; empty values are dropped.
 */
export declare function readState(search: string, names: string[]): SearchState;
/**
 * The state an answer continues: after natural-language filters turned the text into filters (`response.interpretation`), the words left
 * over, the applied filters and `nl: "off"`, so every later change is an ordinary filtered search; otherwise the state as it is.
 * @param state The state that was searched.
 * @param response The endpoint's answer.
 * @param names The declared filter names; applied filters of other names are ignored.
 * @returns The interpreted state on the same page, or `state` itself.
 */
export declare function interpretedState(state: SearchState, response: any, names: string[]): SearchState;
/**
 * The search keys of a state as query parameters: `q` when not empty, `page` above 1, then each declared filter's values in declaration order.
 * @param state The state.
 * @param names The declared filter names; values of other names are not included.
 * @returns New parameters.
 */
export declare function searchParams(state: SearchState, names: string[]): URLSearchParams;
/**
 * The endpoint request URL of a state: its search keys, the tracking parameters given and the page's language.
 * @param endpoint The endpoint URL from the root.
 * @param state The state.
 * @param names The declared filter names.
 * @param tracking The tracker's search ID and
 *   sequence, whether the request is the visitor's submit, the search whose Did you mean started it, the page's language (`lang`, left
 *   out when empty), and `relatedTo`: the ItemGuid of an item whose related items are searched instead of text (send no `q` with it; the
 *   endpoint never records it).
 * @returns The URL.
 */
export declare function endpointUrl(endpoint: string, state: SearchState, names: string[], tracking?: {
    sid?: string;
    seq?: number;
    submit?: boolean;
    dym?: string | null;
    lang?: string;
    relatedTo?: string;
}): string;
/**
 * A link's URL with the carried search keys of a state: the link's own path and other query keys stay, each carried key is replaced by
 * the state's value (or removed when the state has none).
 * @param href The link's current URL, relative or absolute.
 * @param state The state.
 * @param names The declared filter names.
 * @param keys The carried keys: `q` (with `nl`), `page` or declared filter names; other keys are ignored.
 * @returns The URL, relative when `href` was.
 */
export declare function carriedUrl(href: string, state: SearchState, names: string[], keys: string[]): string;
/**
 * The page URL of a state: the current path and every foreign query key, with the search keys replaced and the request-only keys
 * (`sid`, `seq`, `submit`, `dym`) removed.
 * @param location The page location.
 * @param state The state.
 * @param names The declared filter names.
 * @returns Path and query string.
 */
export declare function pageUrl(location: {
    pathname: string;
    search: string;
}, state: SearchState, names: string[]): string;
/**
 * Whether two states have the same search keys.
 * @param a A state. @param b Another state.
 * @param names The declared filter names.
 * @returns True when a request for either would be the same.
 */
export declare const sameState: (a: SearchState, b: SearchState, names: string[]) => boolean;
/**
 * Starts the search of a root, once: reads the state from the page URL, binds plugins, loads the analytics settings, and searches on load
 * only for a root marked `data-lucene-suite-initial="none"` whose URL holds text or a filter value. A root without that marker holds
 * server-rendered results: nothing is requested on load, and the first change continues the server's search (`data-lucene-suite-search-id`,
 * `data-lucene-suite-sequence`). The first root of a page syncs history unless marked `data-lucene-suite-history="none"` (reads the page
 * URL on load, never writes it) or `"ignore"` (starts empty and never reads or writes the page URL); a second history-syncing root logs an
 * error and runs without history. A change made before the deferred load step (a `refine` right after `start`) replaces that step: no load
 * search and no initial render. Intercepts submits of forms inside the root that have an input named `q`.
 * An `initial="none"` root whose URL holds a valid `sid` and `seq`, opened from a page of the same origin (a search box's submit or a
 * carry link), continues that search: its load search sends exactly those values, with `submit=1` only when the URL holds `submit=1`.
 * Likewise a valid `dym` (a Did you mean link from the same origin) is sent with the load search. A history-syncing root removes `sid`,
 * `seq`, `submit` and `dym` from the address bar with `history.replaceState`; invalid or cross-site values are removed and not sent.
 * A history-syncing root keeps the recorded step (`searchId`, `sequence` of the answer) its current history entry shows in `history.state`,
 * and resends that step without `submit` or `dym` when the entry is shown again: on load of an `initial="none"` root (Back from another
 * page, Forward, reload) and on popstate. The next change continues that search after the highest sequence the tab has used for it (kept
 * in `sessionStorage`), or starts a new search when that is unknown. Carry links of the page's origin get the shown step's `sid` and `seq`.
 * A root marked `data-lucene-suite-follow="q brand"` follows the leader (the history-syncing root, found once every root of the page is
 * started): it takes the leader's values of those keys on load and after every leader change, with page 1, keeping its other keys, and
 * searches when they changed. It never reads or writes the page URL after load, is never recorded (no tracker; never sends `sid`, `seq`,
 * `submit` or `dym`; `Lucene-Suite-Record: off` to an endpoint of the page's origin), and is always rendered by the script, as with
 * `initial="none"`. A followed key that is not `q` or a filter declared by both roots is ignored with an error; without a leader the
 * root logs an error and reads the page URL once.
 * After a 429 no request goes to the endpoint, or to another search endpoint of its origin sharing its budget, until its Retry-After
 * passes: a change meanwhile shows as `loading` until then. A search answered 429 is sent once more; a second 429 renders `unavailable`.
 * @param root The element with `data-lucene-suite-endpoint`.
 * @param win The window: its `fetch`, `history`, `location`, `document.referrer`, `sessionStorage` and `popstate` events are used.
 *   Tests pass a fake.
 * @returns The root's store (the same one when the root was already started).
 */
export declare function start(root: Element, win?: any): SearchStore;
/**
 * Starts the search of a server-rendered page root, once. The root (`data-lucene-suite-page`) holds a child
 * `<script type="application/json" data-lucene-suite-page-data>` with the search endpoint's answer for the page, or `{"status":"invalid"}`.
 * After a microtask (so code that starts the root can add hooks), plugins inside the root are mounted and rendered once with
 * `{ status, response, state }`: `response` is that answer (null when invalid or unreadable), `state` is read from the page URL with the
 * answer's filter names. Then `afterSearch` fires once. Data that is missing, not JSON or of an unknown status is shown as unavailable and
 * logs one error. Nothing is fetched, history is never written and no submit is intercepted: the server's markup stays as it is.
 * The store navigates: `refine`, `clear` and `setPage` fire `stateChange` and `beforeSearch` with the next state, then go to its page URL,
 * which continues the server's search (`sid`, and `seq` one past the answer's sequence) when the answer was recorded; `followDidYouMean`
 * goes to the answer's Did you mean link. `url` returns a state's URL without navigating.
 * A click on a link to this page inside the root (unmodified, primary button), or a submit of a GET form to this page inside it, fires
 * `stateChange` once with the state its target URL carries; the navigation goes ahead. A range form's `{name}.min` and `{name}.max` count
 * as `{name}=min..max`, as the server reads them. A form marked `data-lucene-suite-submit-on-change` submits when one of its selects
 * changes, and its submit buttons are hidden.
 * @param root The element with `data-lucene-suite-page`.
 * @param win The window: its `location` (`origin`, `pathname`, `search`, `assign`) and `FormData` are used. Tests pass a fake.
 * @returns The root's store (the same one when the root was already started).
 */
export declare function startPage(root: Element, win?: any): SearchStore;
