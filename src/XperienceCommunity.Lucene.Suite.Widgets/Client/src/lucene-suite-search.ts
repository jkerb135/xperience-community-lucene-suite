// Lucene Suite search core: attaches a search to an endpoint from markup. A root element names the endpoint; the store reads the search
// state from the page URL, sends tracked requests, keeps history in step and calls plugins to render. Plugins never build endpoint URLs or
// know the analytics protocol. On a server-rendered page, a page root carries the server's answer instead: plugins render it once and the
// store navigates to the server's URLs.
import { backoffWait, createSearchTracker, editQuery, isSearchId, loadSettings, noteRateLimit, pageLanguage, type SuiteClientSettings } from "./lucene-suite.ts";

/** Attribute that marks a search root and holds its endpoint URL. */
const ROOT = "data-lucene-suite-endpoint";

/** Attribute that marks a server-rendered page's search root; its value names the declared search. */
const PAGE_ROOT = "data-lucene-suite-page";

/** Attribute of a page root's child script element holding the search endpoint's answer for the page, as JSON. */
const PAGE_DATA = "data-lucene-suite-page-data";

/** Attribute of a GET form that submits when one of its selects changes, inside a page root or anywhere else on the page. */
const SUBMIT_ON_CHANGE = "data-lucene-suite-submit-on-change";

/** Elements a root binds: by plugin name, or by declared filter name (bound to the plugin defined under the filter's identifier). */
const BINDABLE = "[data-lucene-suite-plugin], [data-lucene-suite-filter]";

/** Attribute a plugin gives a control it rebuilds, with a value unique in the root: focus moves to the new control with the same value. */
const FOCUS = "data-lucene-suite-focus";

/**
 * Query-string keys the store owns besides the declared filters; `sid`, `seq`, `submit` and `dym` belong to endpoint requests and never stay
 * in the page URL. `nl` is the state's own `nl`.
 */
const RESERVED = ["q", "page", "sid", "seq", "submit", "dym", "nl"];

/** Hook names accepted by `store.on`. */
const HOOKS = ["beforeSearch", "afterSearch", "stateChange"];

/**
 * State shared by every copy of this module on the page. A page can load the module twice (two script URLs, a cache-busting suffix, a
 * bundled copy next to the served one); one registry keeps roots started once and plugins visible to every copy, so no search is sent twice.
 */
const shared: {
  plugins: Map<string, SearchPlugin>, renderers: Map<Element, (onlyNew?: boolean) => void>, stores: WeakMap<object, SearchStore>,
  historyOwners: WeakMap<object, object>, submitForms: WeakSet<Element>,
} = ((globalThis as unknown as Record<symbol, typeof shared | undefined>)[Symbol.for("XperienceCommunity.LuceneSuite.search.v1")] ??= {
  // Defined plugins, by name or filter identifier.
  plugins: new Map(),
  // Bind-and-render pass of each started root, run again when a plugin is defined late; a root removed from the document is dropped.
  renderers: new Map(),
  // The store of each started root, so starting a root twice returns the same store.
  stores: new WeakMap(),
  // The root that syncs each page's history (keyed by the history object).
  historyOwners: new WeakMap(),
  // Submit-on-change forms already given their change handler, so a form never submits twice for one change.
  submitForms: new WeakSet(),
});
const { plugins, renderers, stores, historyOwners, submitForms } = shared;

/** Attribute of links outside the root that carry search keys of the history-syncing root's state; its value lists the keys. */
const CARRY = "data-lucene-suite-carry";

/** Attribute of a root that follows the history-syncing root (the leader); its value lists the followed keys: `q` and filter names. */
const FOLLOW = "data-lucene-suite-follow";

/** Request header that asks the endpoint not to record the request; it can only turn recording off. */
const RECORD_HEADER = "Lucene-Suite-Record";

/** Key under which a history entry's `history.state` holds the recorded step the entry shows. */
const STEP_KEY = "XperienceCommunity.LuceneSuite.step";

/** `sessionStorage` key of this tab's high-water marks: per search ID, the highest sequence sent or received. */
const MARKS_KEY = "XperienceCommunity.LuceneSuite.marks";

/** Most search IDs kept in the high-water marks; the least recently used is dropped first. */
const MARK_LIMIT = 20;

/**
 * The search keys: text, 1-based page and the values of declared filters (a filter without values is absent); `nl: "off"` searches the text
 * as typed, without natural-language filters, as after an interpretation or the notice's link (absent otherwise).
 */
export type SearchState = { q: string, page: number, filters: Record<string, string[]>, nl?: "off" };

/**
 * The endpoint answer's `interpretation`: the filters the site's chat client read from a sentence-like search, with their raw values, and the
 * words searched instead (empty for none). Absent when the search ran as typed.
 */
export type SearchInterpretation = { filters: { name: string, label: string, values: string[] }[], text: string };

/** What a search shows: nothing searched yet, waiting for an answer, or how the answer came out. */
export type SearchStatus = "notSearched" | "loading" | "ok" | "invalid" | "unavailable";

/**
 * What plugins render: `response` is the endpoint's JSON (the previous one while loading; null when there is none); `filter` is the
 * response's entry of the element's filter, for elements bound by filter.
 */
export type SearchView = { status: SearchStatus, response: any, state: SearchState, filter?: any };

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
export function definePlugin(name: string, plugin: SearchPlugin) {
  if (plugins.has(name)) throw new Error(`Lucene Suite plugin "${name}" is already defined.`);
  if (typeof plugin?.render !== "function") throw new TypeError(`Lucene Suite plugin "${name}" needs a render function.`);
  plugins.set(name, plugin);
  for (const [root, renderAll] of renderers) {
    // A root swapped out of the page (htmx, a client router) is never rendered again, and its plugins are released.
    if (root.isConnected === false) renderers.delete(root);
    else renderAll(true);
  }
}

