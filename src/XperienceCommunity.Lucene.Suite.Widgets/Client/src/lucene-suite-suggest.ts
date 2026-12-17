// Lucene Suite search suggestions: an ARIA 1.2 combobox over the suggest endpoint. Suggestions are untrusted text: textContent only. The
// announcement comes from lucene-suite-text.js, in the form's language.
import { pageLanguage } from "./lucene-suite.ts";
import { createText, type Translations } from "./lucene-suite-text.ts";

/** Longest input the endpoint accepts (ISuiteSuggestions.MaxInputLength). */
export const MAX_INPUT_LENGTH = 100;

/** Texts whose suggestions are kept per box. */
const CACHE_SIZE = 50;

/** Wait after a 429 before the next request, in milliseconds. */
const BACKOFF_MS = 30000;

/**
 * Fetches suggestions for q from the suggest endpoint.
 * @param url Endpoint URL, e.g. "/lucenesuite/suggest".
 * @param index Index name (must be in SuggestionIndexes).
 * @param q What the visitor typed.
 * @param options `signal` aborts the request; `lang` is the page's language tag (see `pageLanguage`), sent as `lang` when not empty, so an
 *   index with several languages suggests what visitors searched in that language.
 * @throws {Error & { status?: number }} On a non-2xx answer (status set) or a network error / abort.
 */
export async function fetchSuggestions(url: string, index: string, q: string, { signal, lang }: { signal?: AbortSignal, lang?: string } = {}): Promise<string[]> {
  const sep = url.includes("?") ? "&" : "?";
  const language = lang ? `&lang=${encodeURIComponent(lang)}` : "";
  const response = await fetch(`${url}${sep}index=${encodeURIComponent(index)}&q=${encodeURIComponent(q)}${language}`, { signal, headers: { Accept: "application/json" } });
  if (!response.ok) throw Object.assign(new Error(`Suggest request failed: ${response.status}`), { status: response.status });
  const body = await response.json();
  return Array.isArray(body) ? body.filter((s) => typeof s === "string") : [];
}

/** "none": let the browser handle the key; "submit": Enter without an active option, let the form submit as typed. */
export type SuggestAction =
  { type: "none" } | { type: "move" } | { type: "close" } | { type: "clear" } | { type: "submit" } | { type: "select", value: string };

/**
 * The keyboard/selection state of one combobox, without DOM.
 */
export function createSuggestState(): {
  readonly items: string[], readonly active: number, readonly open: boolean,
  setItems(items: string[]): void, close(): void, key(key: string): SuggestAction, pick(index: number): SuggestAction,
} {
  let items: string[] = [];
  let active = -1;
  let open = false;
  const close = () => { open = false; active = -1; };
  const pick = (index: number): SuggestAction => {
    const value = items[index];
    if (value === undefined) return { type: "none" };
    close();
    return { type: "select", value };
  };
  return {
    get items() { return items; },
    get active() { return active; },
    get open() { return open; },
    setItems(next) { items = next; active = -1; open = next.length > 0; },
    close,
    pick,
    key(key) {
      const n = items.length;
      switch (key) {
        case "ArrowDown":
        case "ArrowUp": {
          if (n === 0) return { type: "none" };
          const down = key === "ArrowDown";
          active = !open || active < 0 ? (down ? 0 : n - 1) : (active + (down ? 1 : n - 1)) % n;
          open = true;
          return { type: "move" };
        }
        case "Enter":
          return open && active >= 0 ? pick(active) : { type: "submit" };
        case "Escape":
          if (open) { close(); return { type: "close" }; }
          return { type: "clear" };
        case "Tab":
          close();
          return { type: "none" };
        default:
          return { type: "none" };
      }
    },
  };
}

/** Trims a query and collapses its whitespace. */
const normalize = (q: string) => q.trim().replace(/\s+/g, " ");

/** Whether a failed request was already logged on this page. */
let warned = false;

/** Number of list boxes given an ID. */
let ids = 0;

/**
 * Appends text to parent with the first word-start match of q wrapped in a mark element; text nodes only.
 */
