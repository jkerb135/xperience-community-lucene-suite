// A site's TypeScript against the shipped typings. Checked by the TypeScript compiler (typings.test.ts), never run; each line
// under @ts-expect-error must be an error.
import { createAutocomplete, recentSearchesSource, typeAheadSource, type AutocompleteSource, type Translations } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js";
import { createHitsPlugin, type HitRenderer } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { clickPayload } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-results.js";
import { definePlugin, start, type SearchView } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { enhanceSearchBox } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js";
import { createText } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-text.js";
import { createSearchTracker, osa } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";

const form = document.querySelector("form")!;
const translations: Translations = { de: { "DidYouMean": ({ suggestion }) => `Meinten Sie ${suggestion.trim()}?` } };
const card: HitRenderer = (hit, { link }) => link(hit.data.url);

const pages: AutocompleteSource = { name: "pages", label: (strings) => strings.text("Autocomplete.Results"), fetch: (q, { signal }) => (signal.aborted ? [] : [q]), render: (text) => text };
createAutocomplete(form, { sources: [pages, recentSearchesSource({ max: 3 }), typeAheadSource({ endpoint: "/api/search", render: (hit, { link }) => link(hit.data.url) })], translations }).close();
enhanceSearchBox(form, { translations, delayMs: 100 });
definePlugin("cards", createHitsPlugin({ render: card, empty: (view: SearchView) => view.state.q }));
createText(form, translations).node("DidYouMean", { suggestion: "oak" }).textContent;
start(form).on("afterSearch", (view: SearchView) => view.status === "ok");
clickPayload(form)?.position.toFixed();
osa("oak", "aok").toFixed();

// @ts-expect-error A source without a fetch function.
createAutocomplete(form, { sources: [{ name: "pages", label: "Pages", render: () => null }] });
// @ts-expect-error A hook the store does not have.
start(form).on("search", () => {});
// @ts-expect-error A key the Suite does not have.
createText(form).text("Autocomplete.Recents");
// @ts-expect-error Settings without the typo lengths.
createSearchTracker({ textChangeTimeoutMs: 1, deepBackspaceRatio: 0.5 });
