// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-search.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";

// The module imports the Suite's script by site path; the test reads only the pure helper.
const source = await import("node:fs").then((fs) => fs.readFileSync(new URL("./heartwood-search.js", import.meta.url), "utf8"));
const { nextIndex } = await import("data:text/javascript," + encodeURIComponent(source.replace(/^import .*$/m, "")));

test("arrow keys wrap at both ends", () => {
  assert.equal(nextIndex(3, -1, "ArrowDown"), 0);
  assert.equal(nextIndex(3, 2, "ArrowDown"), 0);
  assert.equal(nextIndex(3, 0, "ArrowUp"), 2);
  assert.equal(nextIndex(3, -1, "ArrowUp"), 2);
});

test("Home and End jump; other keys and empty lists do not move", () => {
  assert.equal(nextIndex(4, 2, "Home"), 0);
  assert.equal(nextIndex(4, 0, "End"), 3);
  assert.equal(nextIndex(4, 1, "a"), null);
  assert.equal(nextIndex(0, -1, "ArrowDown"), -1);
});
