// Lucene Suite autocomplete: one search box over several sources (query suggestions, type-ahead hits, recent searches), each listed as its
// own group, stacked or in columns. The module owns the ARIA 1.2 combobox, the requests, the analytics steps and the submit handoff; a page
// lists its sources and renders their items. Everything is built with DOM APIs; nothing is parsed as HTML. Its own visitor text comes from
// lucene-suite-text.js, in the form's language.
import { createSearchTracker, editQuery, isBackingOff, isSearchId, loadSettings, noteRateLimit, pageLanguage } from "./lucene-suite.ts";
import { hitLink } from "./lucene-suite-hits.ts";
import { fetchSuggestions, MAX_INPUT_LENGTH } from "./lucene-suite-suggest.ts";
import { createText, type SuiteStrings, type SuiteStringValues, type Translations } from "./lucene-suite-text.ts";

/** Texts whose results are kept per box. */
const CACHE_SIZE = 50;

/** Storage key of the recent searches unless a source names another. */
const RECENT_KEY = "lucene-suite.recent";

/** The recent-searches item that clears the list. */
const CLEAR = Symbol("clear recent searches");

/** Number of list boxes given an ID. */
let ids = 0;

export type { SuiteStrings, SuiteStringValues, Translations };

/** A group's name, or a function that returns it from the box's strings. */
export type GroupLabel = string | ((strings: SuiteStrings) => string);

/** One recorded step of a search. */
export type SearchStep = { searchId: string, sequence: number };

/** What a source's `fetch` gets besides the text. */
export type FetchContext = {
  /** Aborted when a newer text supersedes this one. */
  signal: AbortSignal;
  /**
   * The step of this request in the box's search; call it once, only for a request that records the search. Null when the box is untracked
   * (no events URL, settings unavailable) or the request was superseded.
   */
  tracking: () => Promise<SearchStep | null>;
  /** The box's document. */
  document: Document;
  /** The box's page language: the `lang` of the form or its nearest ancestor that has one, else the document's; empty when neither is set. */
  lang: string;
};

/** What a source's `render` gets besides the item. */
export type RenderContext = {
  /** Creates the content. */
  document: Document;
  /** The text the items were fetched for. */
  q: string;
  /** The `role="option"` element the content goes into (for classes). */
  option: HTMLElement;
  /** The item's `role="group"` element (for attributes that apply to every option of the group). */
  group: HTMLElement;
  /** The search form. */
  form: HTMLFormElement;
  /** The box's events URL. */
  events: string | undefined;
  /** The box's visitor strings in the form's language. */
  strings: SuiteStrings;
};

/** What a source's `choose` gets besides the item. */
export type ChooseContext = {
  /** Puts the text in the box and submits the form. */
  submit: (text: string) => void;
  /**
   * Fetches the choosing source again for the shown text and lists the result, keeping focus in the box; `message` is announced instead of
   * the option count.
   */
  refresh: (message?: string) => void;
  /** The box's visitor strings in the form's language. */
  strings: SuiteStrings;
};

/** A list of items the box offers for a text. */
export type AutocompleteSource = {
  /** Identifies the source, and its own group, in `columns`. */
  name: string;
  /** The own group's accessible name and visible heading; empty for neither. */
  label: GroupLabel;
  /** Further groups the source's items are split into, listed before its own group. */
  groups?: { name: string, label: GroupLabel, heading?: boolean }[];
  /** The name of an item's group; items it does not name go to the source's own group. */
  groupOf?: (item: any) => string | undefined;
  /** Shortest text the source is asked for; the box's `minLength` by default. */
  minLength?: number;
  /** The items for a text. A rejection or a non-array lists the source as empty. */
  fetch: (q: string, context: FetchContext) => unknown[] | Promise<unknown[]>;
  /** The content of an item's option; null skips the item. */
  render: (item: any, context: RenderContext) => Node | string | null;
  /** Chooses an item by Enter or pointer. An option that holds a link is chosen by clicking the link instead. */
  choose?: (item: any, context: ChooseContext) => void;
  /** Called with the normalized text on every submit of the form. */
  onSubmit?: (text: string) => void;
};