/**
 * The declared filter names of a root.
 * @param root The search root.
 * @returns The space-separated names of `data-lucene-suite-filters`; empty when the attribute is missing.
 */
export const filterNames = (root: Element): string[] => (root.getAttribute("data-lucene-suite-filters") ?? "").split(/\s+/).filter(Boolean);

/**
 * Reads the search state from a query string: `q`, `page` and the declared filters (a repeated key gives several values). Other keys are ignored.
 * @param search The query string, with or without "?".
 * @param names The declared filter names.
 * @returns The state; page 1 when `page` is missing or not a whole number above 1; empty values are dropped.
 */
export function readState(search: string, names: string[]): SearchState {
  const params = new URLSearchParams(search);
  const page = params.get("page") ?? "";
  const filters: Record<string, string[]> = {};
  for (const name of names) {
    const values = params.getAll(name).filter((value) => value !== "");
    if (values.length > 0) filters[name] = values;
  }
  return { q: (params.get("q") ?? "").trim(), page: /^\d{1,9}$/.test(page) && +page > 1 ? +page : 1, filters, ...(params.get("nl") === "off" && { nl: "off" as const }) };
}

/**
 * The state an answer continues: after natural-language filters turned the text into filters (`response.interpretation`), the words left
 * over, the applied filters and `nl: "off"`, so every later change is an ordinary filtered search; otherwise the state as it is.
 * @param state The state that was searched.
 * @param response The endpoint's answer.
 * @param names The declared filter names; applied filters of other names are ignored.
 * @returns The interpreted state on the same page, or `state` itself.
 */
export function interpretedState(state: SearchState, response: any, names: string[]): SearchState {
  const interpretation = response?.interpretation;
  if (typeof interpretation?.text !== "string" || !Array.isArray(interpretation.filters)) return state;
  const filters: Record<string, string[]> = {};
  for (const filter of interpretation.filters) {
    if (names.includes(filter?.name) && Array.isArray(filter.values)) filters[filter.name] = filter.values.map(String);
  }
  return { q: interpretation.text, page: state.page, filters, nl: "off" };
}

/**
 * The search keys of a state as query parameters: `q` when not empty, `page` above 1, then each declared filter's values in declaration order.
 * @param state The state.
 * @param names The declared filter names; values of other names are not included.
 * @returns New parameters.
 */
export function searchParams(state: SearchState, names: string[]): URLSearchParams {
  const params = new URLSearchParams();
  if (state.q) params.set("q", state.q);
  if (state.page > 1) params.set("page", String(state.page));
  for (const name of names) for (const value of state.filters[name] ?? []) params.append(name, value);
  if (state.nl === "off") params.set("nl", "off");
  return params;
}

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
export function endpointUrl(endpoint: string, state: SearchState, names: string[], tracking: { sid?: string, seq?: number, submit?: boolean, dym?: string | null, lang?: string, relatedTo?: string } = {}): string {
  const params = searchParams(state, names);
  if (tracking.sid && tracking.seq) {
    params.set("sid", tracking.sid);
    params.set("seq", String(tracking.seq));
  }
  if (tracking.submit) params.set("submit", "1");
  if (tracking.dym) params.set("dym", tracking.dym);
  if (tracking.lang) params.set("lang", tracking.lang);
  if (tracking.relatedTo) params.set("relatedTo", tracking.relatedTo);
  const query = params.toString();
  return query ? `${endpoint}${endpoint.includes("?") ? "&" : "?"}${query}` : endpoint;
}

/**
 * A link's URL with the carried search keys of a state: the link's own path and other query keys stay, each carried key is replaced by
 * the state's value (or removed when the state has none).
 * @param href The link's current URL, relative or absolute.
 * @param state The state.
 * @param names The declared filter names.
 * @param keys The carried keys: `q` (with `nl`), `page` or declared filter names; other keys are ignored.
 * @returns The URL, relative when `href` was.
 */
export function carriedUrl(href: string, state: SearchState, names: string[], keys: string[]): string {
  // Carrying the text carries whether it is searched as typed, so a carried interpreted search stays the same search.
  const owned = keys.flatMap((key) => (key === "q" ? ["q", "nl"] : [key])).filter((key) => key === "q" || key === "nl" || key === "page" || names.includes(key));
  return editQuery(href, (params) => {
    for (const key of owned) params.delete(key);
    for (const [key, value] of searchParams(state, names)) if (owned.includes(key)) params.append(key, value);
  });
}

/**
 * The page URL of a state: the current path and every foreign query key, with the search keys replaced and the request-only keys
 * (`sid`, `seq`, `submit`, `dym`) removed.
 * @param location The page location.
 * @param state The state.
 * @param names The declared filter names.
 * @returns Path and query string.
 */
export function pageUrl(location: { pathname: string, search: string }, state: SearchState, names: string[]): string {
  const params = new URLSearchParams(location.search);
  for (const key of [...RESERVED, ...names]) params.delete(key);
  for (const [key, value] of searchParams(state, names)) params.append(key, value);
  const query = params.toString();
  return location.pathname + (query ? `?${query}` : "");
}


/**
 * A recorded step read from outside the root: a page URL's `sid` and `seq`, a history entry or an endpoint answer.
 * @param searchId The search ID.
 * @param sequence The sequence, as a number or as the URL's text.
 * @returns The step; null when the search ID is not a non-empty GUID or the sequence not a
 *   whole number from 1 to 2147483647, as the server rules.
 */
