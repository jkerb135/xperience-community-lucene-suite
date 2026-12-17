// Header search box on the Suite's autocomplete: recent searches and past searches in the left column, Shop then Pages previews in the
// right. The Suite owns the combobox, the requests, the search tracking, the click beacons and the recent-search storage; this file only
// renders Heartwood's options.
import { createAutocomplete, recentSearchesSource, suggestionsSource, typeAheadSource } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js";
import { el, isSafeUrl, PRODUCT_TYPE } from "./heartwood-cards.js";

/**
 * A projected field as text.
 * @param {unknown} value The field's value.
 * @returns {string} The value when it is a string, else "".
 */
const text = (value) => (typeof value === "string" ? value : "");

/**
 * A query option: the completion after the typed text is wrapped in `<mark>`; heartwood.css shows the typed part bold and the completion plain.
 * @param {string} text The suggested or recent query. @param {any} context The autocomplete's render context (document, typed text, option).
 * @returns {DocumentFragment} The option's content.
 */
export function queryOption(text, { document, q, option }) {
  option.className = "hw-ac__option hw-ac__option--query";
  const plain = text.toLowerCase().startsWith(q.toLowerCase()) ? q.length : 0;
  const content = document.createDocumentFragment();
  content.append(text.slice(0, plain), el(document, "mark", "", text.slice(plain)));
  return content;
}

/**
 * The link of a preview holding its parts; a span when the hit's URL is not safe to link.
 * @param {any} context The type-ahead source's render context. @param {Node[]} parts The preview's parts.
 * @returns {HTMLElement} The link or span.
 */
function preview(context, parts) {
  const content = context.link() ?? context.document.createElement("span");
  content.className = "hw-ac__link";
  content.append(...parts);
  return content;
}

/**
 * A product preview: thumbnail, name, category and price, inside the hit's link.
 * @param {any} hit A type-ahead hit. @param {any} context The type-ahead source's render context.
 * @returns {HTMLElement | null} The preview; null when the hit has no title.
 */
export function productOption(hit, context) {
  const data = hit?.data ?? {};
  if (typeof data.title !== "string" || data.title === "") return null;
  context.option.className = "hw-ac__option hw-ac__option--product";
  const parts = [];
  if (isSafeUrl(data.image)) {
    const image = /** @type {HTMLImageElement} */ (el(context.document, "img", "hw-ac__thumb"));
    Object.assign(image, { src: data.image, alt: "", width: 64, height: 48 });
    parts.push(image);
  }
  parts.push(el(context.document, "span", "hw-ac__title", data.title), el(context.document, "span", "hw-ac__meta", text(data.category)),
    el(context.document, "span", "hw-ac__price", text(data.price)));
  return preview(context, parts);
}

/**
 * A journal or other page preview: name, summary and type, inside the hit's link.
 * @param {any} hit A type-ahead hit. @param {any} context The type-ahead source's render context.
 * @returns {HTMLElement | null} The preview; null when the hit has no title.
 */
export function pageOption(hit, context) {
  const data = hit?.data ?? {};
  if (typeof data.title !== "string" || data.title === "") return null;
  context.option.className = "hw-ac__option hw-ac__option--page";
  return preview(context, [el(context.document, "span", "hw-ac__title", data.title), el(context.document, "span", "hw-ac__summary", text(data.summary)),
    el(context.document, "span", "hw-ac__type", text(data.type))]);
}

/**
 * Heartwood's own header labels by primary language subtag. These are the store's words, not Suite strings, so they are not in the
 * `translations` option.
 * @type {Readonly<Record<string, Readonly<{ searches: string, pages: string, shop: string, clear: string }>>>}
 */
const LABELS = Object.freeze({
  en: Object.freeze({ searches: "Searches", pages: "Pages", shop: "Shop", clear: "Clear recent searches" }),
  de: Object.freeze({ searches: "Suchanfragen", pages: "Seiten", shop: "Shop", clear: "Verlauf löschen" }),
});

/**
 * The store's wording of the Suite strings the header shows, by language; a key or language left out here shows the Suite's string.
 * @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations}
 */
export const TRANSLATIONS = {
  de: {
    "Suggestions.Available": { one: "{count} Vorschlag verfügbar", other: "{count} Vorschläge verfügbar" },
    "Autocomplete.Suggestions": "Suchvorschläge",
    "Autocomplete.Results": "Ergebnisse",
    "Autocomplete.DidYouMeanLabel": "Meinten Sie",
    "Autocomplete.Recent": "Letzte Suchen",
    "Autocomplete.RecentCleared": "Letzte Suchen gelöscht",
    "DidYouMean": "Meinten Sie {suggestion}?",
  },
};

/**
 * Heartwood's header labels in a form's language: the `lang` of the form or its nearest ancestor (on the store, the page's `<html lang>`),
 * matched by its primary subtag, ignoring case.
 * @param {Element} form The header search form.
 * @returns {Readonly<{ searches: string, pages: string, shop: string, clear: string }>} The labels; English for a language the store has none for.
 */
export function headerLabels(form) {
  const primary = (form.closest("[lang]")?.getAttribute("lang") ?? "").split("-")[0].toLowerCase();
  return Object.hasOwn(LABELS, primary) ? LABELS[primary] : LABELS.en;
}

if (typeof document !== "undefined") {
  for (const form of document.querySelectorAll("form[data-hw-autocomplete]")) {
    const { hwAutocomplete, hwSuggest, hwIndex, hwEvents } = /** @type {HTMLFormElement} */ (form).dataset;
    const labels = headerLabels(form);
    createAutocomplete(/** @type {HTMLFormElement} */ (form), {
      sources: [
        recentSearchesSource({ clearLabel: labels.clear, render: queryOption }),
        ...(hwSuggest && hwIndex ? [suggestionsSource({ url: hwSuggest, index: hwIndex, label: labels.searches, render: queryOption })] : []),
        // One request: products under Shop, every other hit under Pages.
        typeAheadSource({
          endpoint: /** @type {string} */ (hwAutocomplete), label: labels.pages, groups: [{ name: "shop", label: labels.shop, types: [PRODUCT_TYPE] }],
          renderers: { [PRODUCT_TYPE]: productOption }, render: pageOption,
        }),
      ],
      columns: [["recent", "suggestions"], ["items"]],
      events: hwEvents,
      translations: TRANSLATIONS,
    });
  }
}