/** The options of `createAutocomplete`. */
export type AutocompleteOptions = {
  /** The sources, in display order. */
  sources: AutocompleteSource[];
  /**
   * Group names per column; a source's name takes all of its groups that no earlier name took. Groups not listed get a last column. Without
   * it groups stack.
   */
  columns?: string[][];
  /** Quiet time after typing before the sources are asked (default 150). */
  delayMs?: number;
  /** Shortest text a source is asked for unless it sets its own (default 2). */
  minLength?: number;
  /** The Suite's events URL; without it nothing is tracked. */
  events?: string;
  /** The box's visitor strings by language, ahead of the form's `data-lucene-suite-strings` and the shipped English. */
  translations?: Translations;
};

/**
 * Trims a text and collapses its whitespace.
 * @param text The text.
 * @returns The normalized text.
 */
const normalize = (text: string): string => text.trim().replace(/\s+/g, " ");

/**
 * Turns a search form into an ARIA 1.2 combobox over several sources. The form needs an input named `q`, a `[role="listbox"]` and a
 * `[role="status"]` element. Each change of the text asks every source whose minimum length is met (after `delayMs`), aborts the requests
 * of an earlier text, and lists each source as its own group once all have answered. With `events`, type-ahead requests are steps of one
 * tracked search, and every submit adds hidden `sid`, `seq` and `submit=1` fields so the search page continues that search.
 * @param form The search form.
 * @param options The sources, layout, tracking and translations.
 * @returns `close` hides the list and cancels pending requests; `destroy` also removes the
 *   box's listeners and the list's content.
 * @throws {Error} When the form lacks the input, the listbox or the status element.
 */