function validStep(searchId: unknown, sequence: unknown): { searchId: string, sequence: number } | null {
  const seq = typeof sequence === "number" || typeof sequence === "string" ? String(sequence) : "";
  return isSearchId(searchId) && /^\d{1,10}$/.test(seq) && +seq >= 1 && +seq <= 2147483647 ? { searchId: searchId as string, sequence: +seq } : null;
}

/**
 * The recorded step a history entry holds.
 * @param entryState The entry's `history.state`.
 * @returns The step; null when the entry holds none or an invalid one.
 */
function entryStep(entryState: unknown): { searchId: string, sequence: number } | null {
  const step = (entryState as any)?.[STEP_KEY];
  return validStep(step?.searchId, step?.sequence);
}

/**
 * This tab's high-water marks.
 * @param win The window whose `sessionStorage` is read.
 * @returns The marks, least recently used first; empty when none are stored or the stored value is not an object.
 * @throws When `sessionStorage` is unavailable or refuses access.
 */
function readMarks(win: any): Record<string, number> {
  const text = win.sessionStorage.getItem(MARKS_KEY);
  try {
    const marks = JSON.parse(text ?? "{}");
    if (marks && typeof marks === "object" && !Array.isArray(marks)) return marks;
  } catch {
    // Not JSON: treated as no marks, and overwritten by the next mark.
  }
  return {};
}

/**
 * The highest sequence this tab has sent or received for a search.
 * @param win The window whose `sessionStorage` is read.
 * @param searchId The search ID.
 * @returns The mark; null when there is none or `sessionStorage` cannot be read.
 */
function highWater(win: any, searchId: string): number | null {
  try {
    const mark = readMarks(win)[searchId];
    return Number.isInteger(mark) && mark > 0 ? mark : null;
  } catch {
    return null;
  }
}

/**
 * Raises a search's high-water mark to a step's sequence (never lowers it) and makes it the most recently used; keeps at most
 * `MARK_LIMIT` search IDs. Writes `sessionStorage`; a storage failure is ignored.
 * @param win The window whose `sessionStorage` is written.
 * @param step The step sent or received.
 */
function raiseMark(win: any, step: { searchId: string, sequence: number }) {
  try {
    const marks = readMarks(win);
    const top = Math.max(step.sequence, highWater(win, step.searchId) ?? 0);
    delete marks[step.searchId];
    win.sessionStorage.setItem(MARKS_KEY, JSON.stringify(Object.fromEntries([...Object.entries(marks), [step.searchId, top]].slice(-MARK_LIMIT))));
  } catch {
    // Without storage the tab keeps no marks: a resent step then starts a new search on the next change.
  }
}

/**
 * The tracker seed that continues a search after one of its steps is sent: the next change sends the highest sequence this tab has used
 * for that search, plus 1, since the tab may already have sent later steps than the one sent.
 * @param win The window whose `sessionStorage` holds the marks.
 * @param step The step sent.
 * @param query The text of the step's state.
 * @param fresh Whether the step is new (a search box's submit) rather than resent; a new step continues at least at its own sequence.
 * @returns The seed; undefined for a resent step without a mark, so the
 *   next change starts a new search rather than reuse a sequence.
 */
function continueAt(win: any, step: { searchId: string, sequence: number }, query: string, fresh: boolean): { searchId: string, sequence: number, query: string } | undefined {
  const top = highWater(win, step.searchId);
  return top !== null || fresh ? { searchId: step.searchId, sequence: Math.max(top ?? 0, step.sequence), query } : undefined;
}

/**
 * Whether the page was opened from a page of its own site.
 * @param win The window: its `document.referrer` and `location.origin` are read.
 * @returns False when the referrer is empty, not a URL or from another origin.
 */
function fromOwnSite(win: any): boolean {
  try {
    return new URL(win.document?.referrer ?? "").origin === win.location.origin;
  } catch {
    return false;
  }
}

/**
 * Whether two states have the same search keys.
 * @param a A state. @param b Another state.
 * @param names The declared filter names.
 * @returns True when a request for either would be the same.
 */
export const sameState = (a: SearchState, b: SearchState, names: string[]): boolean => searchParams(a, names).toString() === searchParams(b, names).toString();

/**
 * Runs a plugin call; a throw is logged so the other plugins still render.
 * @param name The plugin, for the message. @param call The call.
 */
function guard(name: string, call: () => void) {
  try {
    call();
  } catch (error) {
    console.error(`Lucene Suite plugin "${name}" failed.`, error);
  }
}

/**
 * The hooks of one root.
 * @returns `fire` calls a hook's callbacks, logging one that throws
 *   while the others still run; `on` adds a callback and returns its unsubscribe.
 */
function createHooks(): { fire: (hook: string, value: any) => void, on: SearchStore["on"] } {
  const hooks: Record<string, Set<(value: any) => void>> = Object.fromEntries(HOOKS.map((hook) => [hook, new Set()]));
  return {
    fire(hook, value) {
      for (const callback of [...hooks[hook]]) {
        try {
          callback(value);
        } catch (error) {
          console.error(`Lucene Suite search: a ${hook} hook failed.`, error);
        }
      }
    },
    on(hook, callback) {
      if (!HOOKS.includes(hook)) throw new Error(`Lucene Suite search: unknown hook "${hook}".`);
      hooks[hook].add(callback);
      return () => hooks[hook].delete(callback);
    },
  };
}

