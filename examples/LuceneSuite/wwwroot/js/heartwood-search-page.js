// The JavaScript search interface: plugins for the Suite's search core, which reads the search from the URL, sends it to the store's
// search endpoint, records it and keeps history in step. These plugins only render the response, as text through DOM APIs.
// The search box also offers past searches in a native datalist filled with the Suite's fetchSuggestions.
import { pageLanguage } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";
import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { fetchSuggestions, MAX_INPUT_LENGTH } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js";
import { articleCard, el, PRODUCT_TYPE, productCard } from "./heartwood-cards.js";
import { ruleOutput } from "./heartwood-rule-output.js";

/** Shortest input that asks for suggestions. */
const SUGGEST_MIN_LENGTH = 2;

/** Most past searches offered. */
const SUGGEST_MAX = 5;

/** Identifier of the Suite's facet filter type: its filters render as toggle links. */
const FACET = "XperienceCommunity.LuceneSuite.Facet";

/** Identifier of the Suite's sort filter type: its value is an order, not a filter, so the filters summary leaves it out. */
const SORT = "XperienceCommunity.LuceneSuite.Sort";

/** Filter types whose choices are the store's presets, rendered in the filter's element: the Suite's range filter (price) and the year filter. */
const PRESET_TYPES = ["XperienceCommunity.LuceneSuite.Range", "Heartwood.Year"];

/** @type {WeakMap<Element, { label: string, value: string }[]>} The presets each preset filter element held in its markup, read when it binds. */
const presets = new WeakMap();

/** Messages of the statuses without results. */
const STATUS_TEXT = /** @type {Record<string, string>} */ ({
  notSearched: "Search the shop and the journal.",
  invalid: "This search could not be run. Try different words or remove some filters.",
  unavailable: "Search is unavailable right now. Please try again later.",
});

/**
 * The page links to show: the pages within two of the current one.
 * @param {number} page The current 1-based page.
 * @param {number} totalPages Pages of the search.
 * @returns {number[]} Page numbers in order; empty when there are none.
 */
export const pageWindow = (page, totalPages) =>
  Array.from({ length: Math.max(0, totalPages) }, (_, i) => i + 1).filter((candidate) => Math.abs(candidate - page) <= 2);

/**
 * A filter's values with one value toggled.
 * @param {string[] | undefined} values The selected values.
 * @param {string} value The value to add or remove.
 * @returns {string[]} New values.
 */
export const toggled = (values = [], value) => (values.includes(value) ? values.filter((v) => v !== value) : [...values, value]);

/**
 * Whether the page shows a filter of the response: an active, visible facet with choices, or an active, visible preset filter.
 * @param {any} filter The response's filter entry, or undefined.
 * @returns {boolean}
 */
export const shows = (filter) => Boolean(filter?.active && filter.visible
  && (filter.identifier === FACET ? filter.options?.length > 0 : PRESET_TYPES.includes(filter.identifier)));

/**
 * A preset filter's values after choosing a preset: the preset alone, or none when it was already chosen.
 * @param {string[] | undefined} values The selected values.
 * @param {string} value The preset's value.
 * @returns {string[]} New values.
 */
export const presetValues = (values = [], value) => (values.includes(value) ? [] : [value]);

/**
 * The filters summary text in the server's format: the label alone, or "label (count selected)" once values are selected.
 * @param {string} label The filters label in the page's language.
 * @param {string} selectedWord The word for selected values in the page's language.
 * @param {number} count Selected filter values.
 * @returns {string}
 */
export const summaryText = (label, selectedWord, count) => (count > 0 ? `${label} (${count} ${selectedWord})` : label);

/**
 * The number of applied filter values the filters summary counts, as the server pages count them: every declared filter's values except the sort's.
 * @param {Record<string, string[]>} filters The search state's values by filter name.
 * @param {any[]} entries The response's filter entries, which name each filter's type.
 * @returns {number}
 */
export const selectedCount = (filters, entries) =>
  entries.filter((entry) => entry?.identifier !== SORT).reduce((sum, entry) => sum + (filters[entry?.name]?.length ?? 0), 0);