export function createAutocomplete(form: HTMLFormElement, { sources, columns, delayMs = 150, minLength = 2, events, translations }: AutocompleteOptions): { close: () => void, destroy: () => void } {
  // Typed as present: the check below throws for a form that lacks one.
  const input = form.querySelector('input[name="q"]') as HTMLInputElement;
  const listbox = form.querySelector('[role="listbox"]') as HTMLElement;
  const status = form.querySelector('[role="status"]') as HTMLElement;
  if (!input || !listbox || !status) {
    throw new Error('Lucene Suite autocomplete: the form needs an input named "q", a [role="listbox"] and a [role="status"] element.');
  }
  // Groups are laid out by name, so a name used twice would let one group replace the other.
  const groupNames = sources.flatMap((source) => [source.name, ...(source.groups ?? []).map((group) => group.name)]);
  const duplicate = groupNames.find((name, index) => groupNames.indexOf(name) !== index);
  if (duplicate !== undefined) throw new Error(`Lucene Suite autocomplete: the group name "${duplicate}" is used twice; give each source and group its own name.`);
  const document = form.ownerDocument;
  const strings = createText(form, translations);
  const listeners = new AbortController();
  if (!listbox.getAttribute("id")) listbox.setAttribute("id", `${input.getAttribute("id") || `lucene-suite-autocomplete-${++ids}`}-listbox`);
  const listboxId = listbox.getAttribute("id") as string;
  input.setAttribute("role", "combobox");
  input.setAttribute("aria-autocomplete", "list");
  input.setAttribute("aria-expanded", "false");
  input.setAttribute("aria-controls", listboxId);
  listbox.hidden = true;

  const settingsUrl = events ? `${events}/settings` : null;
  let tracker: ReturnType<typeof createSearchTracker> | null = null;
  // Started now, so a submit before any type-ahead request is tracked too; a failure is retried before the next request.
  if (settingsUrl) loadSettings(settingsUrl).then((cfg) => { tracker ??= createSearchTracker(cfg); }, () => {});

  const cache: Map<string, Map<string, unknown[]>> = new Map();
  const choices: WeakMap<Element, { source: AutocompleteSource, item: unknown }> = new WeakMap();
  const fields: HTMLInputElement[] = [];
  let shown: { q: string, results: Map<string, unknown[]> } | null = null;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let controller: AbortController | null = null;
  let generation = 0;
  let active = -1;

  /**
   * The box's tracker once the settings are loaded.
   * @returns Null without an events URL or while the settings cannot be loaded.
   */
  async function tracking(): Promise<ReturnType<typeof createSearchTracker> | null> {
    if (!settingsUrl || tracker) return tracker;
    const cfg = await loadSettings(settingsUrl).catch(() => null);
    if (cfg) tracker ??= createSearchTracker(cfg);
    return tracker;
  }

  /**
   * The fetch context of one text.
   * @param q The text. @param signal The request's signal.
   */
  const fetchContext = (q: string, signal: AbortSignal): FetchContext => ({
    signal,
    document,
    lang: pageLanguage(form),
    tracking: async () => {
      const steps = await tracking();
      if (!steps || signal.aborted) return null;
      const { searchId, sequence } = steps.beforeSend(q);
      return { searchId, sequence };
    },
  });

  /**
   * Asks a source for a text.
   * @param source The source. @param q The text. @param context The fetch context.
   * @returns The items; null when the source failed or answered with a non-array.
   */
  const ask = (source: AutocompleteSource, q: string, context: FetchContext): Promise<unknown[] | null> => Promise.resolve()
    .then(() => source.fetch(q, context))
    .then((items) => (Array.isArray(items) ? items : null), (error) => {
      if (!context.signal.aborted) console.warn(`Lucene Suite autocomplete: source "${source.name}" failed; it is listed as empty.`, error);
      return null;
    });

  /** @returns The options, in document order across groups and columns. */
  const options = (): HTMLElement[] => [...listbox.querySelectorAll('[role="option"]')] as HTMLElement[];

  /** Marks the active option, points the input at it and keeps it in view. */
  function sync() {
    const all = options();
    all.forEach((option, i) => option.setAttribute("aria-selected", String(i === active)));
    const current = all[active];
    if (current) {
      input.setAttribute("aria-activedescendant", current.getAttribute("id") as string);
      current.scrollIntoView?.({ block: "nearest" });
    } else {
      input.removeAttribute("aria-activedescendant");
    }
  }

  /**
   * Shows or hides the list without changing its content; hiding also clears the active option.
   * @param open Whether the list is shown.
   */
  function toggle(open: boolean) {
    if (!open) active = -1;
    listbox.hidden = !open;
    input.setAttribute("aria-expanded", String(open));
    sync();
  }

  /** Cancels the pending and in-flight requests; their answers are dropped. */
  function cancel() {
    if (timer !== null) clearTimeout(timer);
    timer = null;
    controller?.abort();
    controller = null;
    generation++;
  }

  /**
   * Creates one group of a source; renderers that throw are logged and their items skipped.
   * @param source The source. @param name The group's accessible name and visible heading.
   * @param items The group's items. @param q The text. @param heading Whether the label is also shown.
   * @returns The group; null when no item renders.
   */
  function groupElement(source: AutocompleteSource, name: GroupLabel, items: unknown[], q: string, heading: boolean = true): HTMLElement | null {
    const label = typeof name === "function" ? name(strings) : name;
    const group = document.createElement("div");
    group.className = "lucene-suite-autocomplete__group";
    group.setAttribute("role", "group");
    if (label) group.setAttribute("aria-label", label);
    const rendered = [];
    for (const item of items) {
      const option = document.createElement("div");
      option.setAttribute("role", "option");
      option.setAttribute("aria-selected", "false");
      try {
        const content = source.render(item, { document, q, option, group, form, events, strings });
        if (content == null) continue;
        option.append(content);
      } catch (error) {
        console.error(`Lucene Suite autocomplete: source "${source.name}" failed to render an item; it is skipped.`, item, error);
        continue;
      }
      choices.set(option, { source, item });
      rendered.push(option);
    }
    if (rendered.length === 0) return null;
    if (label && heading) {
      // The group's aria-label names it for assistive technology; the visible heading would be read twice.
      const heading = document.createElement("div");
      heading.className = "lucene-suite-autocomplete__heading";
      heading.setAttribute("aria-hidden", "true");
      heading.textContent = label;
      group.append(heading);
    }
    group.append(...rendered);
    return group;
  }

  /**
   * Lists the results of a text: each source's items split into its groups (empty groups left out), laid out in columns when configured,
   * then announces the count.
   * @param q The text. @param results Items by source name.
   * @param message Announced instead of the count.
   */
  function render(q: string, results: Map<string, unknown[]>, message?: string) {
    shown = { q, results };
    const groups: Map<string, HTMLElement> = new Map();
    const groupsOfSource: Map<string, string[]> = new Map();
    for (const source of sources) {
      const parts = [...(source.groups ?? []), { name: source.name, label: source.label }];
      const buckets = new Map(parts.map((part) => [part.name, [] as unknown[]]));
      for (const item of results.get(source.name) ?? []) (buckets.get(source.groupOf?.(item) ?? source.name) ?? buckets.get(source.name))?.push(item);
      const names = [];
      for (const part of parts) {
        const group = groupElement(source, part.label, buckets.get(part.name) ?? [], q, part.heading !== false);
        if (group) {
          groups.set(part.name, group);
          names.push(part.name);
        }
      }
      groupsOfSource.set(source.name, names);
    }
    let content = [...groups.values()];
    if (columns) {
      const placed = new Set();
      // A source's name stands for all of its groups; any other name is one group.
      const layout = columns.map((names) => names.flatMap((name) => groupsOfSource.get(name) ?? [name])
        .filter((name) => groups.has(name) && !placed.has(name) && placed.add(name)));
      layout.push([...groups.keys()].filter((name) => !placed.has(name)));
      content = layout.filter((names) => names.length > 0).map((names) => {
        const column = document.createElement("div");
        column.className = "lucene-suite-autocomplete__column";
        column.setAttribute("role", "presentation");
        column.append(...names.map((name) => (groups.get(name) as HTMLElement)));
        return column;
      });
    }
    listbox.replaceChildren(...content);
    const all = options();
    all.forEach((option, i) => option.setAttribute("id", `${listboxId}-${i}`));
    status.textContent = message ?? (all.length === 0 ? "" : strings.text("Suggestions.Available", { count: all.length }));
    active = -1;
    toggle(all.length > 0);
  }

  /**
   * Asks every source whose minimum length the text meets, after `delay`, and lists the answers; a cached text is listed at once. Text
   * over the endpoint's limit, or no source to ask, closes the list.
   * @param delay Milliseconds to wait first.
   */
  function update(delay: number) {
    cancel();
    const q = normalize(input.value);
    const asked = sources.filter((source) => q.length >= (source.minLength ?? minLength));
    if (q.length > MAX_INPUT_LENGTH || asked.length === 0) {
      toggle(false);
      return;
    }
    const key = q.toLowerCase();
    const cached = cache.get(key);
    if (cached) {
      render(q, cached);
      return;
    }
    const token = generation;
    timer = setTimeout(async () => {
      timer = null;
      const mine = (controller = new AbortController());
      const context = fetchContext(q, mine.signal);
      const answers = await Promise.all(asked.map((source) => ask(source, q, context)));
      if (token !== generation) return;
      const results = new Map(asked.map((source, i) => [source.name, answers[i] ?? []]));
      // A partial result is listed but not kept, so the text is asked again once the failure passes.
      if (answers.every((items) => items !== null)) {
        if (cache.size >= CACHE_SIZE) cache.delete(cache.keys().next().value as string);
        cache.set(key, results);
      }
      render(q, results);
    }, delay);
  }

  /**
   * The choose context of a source.
   * @param source The source whose item is chosen.
   */
  const chooseContext = (source: AutocompleteSource): ChooseContext => ({
    strings,
    submit(text) {
      cancel();
      input.value = text;
      toggle(false);
      suggested(text, source);
      form.requestSubmit();
    },
    refresh(message) {
      cancel();
      // The source's items changed, so no kept result of any text is current.
      cache.clear();
      const { q, results } = shown ?? { q: normalize(input.value), results: new Map() };
      const token = generation;
      const mine = (controller = new AbortController());
      ask(source, q, fetchContext(q, mine.signal)).then((items) => {
        if (token === generation) render(q, new Map(results).set(source.name, items ?? []), message);
      });
    },
  });

  /**
   * Dispatches a bubbling `lucene-suite:suggestion` event on the form for a picked item.
   * @param text The picked text. @param source The item's source; its name is the event's `source`.
   */
  const suggested = (text: string, source: AutocompleteSource | undefined) =>
    form.dispatchEvent(new CustomEvent("lucene-suite:suggestion", { bubbles: true, detail: { text, source: source?.name } }));

  /**
   * Chooses an option: an option holding a link announces it as a suggestion (its text), then clicks it (so the click script records a
   * tracked preview once, and the browser follows it); any other option goes to its source, whose submit announces the text.
   * @param option The option.
   */
  function choose(option: Element) {
    const link = option.querySelector("a[href]") as HTMLElement | null;
    const choice = choices.get(option);
    if (link) {
      cancel();
      toggle(false);
      suggested(normalize(link.textContent ?? ""), choice?.source);
      link.click();
      return;
    }
    choice?.source.choose?.(choice.item, chooseContext(choice.source));
  }

  /**
   * Handles the combobox keys: arrows move through every option and wrap, Home/End jump while the list is open, Enter chooses the active
   * option (else the form submits as typed), Escape closes the list and then clears the text, Tab closes.
   * @param event The key event.
   */
  function onKey(event: KeyboardEvent) {
    if (event.isComposing) return;
    const all = options();
    const open = !listbox.hidden;
    switch (event.key) {
      case "ArrowDown":
      case "ArrowUp": {
        if (all.length === 0) return;
        event.preventDefault();
        const down = event.key === "ArrowDown";
        active = !open || active < 0 ? (down ? 0 : all.length - 1) : (active + (down ? 1 : all.length - 1)) % all.length;
        if (open) sync();
        else toggle(true);
        return;
      }
      case "Home":
      case "End":
        if (!open || all.length === 0) return;
        event.preventDefault();
        active = event.key === "Home" ? 0 : all.length - 1;
        sync();
        return;
      case "Enter":
        if (open && active >= 0) {
          event.preventDefault();
          choose(all[active]);
        } else {
          cancel();
          toggle(false);
        }
        return;
      case "Escape":
        if (open) {
          event.preventDefault();
          cancel();
          toggle(false);
        } else if (input.value !== "") {
          event.preventDefault();
          cancel();
          input.value = "";
        }
        return;
      case "Tab":
        cancel();
        toggle(false);
    }
  }

  /**
   * On every submit: hands the text to the sources that keep it, and replaces the hidden tracking fields with the tracker's submit step so
   * the search page continues the box's search. Without a tracker the submit carries no tracking field.
   */
  function onSubmit() {
    cancel();
    toggle(false);
    const text = normalize(input.value);
    for (const source of sources) source.onSubmit?.(text);
    cache.clear();
    // Tracking fields already in the form (the markup's own or an earlier submit's) would send a stale step.
    fields.splice(0);
    for (const field of form.querySelectorAll("input") as NodeListOf<HTMLInputElement>) {
      if (field.type === "hidden" && ["sid", "seq", "submit"].includes(field.name)) field.remove();
    }
    const step = tracker?.beforeSend(input.value, true);
    if (!step) return;
    for (const [name, value] of [["sid", step.searchId], ["seq", String(step.sequence)], ["submit", "1"]]) {
      const field = document.createElement("input") as HTMLInputElement;
      field.type = "hidden";
      field.name = name;
      field.value = value;
      form.append(field);
      fields.push(field);
    }
  }

  const signal = listeners.signal;
  input.addEventListener("input", (event) => {
    if (!(event as InputEvent).isComposing) update(delayMs);
  }, { signal });
  input.addEventListener("compositionend", () => update(delayMs), { signal });
  // Sources listed from 0 characters (recent searches) open on focus; a box with text waits for a change, so focus records nothing.
  input.addEventListener("focus", () => {
    if (normalize(input.value) === "") update(0);
  }, { signal });
  input.addEventListener("keydown", onKey, { signal });
  input.addEventListener("blur", () => {
    cancel();
    toggle(false);
  }, { signal });
  listbox.addEventListener("pointerdown", (event: PointerEvent) => {
    const option = (event.target as Element | null)?.closest?.('[role="option"]');
    if (!option) return;
    // Keeps focus in the input, so blur does not close the list before the choice is made.
    event.preventDefault();
    // A link's own click follows it and records it; choosing it here as well would send a second beacon.
    if (!option.querySelector("a[href]")) choose(option);
  }, { signal });
  form.addEventListener("submit", onSubmit, { signal });

  return {
    close() {
      cancel();
      toggle(false);
    },
    destroy() {
      listeners.abort();
      cancel();
      for (const field of fields.splice(0)) field.remove();
      listbox.replaceChildren();
      toggle(false);
    },
  };
}