/**
 * Binds a root's unbound elements whose plugin is defined (mounting them) and renders the bound elements with a view, if any.
 * Focus on an element of the root that a plugin removed moves to its replacement ({@link restoreFocus}).
 * @param root The root.
 * @param bound The root's bound elements; new bindings are added.
 * @param store The root's store, given to the plugins.
 * @param view The view to render; null only binds and mounts.
 * @param filters The response's filter entries, for elements bound by filter.
 * @param onlyNew Render only the elements bound by this pass, as when a plugin is defined later.
 */
function bindAll(root: Element, bound: WeakMap<Element, { plugin: SearchPlugin, filter: string | null }>, store: SearchStore, view: SearchView | null, filters: any[], onlyNew: boolean) {
  const focused = root.ownerDocument.activeElement;
  // The plugin elements around the focused one, nearest first; a removed element no longer knows them.
  const holders = focused && root.contains(focused) ? [...root.querySelectorAll<HTMLElement>(BINDABLE)].filter((element) => element.contains(focused)).reverse() : [];
  for (const element of root.querySelectorAll(BINDABLE)) {
    const filter = element.getAttribute("data-lucene-suite-filter");
    const entry = filter ? filters.find((candidate) => candidate?.name === filter) : undefined;
    let binding = bound.get(element);
    if (!binding) {
      const name = element.getAttribute("data-lucene-suite-plugin") ?? entry?.identifier;
      const plugin = name ? plugins.get(name) : undefined;
      if (!plugin) continue;
      binding = { plugin, filter };
      bound.set(element, binding);
      guard(name, () => plugin.mount?.(element, store));
    } else if (onlyNew) {
      continue;
    }
    const { plugin } = binding;
    if (view) guard(element.getAttribute("data-lucene-suite-plugin") ?? filter ?? "", () => plugin.render(element, filter ? { ...view, filter: entry } : view, store));
  }
  // There are holders only when an element had focus.
  if (holders.length > 0 && !(focused as Element).isConnected) restoreFocus(root, focused as Element, holders);
}

/**
 * Moves focus from a removed element to the element of the root with the same `data-lucene-suite-focus`, else the same `id`, else the nearest
 * plugin element that held it, which gets `tabindex="-1"` when it can't take focus. Never scrolls. Does nothing when something has focus already.
 * @param root The root. @param removed The element that had focus. @param holders The plugin elements around it, nearest first.
 */
function restoreFocus(root: Element, removed: Element, holders: HTMLElement[]) {
  const document = root.ownerDocument;
  if (document.activeElement && document.activeElement !== document.body) return;
  /** Focuses an element, if any. @returns Whether it took the focus; a disabled control does not. */
  const focus = (element: any): boolean => {
    element?.focus({ preventScroll: true });
    return Boolean(element) && document.activeElement === element;
  };
  for (const name of [FOCUS, "id"]) {
    const value = removed.getAttribute(name);
    // Compared as a value: a key can hold quotes, and another root can repeat it.
    if (value && focus([...root.querySelectorAll(`[${name}]`)].find((element) => element.getAttribute(name) === value))) return;
  }
  const holder = holders.find((element) => element.isConnected);
  if (!holder || focus(holder)) return;
  holder.setAttribute("tabindex", "-1");
  focus(holder);
}

/**
 * A root's store: turns the changes plugins ask for into new states and hands each one that changes the search keys to `change`.
 * @param current Reads the root's current state.
 * @param names The declared filter names.
 * @param change Moves to a new state; a state with the same search keys does nothing.
 * @param followDidYouMean Follows the current response's Did you mean.
 * @param url The page URL of a state.
 * @param on Adds a hook.
 * @returns The store.
 */
