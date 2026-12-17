// What the Suite's tuning did to a search, from the search endpoint's `rules`: the rule banner, the words synonyms added and the stopwords
// removed. Shared by the JavaScript search page's summary and the tag-helpers page's rule-output plugin; built as text through DOM APIs.
import { el } from "./heartwood-cards.js";

/**
 * The banner of a search: the "banner" text of the first fired rule whose custom data is an object with a non-blank string "banner".
 * @param {any} rules The response's `rules`, or null.
 * @returns {string | null} The banner text (shown as text, never as HTML), or null for none.
 */
export function bannerOf(rules) {
  for (const item of Array.isArray(rules?.data) ? rules.data : []) {
    const data = item?.data;
    if (data && typeof data === "object" && !Array.isArray(data) && typeof data.banner === "string" && data.banner.trim() !== "") return data.banner;
  }
  return null;
}

/**
 * The rule output of a search: the banner as a note, then "Also searched: …" and "Ignored: …" lines, each only when there is something to say.
 * @param {Document} document Creates the elements.
 * @param {any} rules The response's `rules`, or null (a search that did not run).
 * @returns {HTMLElement[]} The elements, in display order; empty when the rules say nothing.
 */
export function ruleOutput(document, rules) {
  const output = [];
  const banner = bannerOf(rules);
  if (banner) {
    const note = el(document, "p", "hw-banner", banner);
    note.setAttribute("role", "note");
    output.push(note);
  }
  const synonyms = rules?.synonyms ?? [];
  const stopwords = rules?.stopwords ?? [];
  if (synonyms.length > 0) output.push(el(document, "p", "hw-results__note", `Also searched: ${synonyms.join(", ")}`));
  if (stopwords.length > 0) output.push(el(document, "p", "hw-results__note", `Ignored: ${stopwords.join(", ")}`));
  return output;
}
