// @ts-check
// A site's JavaScript against the shipped typings. Checked by the TypeScript compiler (typings.test.ts), never run: the documented
// translations type-check, and each line under @ts-expect-error must be an error, so a type that stops catching it fails the check.

/**
 * A site's own message lookup, as an i18n library provides it.
 * @param {string} key The site's key. @param {Record<string, unknown>} values The values. @returns {string}
 */
const t = (key, values) => `${key} ${JSON.stringify(values)}`;

/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations} */
export const documented = {
  de: {
    "Autocomplete.Recent": "Letzte Suchen",
    "Suggestions.Available": { one: "{count} Vorschlag verfügbar", other: "{count} Vorschläge verfügbar" },
  },
  "de-CH": { "Autocomplete.Recent": "Letzte Suchanfragen" },
  fr: { "DidYouMean": ({ suggestion }) => t("search.didYouMean", { suggestion }) },
  pl: {
    "Suggestions.Available": ({ count, formattedCount, category }) => `${formattedCount} (${count}, ${category})`,
    "Autocomplete.RecentCleared": () => document.createElement("span"),
  },
};

/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations} */
export const misspelledKey = {
  de: {
    // @ts-expect-error A key the Suite does not have.
    "Autocomplete.Recents": "Letzte Suchen",
  },
};

/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations} */
export const pluralObjectOnALabel = {
  // @ts-expect-error A plural object on a key that takes no count.
  de: { "Autocomplete.Recent": { one: "Letzte Suche", other: "Letzte Suchen" } },
};

/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations} */
export const unknownValue = {
  // @ts-expect-error A function reading a value its key does not have.
  de: { "DidYouMean": ({ count }) => `${count}` },
};

/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js").EnhanceOptions} */
export const suggestOptions = { translations: { de: { "Suggestions.Available": "{count} Vorschläge" } } };
