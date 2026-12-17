// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-search-page.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";

// The module imports the Suite's scripts by site path and defines plugins; the test stubs both and reads only the pure helpers.
const source = await import("node:fs").then((fs) => fs.readFileSync(new URL("./heartwood-search-page.js", import.meta.url), "utf8"));
const stubs = "const definePlugin = () => {}, createHitsPlugin = () => ({}), fetchSuggestions = null, pageLanguage = null, MAX_INPUT_LENGTH = 100, articleCard = null, productCard = null, PRODUCT_TYPE = '';";
const { pageWindow, presetValues, selectedCount, shows, summaryText, toggled } = await import("data:text/javascript," + encodeURIComponent(stubs + source.replace(/^import .*$/gm, "")));

test("page links reach two pages either side of the current one, within the search's pages", () => {
  assert.deepEqual([pageWindow(1, 10), pageWindow(5, 10), pageWindow(10, 10), pageWindow(1, 0)], [[1, 2, 3], [3, 4, 5, 6, 7], [8, 9, 10], []]);
});

test("toggling a facet value adds it once or removes it, keeping the others", () => {
  assert.deepEqual([toggled(undefined, "Hart"), toggled(["Hart", "Anvil"], "Hart"), toggled(["Anvil"], "Hart")], [["Hart"], ["Anvil"], ["Anvil", "Hart"]]);
});

test("choosing a preset replaces the filter's value, and choosing the chosen one clears it", () => {
  assert.deepEqual([presetValues(undefined, "..50"), presetValues(["50..150"], "..50"), presetValues(["..50"], "..50")], [["..50"], ["..50"], []]);
});

test("a filter shows only while active and visible: facets with choices, preset filters always", () => {
  const facet = { identifier: "XperienceCommunity.LuceneSuite.Facet", active: true, visible: true, options: [{}] };
  const price = { identifier: "XperienceCommunity.LuceneSuite.Range", active: true, visible: true, options: null };
  const sku = { identifier: "XperienceCommunity.LuceneSuite.Term", active: true, visible: true, options: null };
  assert.deepEqual(
    [facet, { ...facet, options: [] }, price, { ...price, active: false }, { ...price, visible: false }, { ...price, identifier: "Heartwood.Year" }, sku, undefined].map(shows),
    [true, false, true, false, false, true, false, false]);
});

test("the filters summary matches the server's text: the label alone, then the count of selected values", () => {
  assert.deepEqual([summaryText("Filter", "ausgewählt", 0), summaryText("Filter", "ausgewählt", 2)], ["Filter", "Filter (2 ausgewählt)"]);
});

test("the filters summary counts every filter value but the sort's", () => {
  const entries = [{ name: "section", identifier: "XperienceCommunity.LuceneSuite.Facet" }, { name: "year", identifier: "Heartwood.Year" },
    { name: "sort", identifier: "XperienceCommunity.LuceneSuite.Sort" }];
  assert.deepEqual(
    [selectedCount({ sort: ["price"] }, entries), selectedCount({ section: ["Product", "Journal"], year: ["2026"], sort: ["price"] }, entries), selectedCount({}, entries)],
    [0, 3, 0]);
});