function createStore(current: () => SearchState, names: string[], change: (next: SearchState) => Promise<void>, followDidYouMean: () => Promise<void>, url: (state: SearchState) => string, on: SearchStore["on"]): SearchStore {
  const store: SearchStore = {
    get state() {
      return current();
    },
    refine(name, values) {
      if (!names.includes(name)) throw new Error(`Lucene Suite search: "${name}" is not a declared filter of this root.`);
      const state = current();
      const list = (values == null ? [] : Array.isArray(values) ? values : [values]).map(String).filter((value) => value !== "");
      const filters = { ...state.filters };
      if (list.length > 0) filters[name] = list;
      else delete filters[name];
      // An unchanged filter keeps the page too.
      return sameState({ ...state, filters }, state, names) ? Promise.resolve() : change({ ...state, page: 1, filters });
    },
    clear(name) {
      if (name !== undefined) return store.refine(name, null);
      const state = current();
      return Object.keys(state.filters).length === 0 ? Promise.resolve() : change({ ...state, page: 1, filters: {} });
    },
    setPage(page) {
      if (!Number.isInteger(page) || page < 1) throw new RangeError("Lucene Suite search: the page must be a whole number from 1.");
      return change({ ...current(), page });
    },
    followDidYouMean,
    url,
    on,
  };
  return store;
}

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
export function start(root: Element, win: any = globalThis): SearchStore {
  const existing = stores.get(root);
  if (existing) return existing;

  const names = filterNames(root);
  const endpoint = root.getAttribute(ROOT) ?? "";
  // A follower is never recorded and always rendered by the script: taking over server markup would continue a recorded server search.
  const follows = root.hasAttribute(FOLLOW);
  const events = follows ? null : root.getAttribute("data-lucene-suite-events");
  const initial = follows ? "none" : root.getAttribute("data-lucene-suite-initial");
  const historyMode = follows ? "ignore" : root.getAttribute("data-lucene-suite-history");
  let syncsHistory = historyMode !== "none" && historyMode !== "ignore";
  if (syncsHistory && historyOwners.has(win.history)) {
    // Two roots writing the same URL would overwrite each other's keys.
    console.error("Lucene Suite search: another root already syncs this page's history; this root runs without history.", root);
    syncsHistory = false;
  } else if (syncsHistory) {
    historyOwners.set(win.history, root);
  }

  // An "ignore" root keeps its state elsewhere (saved items, recent views), so search keys in the page URL are not its own.
  let state = readState(historyMode === "ignore" ? "" : win.location.search, names);
  let view: SearchView | null = null;
  let response = null as any;
  const { fire, on } = createHooks();
  const bound: WeakMap<Element, { plugin: SearchPlugin, filter: string | null }> = new WeakMap();
  let controller = null as AbortController | null;
  let current = 0;
  let tracker = null as ReturnType<typeof createSearchTracker> | null;
  let warned = false;
  // Set by the first change, which replaces the deferred load step.
  let changed = false;

  // A search box on another page of this site hands its search over in the URL; a link from elsewhere (mail, another site, a bookmark)
  // starts a new search, as the server does for cross-site navigations, so a shared URL never adds steps to someone else's search.
  const urlParams = new URLSearchParams(historyMode === "ignore" ? "" : win.location.search);
  const ownSite = !follows && initial === "none" && fromOwnSite(win);
  const handover = ownSite ? validStep(urlParams.get("sid"), urlParams.get("seq")) : null;
  // A Did you mean link credits the recorded search that offered it; only a link from this site may credit one.
  const handedDym = ownSite && isSearchId(urlParams.get("dym")) ? urlParams.get("dym") : null;
  const handoverKeys = ["sid", "seq", "submit", "dym"];
  /** The page URL as the address bar shows it: path, query and fragment. */
  const here = (): string => win.location.pathname + win.location.search + (win.location.hash ?? "");
  if (initial === "none" && syncsHistory && handoverKeys.some((key) => urlParams.has(key))) {
    win.history.replaceState(win.history.state ?? null, "", editQuery(here(), (params) => handoverKeys.forEach((key) => params.delete(key))));
  }

  // The step this history entry showed when it was last on screen (Back from another page, Forward, reload, a restored tab). Only a
  // script-rendered root resends it: a server-rendered page was recorded by the server when the browser requested it again.
  const stored = initial === "none" && syncsHistory ? entryStep(win.history.state) : null;
  const loadStep = handover ?? stored;
  // Only a search box marks its new step with submit=1. A step from a carry link or the history entry was recorded with its submit and
  // Did you mean when first sent; sending them again would log a second On-site search activity.
  const resend = loadStep !== null && !(handover && urlParams.get("submit") === "1");

  // A server-rendered search continues at its sequence + 1, and a handed-over or resent one after the tab's highest sequence for it, so
  // no step is counted twice and no sequence is reused.
  const serverStep = initial !== "none" ? validStep(root.getAttribute("data-lucene-suite-search-id"), root.getAttribute("data-lucene-suite-sequence")) : null;
  let seed = serverStep ? { ...serverStep, query: state.q } : loadStep ? continueAt(win, loadStep, state.q, !resend) : undefined;

  /**
   * Loads the analytics settings; a failure resolves to null.
   */
  const load = (): Promise<SuiteClientSettings | null> => (events ? loadSettings(`${events}/settings`).catch(() => null) : Promise.resolve(null));
  // Started now so the first search waits at most for this request.
  let settings = load();

  /**
   * The root's tracker once the settings are loaded; a failed load is retried first. Logs one warning while the settings of an events URL
   * cannot be loaded; a root without an events URL is untracked by intent and logs nothing here.
   * @returns Null when there is no events URL or the settings could not be loaded.
   */
  async function tracking(): Promise<ReturnType<typeof createSearchTracker> | null> {
    const pending = settings;
    let cfg = await pending;
    if (!cfg && events) {
      if (settings === pending) settings = load();
      cfg = await settings;
    }
    if (!cfg) {
      if (!events) return null;
      if (!warned) console.warn("Lucene Suite search: analytics settings are unavailable; searches are sent without a search ID.", root);
      warned = true;
      return null;
    }
    tracker ??= createSearchTracker(cfg, seed);
    return tracker;
  }

  /**
   * Binds the root's unbound elements whose plugin is defined (mounting them) and renders bound elements with the current view, if any.
   * @param onlyNew Render only the elements bound by this pass, as when a plugin is defined after start.
   */
  function renderAll(onlyNew: boolean = false) {
    bindAll(root, bound, store, view, (view?.response ?? response)?.filters ?? [], onlyNew);
  }

  /**
   * Sets the view and renders it.
   * @param next The view.
   */
  function show(next: SearchView) {
    view = next;
    renderAll();
  }

  /**
   * Sends the current state to the endpoint and renders the answer; a newer search aborts it and its answer is dropped.
   * @param isSubmit Whether this is the visitor's submit (sends `submit=1`).
   * @param dym The search whose Did you mean started this one.
   * @param handed The step to send instead of the tracker's (a handed-over or resent step).
   * @returns Settles when the answer is rendered or dropped; never rejects. The sent and the answered step raise the
   *   tab's high-water mark; a current recorded answer is kept in the history entry and carry links.
   */
  async function search(isSubmit: boolean, dym: string | null = null, handed: { searchId: string, sequence: number } | null = null): Promise<void> {
    const token = ++current;
    controller?.abort();
    const mine = (controller = new AbortController());
    const searched = state;
    fire("beforeSearch", searched);
    root.setAttribute("aria-busy", "true");
    show({ status: "loading", response, state: searched });
    try {
      const steps = handed ? null : await tracking();
      if (token !== current) return;
      const step = handed ?? steps?.beforeSend(searched.q, isSubmit);
      if (step) raiseMark(win, step);
      let status: SearchStatus;
      let body = null;
      try {
        // A follower's own submit or Did you mean is never credited: it has no recorded search.
        // The page's language goes to the endpoint only; the address bar never carries it.
        const url = endpointUrl(endpoint, searched, names, {
          sid: step?.searchId, seq: step?.sequence, submit: !follows && isSubmit, dym: follows ? null : dym, lang: pageLanguage(root, win.document),
        });
        const target = new URL(url, win.location.origin + win.location.pathname);
        // The header goes to this site's endpoints only: another origin never records the request, and the header would need a CORS preflight.
        const headers = { Accept: "application/json", ...(follows && target.origin === win.location.origin && { [RECORD_HEADER]: "off" }) };
        // A visitor's change is never dropped for a rate limit: it waits out the back-off (the previous results stay shown as loading),
        // and a 429 is retried once after its Retry-After. A newer change aborts the wait.
        let answer = null;
        for (let attempt = 0; attempt < 2; attempt++) {
          const wait = backoffWait(target.href, "searches");
          if (wait > 0) await delay(win, wait, mine.signal);
          answer = await win.fetch(url, { signal: mine.signal, headers });
          if (answer.status !== 429) break;
          noteRateLimit(target.href, answer);
        }
        if (!answer) status = "unavailable";
        else if (answer.status === 400) status = "invalid";
        else if (!answer.ok) status = "unavailable";
        else {
          body = await answer.json();
          status = ["ok", "notSearched", "unavailable"].includes(body?.status) ? body.status : "unavailable";
        }
      } catch {
        if (mine.signal.aborted) return;
        status = "unavailable";
      }
      if (token !== current) return;
      // A search ID in the answer means the endpoint records searches this root cannot continue: each request counts as its own search.
      if (!events && !follows && body?.searchId && !warned) {
        console.warn("Lucene Suite search: the endpoint records searches but this root has no data-lucene-suite-events; each request counts as a new search.", root);
        warned = true;
      }
      // The step comes from the answer, so a step the server minted is kept too. A follower is never recorded.
      const shown = follows ? null : validStep(body?.searchId, body?.sequence);
      if (shown) raiseMark(win, shown);
      const onUrl = syncsHistory && sameState(searched, readState(win.location.search, names), names);
      // An interpreted answer becomes the state, so later changes continue the search it shows; the entry's URL shows it too.
      const shownState = interpretedState(searched, body, names);
      if (shownState !== searched) {
        state = shownState;
        if (onUrl) win.history.replaceState(win.history.state ?? null, "", pageUrl(win.location, state, names) + (win.location.hash ?? ""));
      }
      if (shown && onUrl) keepStep(shown);
      carry(shown);
      response = body;
      const next = { status, response: body, state };
      show(next);
      fire("afterSearch", next);
    } finally {
      // A superseded request leaves the flag to the one that replaced it.
      if (token === current) root.setAttribute("aria-busy", "false");
    }
  }

  /**
   * Keeps a recorded step in the current history entry, merged into its `history.state` under `STEP_KEY`; the URL is unchanged. A
   * `history.state` the site set to something other than an object is the site's own and is left alone.
   * @param step The step the entry now shows.
   */
  function keepStep(step: { searchId: string, sequence: number }) {
    const held = win.history.state;
    if (held == null || (typeof held === "object" && !Array.isArray(held))) win.history.replaceState({ ...held, [STEP_KEY]: step }, "", here());
  }

  /**
   * Points the carry links of this origin at the current state and at the recorded step the page shows, so the target page continues that
   * search; never adds `submit`. Links to another origin stay as they are: what a visitor searches for does not leave the site. Does
   * nothing for a root that does not sync history.
   * @param step The shown step; null removes `sid` and `seq` from the links.
   */
  function carry(step: { searchId: string, sequence: number } | null) {
    if (!syncsHistory) return;
    for (const link of win.document?.querySelectorAll?.(`a[${CARRY}]`) ?? []) {
      const keys = (link.getAttribute(CARRY) ?? "").split(/\s+/).filter(Boolean);
      const current = link.getAttribute("href") ?? "";
      if (new URL(current, win.location.origin + win.location.pathname).origin !== win.location.origin) continue;
      link.setAttribute("href", editQuery(carriedUrl(current, state, names, keys), (params) => {
        for (const key of ["sid", "seq", "submit"]) params.delete(key);
        if (step) {
          params.set("sid", step.searchId);
          params.set("seq", String(step.sequence));
        }
      }));
    }
  }

  /**
   * Moves to a new state: pushes one history entry (unless it came from history) and searches. A state with the same search keys does
   * nothing unless `force` is set.
   * @param next The new state.
   * @param how
   *   Whether to search even when unchanged, whether it is a submit, the Did you mean origin, whether the state came from Back/Forward,
   *   and the recorded step to resend instead of the tracker's next one.
   */
  function change(next: SearchState, { force = false, submit = false, dym = null, fromHistory = false, step = null }: { force?: boolean, submit?: boolean, dym?: string | null, fromHistory?: boolean, step?: { searchId: string, sequence: number } | null } = {}): Promise<void> {
    if (!force && sameState(next, state, names)) return Promise.resolve();
    changed = true;
    state = next;
    if (syncsHistory && !fromHistory) {
      const url = pageUrl(win.location, state, names);
      if (url !== win.location.pathname + win.location.search) win.history.pushState(null, "", url);
    }
    // Links that carry the page's search (an interface switcher, a "view all" link) follow the state the URL now shows; no step is shown
    // for it until its answer arrives.
    carry(null);
    fire("stateChange", state);
    return search(submit, dym, step);
  }

  const store = createStore(() => state, names, (next) => change(next), () => {
    const suggestion = response?.didYouMean;
    if (typeof suggestion?.text !== "string") return Promise.resolve();
    const dym = new URLSearchParams(typeof suggestion.query === "string" ? suggestion.query : "").get("dym");
    return change({ q: suggestion.text, page: 1, filters: {} }, { force: true, submit: true, dym });
  }, (next) => pageUrl(win.location, next, names), on);
  stores.set(root, store);
  renderers.set(root, renderAll);

  // A search form's text starts a new search with that text alone, as the form would without JavaScript.
  root.addEventListener("submit", (event) => {
    const input = (event.target as any)?.elements?.namedItem?.("q");
    if (typeof input?.value !== "string") return;
    event.preventDefault();
    const q = input.value.trim();
    change({ q, page: 1, filters: {} }, { force: true, submit: q !== "" });
  });

  if (syncsHistory) {
    win.addEventListener("popstate", () => {
      // A #hash link also fires popstate; unchanged search keys send nothing.
      const next = readState(win.location.search, names);
      if (sameState(next, state, names)) return;
      // An entry that showed a recorded step resends it, and the tracker is replaced so the next change continues that search after the
      // tab's highest sequence for it (not from the newer text). An entry without a step searches as any change does.
      const step = entryStep(win.history.state);
      if (step) {
        seed = continueAt(win, step, next.q, false);
        tracker = null;
      }
      change(next, { fromHistory: true, step });
    });
  }

  /**
   * Finds the leader, takes its followed values and follows its changes; without a leader, logs an error and reads the page URL once.
   * Runs after every root started in the same pass, so document order does not matter.
   */
  function follow() {
    const leaderRoot = historyOwners.get(win.history);
    const leader = leaderRoot ? stores.get(leaderRoot) : undefined;
    if (!leader) {
      console.error("Lucene Suite search: this root follows the page's search, but no root syncs the page's history; it reads the page URL once.", root);
      state = readState(win.location.search, names);
      return;
    }
    const leaderNames = filterNames(leaderRoot as Element);
    const keys = (root.getAttribute(FOLLOW) ?? "").split(/\s+/).filter(Boolean).filter((key) => {
      if (key === "q" || (names.includes(key) && leaderNames.includes(key))) return true;
      console.error(`Lucene Suite search: "${key}" cannot be followed: it is not q or a filter declared by both roots.`, root);
      return false;
    });
    /**
     * The follower's state with the leader's followed values and page 1; its other keys stay.
     * @param from The leader's state.
     */
    const take = (from: SearchState): SearchState => {
      const filters = { ...state.filters };
      for (const key of keys.filter((key) => key !== "q")) {
        if (from.filters[key]) filters[key] = from.filters[key];
        else delete filters[key];
      }
      return { q: keys.includes("q") ? from.q : state.q, page: 1, filters };
    };
    state = take(leader.state);
    leader.on("stateChange", (next) => {
      const taken = take(next);
      // Unchanged followed values keep the follower's own page.
      if (!sameState({ ...taken, page: state.page }, state, names)) change(taken);
    });
  }

  // Deferred so code that starts the root itself can add hooks before the load search. A change made meanwhile already searched.
  queueMicrotask(() => {
    if (follows) follow();
    if (changed) return;
    if (initial !== "none") {
      renderAll();
      carry(serverStep);
    }
    // A search box's handed-over step arrives as its submit; a resent step never is. The tracker's seed continues either from the next change.
    else if (state.q !== "" || Object.keys(state.filters).length > 0) search(!resend && (loadStep !== null || state.q !== ""), resend ? null : handedDym, loadStep);
    else show({ status: "notSearched", response: null, state });
  });
  return store;
}