/**
 * A link to another state of the search: a real href for new tabs, and a plain click that the store handles without navigating.
 * @param {string} href The page URL of the state, from `store.url`.
 * @param {string} text The link text.
 * @param {() => void} activate Changes the store's state.
 * @param {string} [focusKey] Names the link within its root, so the Suite's core can focus the link that replaces it after a render.
 * @returns {HTMLAnchorElement}
 */
function stateLink(href, text, activate, focusKey) {
  const link = /** @type {HTMLAnchorElement} */ (el(document, "a", "", text));
  link.href = href;
  link.rel = "nofollow";
  if (focusKey) link.setAttribute("data-lucene-suite-focus", focusKey);
  link.addEventListener("click", (event) => {
    // Modified clicks open the URL in a new tab as usual; the page there searches the URL on load.
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0) return;
    event.preventDefault();
    activate();
  });
  return link;
}

// The search box shows the searched text, also after Back and Forward.
definePlugin("heartwood-query", {
  render(element, view) {
    /** @type {HTMLInputElement} */ (element).value = view.state.q;
  },
});

// The message of a search without results: not searched yet, invalid or unavailable.
definePlugin("heartwood-status", {
  render(element, view) {
    if (view.status === "loading") return;
    const text = STATUS_TEXT[view.status];
    // Never hidden: an empty live region has to be in the page before its text for screen readers to announce it.
    element.className = !text ? "" : view.status === "notSearched" ? "hw-empty" : "hw-results__status";
    element.textContent = text ?? "";
  },
});

// The filters disclosure: hidden without a search's filter choices; its summary counts the selected filter values, the sort's left out.
definePlugin("heartwood-filters", {
  render(element, view) {
    if (view.status === "loading") return;
    const filters = /** @type {any[]} */ ((view.status === "ok" && view.response.filters) || []);
    /** @type {HTMLElement} */ (element).hidden = !filters.some(shows);
    const selected = selectedCount(view.state.filters, filters);
    // The words come from the summary's data attributes, which the server renders from the Suite strings in the page's language.
    const summary = /** @type {HTMLElement | null} */ (element.querySelector("summary"));
    if (summary) summary.textContent = summaryText(summary.dataset.label ?? "", summary.dataset.selected ?? "", selected);
  },
});

// Every facet filter of the search (section, brand): its values with counts, each a link that toggles it.
definePlugin(FACET, {
  render(element, view, store) {
    if (view.status === "loading") return;
    const filter = view.filter;
    const section = /** @type {HTMLElement} */ (element);
    section.replaceChildren();
    section.hidden = !(view.status === "ok" && shows(filter));
    if (section.hidden) return;
    const list = el(document, "ul", "lucene-suite-facets__list");
    for (const option of filter.options) {
      const values = toggled(view.state.filters[filter.name], option.value);
      const link = stateLink(store.url({ ...view.state, page: 1, filters: { ...view.state.filters, [filter.name]: values } }), "",
        () => store.refine(filter.name, values), `${filter.name}:${option.value}`);
      link.className = "lucene-suite-facets__link" + (option.selected ? " lucene-suite-facets__link--selected" : "");
      if (option.selected) link.setAttribute("aria-current", "true");
      link.append(el(document, "span", "lucene-suite-facets__label", option.label), el(document, "span", "lucene-suite-facets__count", `(${option.count ?? 0})`));
      const li = el(document, "li");
      li.append(link);
      list.append(li);
    }
    section.append(el(document, "h2", "lucene-suite-facets__title", filter.label), list);
  },
});

// The price and year filters: the store's presets (read from the element's markup when it binds), each a link that chooses it or,
// when chosen, clears it.
for (const identifier of PRESET_TYPES) {
  definePlugin(identifier, {
    mount(element) {
      presets.set(element, [...element.querySelectorAll("[data-hw-preset]")].map((preset) =>
        ({ label: preset.getAttribute("data-label") ?? "", value: preset.getAttribute("data-value") ?? "" })));
    },
    render(element, view, store) {
      if (view.status === "loading") return;
      const filter = view.filter;
      const section = /** @type {HTMLElement} */ (element);
      section.replaceChildren();
      section.hidden = !(view.status === "ok" && shows(filter));
      if (section.hidden) return;
      const selected = view.state.filters[filter.name] ?? [];
      const list = el(document, "ul", "lucene-suite-facets__list");
      for (const preset of presets.get(element) ?? []) {
        const chosen = selected.includes(preset.value);
        const values = presetValues(selected, preset.value);
        const link = stateLink(store.url({ ...view.state, page: 1, filters: { ...view.state.filters, [filter.name]: values } }), "",
          () => store.refine(filter.name, values), `${filter.name}:${preset.value}`);
        link.className = "lucene-suite-facets__link" + (chosen ? " lucene-suite-facets__link--selected" : "");
        if (chosen) link.setAttribute("aria-current", "true");
        link.append(el(document, "span", "lucene-suite-facets__label", preset.label));
        const li = el(document, "li");
        li.append(link);
        list.append(li);
      }
      section.append(el(document, "h2", "lucene-suite-facets__title", filter.label), list);
    },
  });
}