/**
 * A source of query suggestions from the Suite's suggest endpoint. Choosing one submits it. Its requests carry no tracking, and the box's page
 * language as `lang`.
 * @param options The endpoint, the index it suggests from,
 *   the most suggestions listed (default 4), and source members to override (`name` "suggestions", `label` (default the string
 *   `Autocomplete.Suggestions`), `render`, `minLength`).
 */
export function suggestionsSource({ url, index, max = 4, ...source }: { url: string, index: string, max?: number } & Partial<AutocompleteSource>): AutocompleteSource {
  return {
    name: "suggestions",
    label: (strings) => strings.text("Autocomplete.Suggestions"),
    fetch: async (q, { signal, lang }) => (await fetchSuggestions(url, index, q, { signal, lang })).slice(0, max),
    render: (text) => text,
    choose: (text, { submit }) => submit(text as string),
    ...source,
  };
}

/**
 * Whether a response comes from a search the server records (it has a search ID and sequence).
 * @param response The endpoint's JSON.
 */
const isTracked = (response: any): boolean => typeof response?.searchId === "string" && response.searchId !== "" && Number.isInteger(response.sequence);

/**
 * A source of hits from a type-ahead search endpoint (`UseTypeAhead`). Each request carries the box's `sid` and `seq` when tracked, and its page language as `lang`. A hit
 * renders through the renderer of its `type`, else `render`, with a `link` that carries the result reference and click attributes; the
 * group is marked for the click script, so a click on a preview (by mouse, or by Enter, which clicks the link) records once. With `groups`,
 * one response is split into several groups by hit type (positions stay the server's; every group is marked); hits of other types go to
 * the source's own group, listed last. When the response has no hits but a Did you mean, that is the one option, in a group without a
 * heading: a link to the form's action with `q` and `dym`, whose text is the string `DidYouMean` with the correction highlighted. After a 429 the source fails without a request (the other sources still list)
 * until the answer's Retry-After passes, for every type-ahead endpoint of the origin.
 * @param options
 *   The endpoint, renderers by content type and the default renderer, the most hits listed (default all), the groups by content type, and
 *   source members to override (`name` "items", `label` (default the string `Autocomplete.Results`), `minLength`). The Did you mean group
 *   has no visible heading; its accessible name is the string `Autocomplete.DidYouMeanLabel`.
 */
