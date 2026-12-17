// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-wishlist.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

// The module imports the Suite's script by site path; the test points that import at the package's file and loads a copy.
const suite = new URL("../../../../src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot/lucene-suite.js", import.meta.url).href;
const source = readFileSync(new URL("./heartwood-wishlist.js", import.meta.url), "utf8")
  .replace("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js", suite);
const copy = join(mkdtempSync(join(tmpdir(), "hw-wishlist-")), "heartwood-wishlist.mjs");
writeFileSync(copy, source);
const { conversionOnce, MAX_ITEMS, parseList, toggle } = await import(pathToFileURL(copy).href);

test("stored values that are not SKUs are dropped, so they never reach the endpoint request", () => {
  assert.deepEqual(parseList(JSON.stringify(["HW-1", "x&q=evil", "<b>", 5, "HW-1"])), ["HW-1"]);
  assert.deepEqual(parseList("not json"), []);
});

test("a full wishlist refuses the next save", () => {
  const full = Array.from({ length: MAX_ITEMS }, (_, i) => `HW-${i}`);
  assert.deepEqual(toggle(full, "HW-NEW"), { list: full, saved: false, full: true });
  assert.equal(toggle(full, "HW-0").saved, false);
});

test("one conversion per page view, and none without a valid result reference", () => {
  const sent = [];
  const once = conversionOnce("4ecf208b70b84f609f1c9c64c0ffd15c.1.3", "53860939-1372-4f9e-9810-d4c463b8f360", (p) => sent.push(p));
  assert.equal(once(), true);
  assert.equal(once(), false);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].position, 3);
  assert.equal(conversionOnce("tampered", "53860939-1372-4f9e-9810-d4c463b8f360", (p) => sent.push(p))(), false);
});