// Above the hits, in a live region: what the Suite's tuning did (rule banner, synonyms, stopwords), Did you mean, and the result count.
definePlugin("heartwood-summary", {
  render(element, view, store) {
    if (view.status === "loading") return;
    element.replaceChildren();
    if (view.status !== "ok") return;
    const response = view.response;
    element.append(...ruleOutput(document, response.rules));
    const suggestion = response.didYouMean;
    if (typeof suggestion?.text === "string") {
      const dym = el(document, "p", "hw-dym", "Did you mean ");
      dym.append(stateLink(store.url({ q: suggestion.text, page: 1, filters: {} }), suggestion.text, () => store.followDidYouMean()), "?");
      element.append(dym);
    }
    const count = response.totalHits === 1 ? "1 result" : `${response.totalHits} results`;
    element.append(el(document, "p", "hw-results__status", response.query ? `${count} for “${response.query}”` : count));
  },
});

// The hits, through the Suite's hits plugin: product cards for product pages, journal cards for the rest. The plugin builds the list and the
// links the Suite's click script records.
definePlugin("heartwood-hits", createHitsPlugin({
  renderers: { [PRODUCT_TYPE]: productCard },
  render: articleCard,
  empty: () => el(document, "p", "hw-empty", "Nothing matched. Check the spelling or use fewer words."),
  listClass: "hw-panels hw-panels--results",
}));

// Page links around the current page.
definePlugin("heartwood-pages", {
  render(element, view, store) {
    if (view.status === "loading") return;
    element.replaceChildren();
    const response = view.response;
    if (view.status !== "ok" || response.totalPages < 2) return;
    const nav = el(document, "nav", "hw-pages");
    nav.setAttribute("aria-label", "Search results pages");
    for (const page of pageWindow(response.page, response.totalPages)) {
      const link = stateLink(store.url({ ...view.state, page }), String(page), () => store.setPage(page), `page:${page}`);
      if (page === response.page) link.setAttribute("aria-current", "page");
      nav.append(link);
    }
    element.append(nav);
  },
});

/**
 * Fills the search box's datalist with past searches as the visitor types: debounced, only the latest request kept,
 * cleared on failure. Does nothing without the suggest URL (suggestions not mapped) or the datalist.
 * @param {HTMLElement} container The search root carrying data-suggest.
 */
function suggest(container) {
  const url = container.dataset.suggest;
  const input = /** @type {HTMLInputElement | null} */ (container.querySelector("input[list]"));
  const list = input?.list;
  if (!url || !input || !list) return;
  let timer = 0;
  /** @type {AbortController | null} */
  let controller = null;
  input.addEventListener("input", () => {
    clearTimeout(timer);
    controller?.abort();
    const q = input.value.trim();
    if (q.length < SUGGEST_MIN_LENGTH || q.length > MAX_INPUT_LENGTH) {
      list.replaceChildren();
      return;
    }
    const mine = (controller = new AbortController());
    timer = window.setTimeout(async () => {
      // The page's language picks the past searches of that language.
      const texts = await fetchSuggestions(url, "Heartwood", q, { signal: mine.signal, lang: pageLanguage(container) }).catch(() => []);
      if (mine.signal.aborted) return;
      // Option values are set as text, never parsed as HTML.
      list.replaceChildren(...texts.slice(0, SUGGEST_MAX).map((text) => Object.assign(document.createElement("option"), { value: text })));
    }, 150);
  });
}

const root = typeof document === "undefined" ? null : document.getElementById("hw-js-search");
if (root) suggest(root);