export function typeAheadSource({ endpoint, renderers = {}, render, max, groups = [], ...overrides }: {
  endpoint: string,
  renderers?: Record<string, (hit: any, context: RenderContext & { link: (url?: unknown) => HTMLAnchorElement | null, response: any }) => Node | null>,
  render?: (hit: any, context: RenderContext & { link: (url?: unknown) => HTMLAnchorElement | null, response: any }) => Node | null,
  max?: number,
  groups?: { name: string, label: GroupLabel, types: string[] }[],
} & Partial<Omit<AutocompleteSource, "render">>): AutocompleteSource {
  const source: AutocompleteSource = {
    name: "items",
    label: (strings) => strings.text("Autocomplete.Results"),
    /**
     * Requests the hits of a text.
     * @param q The text. @param context The fetch context.
     * @throws {Error} On a non-2xx answer or an unavailable search, and without a request while the endpoint waits after a 429.
     */
    async fetch(q: string, { signal, tracking, lang }: FetchContext): Promise<{ hit?: any, didYouMean?: string, dym?: string | null, response: any }[]> {
      // Checked before the tracking step, so a text that is never sent takes no step.
      if (isBackingOff(endpoint, "typeahead")) throw new Error("Lucene Suite type-ahead: waiting after HTTP 429.");
      const step = await tracking();
      const url = editQuery(endpoint, (params) => {
        params.set("q", q);
        if (step) {
          params.set("sid", step.searchId);
          params.set("seq", String(step.sequence));
        }
        // The endpoint shows the hits of the page's language on an index with several languages.
        if (lang) params.set("lang", lang);
      });
      const answer = await fetch(url, { signal, headers: { Accept: "application/json" } });
      if (answer.status === 429) noteRateLimit(url, answer);
      if (!answer.ok) throw new Error(`Lucene Suite type-ahead: HTTP ${answer.status}`);
      const response = await answer.json();
      if (response?.status === "notSearched") return [];
      if (response?.status !== "ok") throw new Error("Lucene Suite type-ahead: the search is unavailable.");
      const hits = Array.isArray(response.hits) ? response.hits : [];
      if (hits.length === 0 && typeof response.didYouMean?.text === "string") {
        // dym credits the recorded search that offered the correction.
        const dym = new URLSearchParams(typeof response.didYouMean.query === "string" ? response.didYouMean.query : "").get("dym");
        return [{ didYouMean: response.didYouMean.text, dym: isSearchId(dym) ? dym : null, response }];
      }
      return hits.slice(0, max).map((hit: unknown) => ({ hit, response }));
    },
    /**
     * Renders a hit through its renderer, or the Did you mean link.
     * @param item The item. @param context The render context.
     */
    render(item: any, context: RenderContext): Node | null {
      const { document, group, form, events, strings } = context;
      if (typeof item.didYouMean === "string") {
        const link = document.createElement("a");
        link.className = "lucene-suite-autocomplete__did-you-mean";
        link.setAttribute("href", editQuery(form.action, (params) => {
          for (const key of [...params.keys()]) params.delete(key);
          params.set("q", item.didYouMean);
          if (item.dym) params.set("dym", item.dym);
        }));
        const mark = document.createElement("mark");
        mark.textContent = item.didYouMean;
        link.append(strings.node("DidYouMean", { suggestion: item.didYouMean }, { suggestion: mark }));
        return link;
      }
      const { hit, response } = item;
      const renderer = Object.hasOwn(renderers, hit?.type) ? renderers[hit.type] : render;
      if (typeof renderer !== "function") return null;
      const content = renderer(hit, { ...context, response, link: (url = hit?.data?.url) => hitLink(hit, document, url) });
      if (content && isTracked(response)) {
        // The click script records clicks on tracked links inside this group, as in a hits list.
        group.setAttribute("data-lucene-suite-results", "");
        if (events) group.setAttribute("data-lucene-suite-events", events);
        group.setAttribute("data-lucene-suite-search", response.searchId);
        group.setAttribute("data-lucene-suite-sequence", String(response.sequence));
        if (typeof response.query === "string" && response.query !== "") group.setAttribute("data-lucene-suite-query", response.query);
      }
      return content;
    },
    /**
     * The group of an item: the Did you mean group, the group listing the hit's type, or none (the source's own group).
     * @param item The item.
     */
    groupOf: (item: any): string | undefined => (typeof item.didYouMean === "string" ? `${source.name}.did-you-mean`
      : groups.find((group) => group.types.includes(item.hit?.type))?.name),
    ...overrides,
  };
  source.groups = [...groups.map(({ name, label }) => ({ name, label })), { name: `${source.name}.did-you-mean`, label: (strings) => strings.text("Autocomplete.DidYouMeanLabel"), heading: false }];
  return source;
}

