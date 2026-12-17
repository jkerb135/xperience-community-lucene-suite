// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-search.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

import { hitLink } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot/lucene-suite-hits.js";
import { createText } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot/lucene-suite-text.js";
import { fakeDocument, FakeElement } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/fake-dom.ts";

// The module imports the Suite's autocomplete by site path; the test drops that import (only the page start uses it) and reads the renderers.
const source = readFileSync(new URL("./heartwood-search.js", import.meta.url), "utf8")
  .replace(/^import .*lucene-suite-autocomplete\.js";$/m, "")
  .replace("./heartwood-cards.js", new URL("./heartwood-cards.js", import.meta.url).href);
const { headerLabels, pageOption, productOption, queryOption, TRANSLATIONS } = await import("data:text/javascript," + encodeURIComponent(source));

/** A render context for a hit, with the Suite's hit link and a fresh option. */
const context = (hit, q = "") => ({ document: fakeDocument, q, option: new FakeElement({ role: "option" }), link: (url = hit?.data?.url) => hitLink(hit, fakeDocument, url) });

/** The parts of a preview as [tag, class, text]. */
const parts = (content) => content.elements.map((part) => [part.tagName, part.className ?? "", part.textContent]);

test("a query option keeps the typed prefix plain, whatever its case, and marks the completion", () => {
  const prefixed = context(null, "Wal");
  const fragment = queryOption("walnut oil", prefixed);
  const other = queryOption("black walnut", context(null, "wal"));

  assert.deepEqual(fragment.children.map((node) => [node.tagName ?? "#text", node.textContent]), [["#text", "wal"], ["MARK", "nut oil"]]);
  assert.deepEqual(other.children.map((node) => node.textContent), ["", "black walnut"]);
  assert.equal(prefixed.option.className, "hw-ac__option hw-ac__option--query");
});

test("previews: a product links with its result reference and shows only a safe image; unsafe links render unlinked; untitled hits are skipped", () => {
  const tracked = { itemGuid: "1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b", position: 2, sr: "ref.2" };
  const product = { type: "Heartwood.ProductPage", ...tracked, data: { title: "Ironbark gouge", url: "/shop/gouge", image: "/img/g.jpg", category: "Tools", price: "£42" } };
  const unsafe = { type: "Heartwood.ProductPage", data: { title: "Lathe", url: "javascript:alert(1)", image: "javascript:alert(1)" } };
  const page = { type: "Heartwood.ArticlePage", data: { title: "Bowl finishing", url: "/journal/bowl", summary: "Oil or wax?", type: "Journal" } };
  const productContext = context(product);
  const link = productOption(product, productContext);
  const unlinked = productOption(unsafe, context(unsafe));
  const article = pageOption(page, context(page));

  assert.deepEqual([link.tagName, link.getAttribute("href"), productContext.option.className], ["A", "/shop/gouge?sr=ref.2", "hw-ac__option hw-ac__option--product"]);
  assert.deepEqual(parts(link), [["IMG", "hw-ac__thumb", ""], ["SPAN", "hw-ac__title", "Ironbark gouge"], ["SPAN", "hw-ac__meta", "Tools"], ["SPAN", "hw-ac__price", "£42"]]);
  assert.deepEqual([unlinked.tagName, parts(unlinked).map(([tag]) => tag)], ["SPAN", ["SPAN", "SPAN", "SPAN"]]);
  assert.deepEqual(parts(article), [["SPAN", "hw-ac__title", "Bowl finishing"], ["SPAN", "hw-ac__summary", "Oil or wax?"], ["SPAN", "hw-ac__type", "Journal"]]);
  assert.equal(productOption({ data: { url: "/x" } }, context({})), null);
});

/** The header form inside a page whose `<html lang>` is the given tag, as the layout renders it. */
const headerForm = (lang) => {
  const form = new FakeElement({ "data-hw-autocomplete": "/api/header" }, [], "form");
  new FakeElement({ lang }, [form], "html");
  return form;
};

/** What the header shows: Heartwood's labels, then the announcement for 1 and 1234 suggestions and the recent group's title. */
const header = (lang) => {
  const form = headerForm(lang);
  const strings = createText(form, TRANSLATIONS);
  return [headerLabels(form), strings.text("Suggestions.Available", { count: 1 }), strings.text("Suggestions.Available", { count: 1234 }),
    strings.text("Autocomplete.Recent")];
};

const GERMAN = [{ searches: "Suchanfragen", pages: "Seiten", shop: "Shop", clear: "Verlauf löschen" }, "1 Vorschlag verfügbar",
  "1.234 Vorschläge verfügbar", "Letzte Suchen"];
const ENGLISH = [{ searches: "Searches", pages: "Pages", shop: "Shop", clear: "Clear recent searches" }, "1 suggestion available",
  "1,234 suggestions available", "Recent searches"];

for (const [lang, expected] of [["de-DE", GERMAN], ["DE", GERMAN], ["en-US", ENGLISH]]) {
  test(`the header on a page in ${lang} shows its labels and announcements in the page's language`, () => {
    assert.deepEqual(header(lang), expected);
  });
}

test("the header's own labels are English on a page in a language the store has no words for", () => {
  assert.deepEqual(headerLabels(headerForm("fr-FR")), ENGLISH[0]);
});
