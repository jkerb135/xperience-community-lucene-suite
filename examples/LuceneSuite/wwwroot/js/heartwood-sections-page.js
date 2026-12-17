// The sections search page: products and a journal section, two roots of the Suite's search core. The products root owns the URL and
// records the visitor's search; the journal root follows its text (data-lucene-suite-follow) and the core never records it. The JavaScript
// search page's plugins render the products, their filters and both sections' pages; this script adds the sort and the journal's hits.
import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { articleCard, el } from "./heartwood-cards.js";
import "./heartwood-search-page.js";

/** Identifier of the Suite's sort filter type. */
const SORT = "XperienceCommunity.LuceneSuite.Sort";

// The sort order as a select; choosing one searches again from page 1. Relevance (the empty value) clears the filter.
definePlugin(SORT, {
  render(element, view, store) {
    if (view.status === "loading") return;
    const filter = view.filter;
    const section = /** @type {HTMLElement} */ (element);
    section.replaceChildren();
    section.hidden = !(view.status === "ok" && filter?.active && filter.visible && filter.options?.length > 0);
    if (section.hidden) return;
    const id = `hw-sort-${filter.name}`;
    const label = /** @type {HTMLLabelElement} */ (el(document, "label", "lucene-suite-facets__title", filter.label));
    label.htmlFor = id;
    const select = /** @type {HTMLSelectElement} */ (el(document, "select", "hw-sort"));
    select.id = id;
    for (const option of filter.options) {
      const choice = /** @type {HTMLOptionElement} */ (el(document, "option", "", option.label));
      choice.value = option.value;
      choice.selected = option.selected;
      select.append(choice);
    }
    select.addEventListener("change", () => store.refine(filter.name, select.value || null));
    section.append(label, select);
  },
});

// The journal section's hits as journal cards; its links carry no result reference, since the section is never recorded.
definePlugin("heartwood-journal-hits", createHitsPlugin({
  render: articleCard,
  empty: () => el(document, "p", "hw-empty", "No journal articles matched."),
  listClass: "hw-panels hw-panels--section",
}));