function appendHighlighted(parent: Element, text: string, q: string) {
  const doc = parent.ownerDocument as Document;
  const lower = text.toLowerCase();
  const needle = q.toLowerCase();
  // Lower-casing can change the length of some characters; highlight only when offsets still line up.
  let at = lower.length === text.length && needle.length > 0 ? (lower.startsWith(needle) ? 0 : lower.indexOf(" " + needle)) : -1;
  if (at > 0) at += 1;
  if (at < 0) {
    parent.appendChild(doc.createTextNode(text));
    return;
  }
  if (at > 0) parent.appendChild(doc.createTextNode(text.slice(0, at)));
  const mark = doc.createElement("mark");
  mark.setAttribute("class", "lucene-suite-suggest__match");
  mark.textContent = text.slice(at, at + needle.length);
  parent.appendChild(mark);
  if (at + needle.length < text.length) parent.appendChild(doc.createTextNode(text.slice(at + needle.length)));
}

/** The options of `enhanceSearchBox`. */
export type EnhanceOptions = {
  /** Quiet time before a request (default 150). */
  delayMs?: number;
  /** Shortest input that requests (default: data-lucene-suite-min-length, else 2). */
  minLength?: number;
  /** Endpoint (default: data-lucene-suite-suggest). */
  url?: string;
  /** Index (default: data-lucene-suite-index). */
  index?: string;
  fetcher?: typeof fetchSuggestions;
  now?: () => number;
  setTimeout?: (fn: () => void, ms: number) => unknown;
  clearTimeout?: (handle: unknown) => void;
  /** The box's visitor strings by language, ahead of the form's `data-lucene-suite-strings` and the shipped English. */
  translations?: Translations;
};

/**
 * Turns a search form into an ARIA 1.2 combobox. The form must contain the search input
 * (input[type="search"] or input[name="q"]), an empty [role="listbox"] and a [role="status"] element.
 * @returns Whether the form was enhanced (false when the markup, URL or index is missing).
 */