/**
 * Resolves after a wait, or rejects when the signal aborts first.
 * @param win The window whose setTimeout is used. @param ms The wait. @param signal Aborts the wait.
 */
function delay(win: any, ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = (win.setTimeout ?? setTimeout)(resolve, ms);
    signal.addEventListener("abort", () => {
      (win.clearTimeout ?? clearTimeout)(timer);
      reject(signal.reason);
    }, { once: true });
  });
}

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
export function startPage(root: Element, win: any = globalThis): SearchStore {
  const existing = stores.get(root);
  if (existing) return existing;

  let status: SearchStatus = "unavailable";
  let response = null as any;
  try {
    const block = [...root.children].find((child) => child.hasAttribute?.(PAGE_DATA));
    const body = JSON.parse(block?.textContent ?? "");
    if (!["ok", "notSearched", "unavailable", "invalid"].includes(body?.status)) throw new Error(`Unknown status "${body?.status}".`);
    status = body.status;
    response = status === "invalid" ? null : body;
  } catch (error) {
    console.error("Lucene Suite search: the page root's data is missing or invalid; plugins show the search as unavailable.", root, error);
  }

  const names = ((response?.filters ?? []) as any[]).map((entry) => entry?.name).filter((name) => typeof name === "string");
  // After an interpretation the page's state is the interpreted search, as the server's links are.
  const state = interpretedState(readState(win.location.search, names), response, names);
  const view: SearchView = { status, response, state };
  const { fire, on } = createHooks();
  const bound: WeakMap<Element, { plugin: SearchPlugin, filter: string | null }> = new WeakMap();
  // The server links the next step of a recorded search with the ID in its compact form and the next sequence.
  const step = validStep(response?.searchId, response?.sequence);

  /**
   * The page URL of a state, continuing the recorded search; old `sid`, `seq`, `submit` and `dym` are dropped. Relative, or absolute on this
   * origin when the page's path starts with `//`.
   */
  const url = (next: SearchState): string => {
    const path = pageUrl(win.location, next, names);
    // A path starting "//" would read as another host; with this origin in front it stays the path it is.
    return editQuery(path.startsWith("//") ? win.location.origin + path : path, (params) => {
      if (step) {
        params.set("sid", step.searchId.replaceAll("-", ""));
        params.set("seq", String(step.sequence + 1));
      }
    });
  };

  /**
   * Announces a new state, then navigates to it; does nothing when the target is on another origin.
   * @param next The state. @param target Where to go; the state's page URL by default.
   * @returns Resolves once the navigation is asked for, or at once when it is refused.
   */
  function go(next: SearchState, target: string = url(next)): Promise<void> {
    // The target resolves as the browser would resolve it from this page; the store never leaves the origin.
    if (new URL(target, win.location.origin + win.location.pathname + win.location.search).origin !== win.location.origin) return Promise.resolve();
    fire("stateChange", next);
    fire("beforeSearch", next);
    win.location.assign(target);
    return Promise.resolve();
  }

  const store = createStore(() => state, names, (next) => (sameState(next, state, names) ? Promise.resolve() : go(next)), () => {
    const suggestion = response?.didYouMean;
    return typeof suggestion?.text === "string" && typeof suggestion.query === "string" ? go({ q: suggestion.text, page: 1, filters: {} }, suggestion.query) : Promise.resolve();
  }, url, on);
  stores.set(root, store);

  /**
   * The URL a link or form goes to when it is this page; null for another page or origin.
   * @param href The link's or form's target, relative or absolute.
   */
  const samePage = (href: string): URL | null => {
    const target = new URL(href, win.location.origin + win.location.pathname + win.location.search);
    return target.origin === win.location.origin && target.pathname === win.location.pathname ? target : null;
  };
  /** Fires stateChange with the state a target query carries. @param params The target's query; edited. */
  const announce = (params: URLSearchParams) => {
    // A range form submits its sides as {name}.min and {name}.max; the server reads them as {name}=min..max, and both empty as no range.
    for (const name of names) {
      const min = params.get(`${name}.min`);
      const max = params.get(`${name}.max`);
      if (min === null && max === null) continue;
      params.delete(name);
      if ((min ?? "").trim() || (max ?? "").trim()) params.set(name, `${(min ?? "").trim()}..${(max ?? "").trim()}`);
    }
    fire("stateChange", readState(params.toString(), names));
  };
  // Server links and forms change the search by navigating; the hook only reports it, and never stops the navigation.
  root.addEventListener("click", ((event: MouseEvent) => {
    if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    const link = (event.target as Element | null)?.closest?.("a[href]");
    const target = link ? samePage(link.getAttribute("href") as string) : null;
    if (target) announce(target.searchParams);
  }) as EventListener);
  root.addEventListener("submit", ((event: SubmitEvent) => {
    const form = event.target as HTMLFormElement;
    if (event.defaultPrevented || (form?.getAttribute?.("method") ?? "get").toLowerCase() !== "get") return;
    // A GET form replaces the action's query with its fields, so only the action's path counts.
    if (samePage(form.getAttribute("action") ?? "")) announce(new URLSearchParams(new win.FormData(form, event.submitter)));
  }) as EventListener);
  root.querySelectorAll<HTMLFormElement>(`form[${SUBMIT_ON_CHANGE}]`).forEach(submitOnChange);

  queueMicrotask(() => {
    const renderAll = (onlyNew = false) => bindAll(root, bound, store, view, response?.filters ?? [], onlyNew);
    renderAll();
    // Registered after the first pass, so a plugin defined before it renders once, not twice.
    renderers.set(root, renderAll);
    fire("afterSearch", view);
  });
  return store;
}