/**
 * The recent searches stored under a key.
 * @param key The storage key.
 * @returns Newest first; empty when storage is unavailable, throws or holds something other than a list.
 */
function readRecent(key: string): string[] {
  try {
    const list = JSON.parse(globalThis.localStorage.getItem(key) ?? "[]");
    return Array.isArray(list) ? list.filter((text) => typeof text === "string" && text !== "") : [];
  } catch {
    return [];
  }
}

/**
 * A source of the visitor's recent searches, kept in `localStorage` on the device and never sent anywhere. Listed from 0 characters (on
 * focus) and filtered by prefix as the visitor types; choosing one submits it. Every submit of the form saves its text (at most 100
 * characters, case-insensitive duplicates removed, newest first, at most `max`). Storage that is unavailable or holds something else
 * counts as empty. The box touches storage only through this source.
 * @param options The storage key (default
 *   "lucene-suite.recent"), the most texts kept and listed (default 5), the text of a last option that clears the list (none without it),
 *   and source members to override (`name` "recent", `label` (default the string `Autocomplete.Recent`), `render` for the texts). After
 *   clearing, the string `Autocomplete.RecentCleared` is announced.
 */
export function recentSearchesSource({ key = RECENT_KEY, max = 5, clearLabel, render = (text) => text, ...source }: { key?: string, max?: number, clearLabel?: string } & Partial<AutocompleteSource> = {}): AutocompleteSource {
  return {
    name: "recent",
    label: (strings) => strings.text("Autocomplete.Recent"),
    minLength: 0,
    fetch(q) {
      const prefix = q.toLowerCase();
      const list = readRecent(key).filter((text) => text.toLowerCase().startsWith(prefix)).slice(0, max);
      return clearLabel && list.length > 0 ? [...list, CLEAR] : list;
    },
    render(item, context) {
      if (item !== CLEAR) return render(item, context);
      context.option.className = "lucene-suite-autocomplete__clear";
      return clearLabel as string;
    },
    choose(item, { submit, refresh, strings }) {
      if (item !== CLEAR) {
        submit(item as string);
        return;
      }
      clearRecentSearches(key);
      refresh(strings.text("Autocomplete.RecentCleared"));
    },
    onSubmit(text) {
      const saved = text.slice(0, MAX_INPUT_LENGTH);
      if (saved === "") return;
      const list = [saved, ...readRecent(key).filter((other) => other.toLowerCase() !== saved.toLowerCase())].slice(0, max);
      try {
        globalThis.localStorage.setItem(key, JSON.stringify(list));
      } catch {
        // Storage disabled or full: the search still submits, it is just not remembered.
      }
    },
    ...source,
  };
}

/**
 * Removes the visitor's recent searches from this device.
 * @param key The storage key (default "lucene-suite.recent").
 */
export function clearRecentSearches(key: string = RECENT_KEY) {
  try {
    globalThis.localStorage.removeItem(key);
  } catch {
    // Storage disabled: there is nothing stored to remove.
  }
}