export function enhanceSearchBox(form: HTMLFormElement, options: EnhanceOptions = {}): boolean {
  // Typed as present: the check below returns for a form that lacks one.
  const input = form.querySelector('input[type="search"], input[name="q"]') as HTMLInputElement;
  const listbox = form.querySelector('[role="listbox"]') as HTMLElement;
  const status = form.querySelector('[role="status"]') as HTMLElement;
  const url = (options.url ?? form.getAttribute("data-lucene-suite-suggest")) as string;
  const index = (options.index ?? form.getAttribute("data-lucene-suite-index")) as string;
  if (!input || !listbox || !status || !url || !index) return false;

  const doc = form.ownerDocument as Document;
  const strings = createText(form, options.translations);
  const delayMs = options.delayMs ?? 150;
  const attrMin = Number.parseInt(form.getAttribute("data-lucene-suite-min-length") ?? "", 10);
  const minLength = options.minLength ?? (attrMin > 0 ? attrMin : 2);
  const fetcher = options.fetcher ?? fetchSuggestions;
  const now = options.now ?? (() => Date.now());
  const schedule = options.setTimeout ?? ((fn, ms) => setTimeout(fn, ms));
  const unschedule = options.clearTimeout ?? ((handle) => clearTimeout(handle as number));

  const state = createSuggestState();
  const cache: Map<string, string[]> = new Map();
  let timer: unknown = null;
  let controller: AbortController | null = null;
  let seq = 0;
  let backoffUntil = 0;
  let composing = false;

  if (!listbox.id) listbox.id = (input.id || `lucene-suite-suggest-${++ids}`) + "-listbox";
  input.setAttribute("role", "combobox");
  input.setAttribute("aria-autocomplete", "list");
  input.setAttribute("aria-expanded", "false");
  input.setAttribute("aria-controls", listbox.id);
  listbox.hidden = true;

  /** Cancels the pending and in-flight request; late answers are ignored. */
  function cancel() {
    if (timer !== null) unschedule(timer);
    timer = null;
    controller?.abort();
    controller = null;
    seq++;
  }

  /** Shows the state in the markup: the active option, the list's visibility and the input's ARIA attributes. */
  function sync() {
    const children = listbox.children;
    for (let i = 0; i < children.length; i++) children[i].setAttribute("aria-selected", String(i === state.active));
    const active = state.active >= 0 ? children[state.active] : null;
    if (active) {
      input.setAttribute("aria-activedescendant", active.id);
      active.scrollIntoView?.({ block: "nearest" });
    } else {
      input.removeAttribute("aria-activedescendant");
    }
    listbox.hidden = !state.open;
    input.setAttribute("aria-expanded", String(state.open));
  }

  /** Lists the suggestions for q and announces their count. */
  function render(items: string[], q: string) {
    state.setItems(items);
    listbox.textContent = "";
    items.forEach((text, i) => {
      const option = doc.createElement("li");
      option.id = `${listbox.id}-${i}`;
      option.setAttribute("role", "option");
      option.setAttribute("class", "lucene-suite-suggest__option");
      appendHighlighted(option, text, q);
      listbox.appendChild(option);
    });
    status.textContent = items.length === 0 ? "" : strings.text("Suggestions.Available", { count: items.length });
    sync();
  }

  /** Closes the list. */
  function hide() {
    state.close();
    sync();
  }

  /** Lists the suggestions for the input's text: from the cache, or after the quiet time from the endpoint. */
  function update() {
    const q = normalize(input.value);
    const key = q.toLowerCase();
    cancel();
    if (q.length < minLength || q.length > MAX_INPUT_LENGTH || now() < backoffUntil) {
      render([], q);
      return;
    }
    const cached = cache.get(key);
    if (cached) {
      render(cached, q);
      return;
    }
    const mine = seq;
    timer = schedule(() => {
      timer = null;
      controller = typeof AbortController === "undefined" ? null : new AbortController();
      // The form's language picks the suggestions of that language on an index with several.
      fetcher(url, index, q, { signal: controller?.signal, lang: pageLanguage(form) }).then(
        (items) => {
          if (mine !== seq) return;
          if (cache.size >= CACHE_SIZE) cache.delete(cache.keys().next().value as string);
          cache.set(key, items);
          render(items, q);
        },
        (error) => {
          if (mine !== seq) return;
          if (error?.status === 429) backoffUntil = now() + BACKOFF_MS;
          if (!warned && error?.name !== "AbortError") {
            warned = true;
            console.warn("Lucene Suite suggestions unavailable:", error);
          }
          render([], q);
        });
    }, delayMs);
  }

  /**
   * Puts a picked suggestion in the box, dispatches a bubbling `lucene-suite:suggestion` event on the form (detail `{ text, source:
   * "suggest" }`), then submits the form.
   * @param value The suggestion.
   */
  function choose(value: string) {
    cancel();
    input.value = value;
    hide();
    form.dispatchEvent(new CustomEvent("lucene-suite:suggestion", { bubbles: true, detail: { text: value, source: "suggest" } }));
    if (typeof form.requestSubmit === "function") form.requestSubmit();
    else form.submit();
  }

  input.addEventListener("compositionstart", () => { composing = true; });
  input.addEventListener("compositionend", () => { composing = false; update(); });
  input.addEventListener("input", (event) => {
    if (!composing && !(event as InputEvent).isComposing) update();
  });
  input.addEventListener("keydown", (event: KeyboardEvent) => {
    if (event.isComposing || composing) return;
    const action = state.key(event.key);
    switch (action.type) {
      case "move":
        event.preventDefault();
        sync();
        break;
      case "select":
        event.preventDefault();
        choose(action.value);
        break;
      case "close":
        event.preventDefault();
        cancel();
        sync();
        break;
      case "clear":
        if (input.value === "") break;
        event.preventDefault();
        cancel();
        input.value = "";
        render([], "");
        break;
      case "submit":
        cancel();
        hide();
        break;
      default:
        if (event.key === "Tab") sync();
    }
  });
  input.addEventListener("blur", () => { cancel(); hide(); });
  listbox.addEventListener("pointerdown", (event: PointerEvent) => {
    const target = event.target as Element | null;
    const option = target?.closest?.('[role="option"]');
    if (!option) return;
    // Keeps focus in the input, so blur does not close the list before the choice is made.
    event.preventDefault();
    const action = state.pick(Array.prototype.indexOf.call(listbox.children, option));
    if (action.type === "select") choose(action.value);
  });
  return true;
}

/** Key on globalThis of the forms already enhanced, shared by every copy of this module on the page. */
const ENHANCED = Symbol.for("XperienceCommunity.LuceneSuite.suggest.v1");

// A page can load this module twice (a tag with a version suffix, and an import from another module); sharing the set makes the second
// copy skip forms the first enhanced, so a keystroke sends one request.
const enhanced: WeakSet<Element> = (globalThis as any)[ENHANCED] ??= new WeakSet();

/** Enhances every form[data-lucene-suite-suggest] on the page once, with the strings each form carries; a no-op without a DOM. */
export function autoInit() {
  if (typeof document === "undefined") return;
  const run = () => {
    for (const form of document.querySelectorAll("form[data-lucene-suite-suggest]")) {
      if (!enhanced.has(form) && enhanceSearchBox(form as HTMLFormElement)) enhanced.add(form);
    }
  };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", run, { once: true });
  else run();
}

if (typeof document !== "undefined") autoInit();