/**
 * Makes a `data-lucene-suite-submit-on-change` form submit when one of its selects changes and hides its submit buttons, once per form.
 * @param form The marked form.
 */
function submitOnChange(form: HTMLFormElement) {
  if (submitForms.has(form)) return;
  submitForms.add(form);
  // Without JavaScript the buttons submit; with it a change does, so they are hidden.
  for (const button of form.querySelectorAll<HTMLButtonElement>('button[type="submit"]')) button.hidden = true;
  form.addEventListener("change", (event) => {
    if ((event.target as Element | null)?.tagName === "SELECT") form.requestSubmit();
  });
}

/**
 * Starts every root in the document; a page root inside an endpoint root belongs to that root's search. Then every submit-on-change form
 * on the page submits on change, also one outside any root, such as the filters widget's sort next to the results widget's root.
 */
const startAll = () => {
  document.querySelectorAll(`[${ROOT}]`).forEach((root) => start(root));
  document.querySelectorAll(`[${PAGE_ROOT}]`).forEach((root) => root.closest(`[${ROOT}]`) || startPage(root));
  document.querySelectorAll<HTMLFormElement>(`form[${SUBMIT_ON_CHANGE}]`).forEach(submitOnChange);
};

if (typeof document !== "undefined") {
  // Module scripts run before DOMContentLoaded, so plugins defined in page modules are registered first. "load" covers a late import.
  if (document.readyState === "complete") startAll();
  else {
    document.addEventListener("DOMContentLoaded", startAll);
    window.addEventListener("load", startAll);
  }
}
