// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-rule-output.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";

import { fakeDocument } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/fake-dom.ts";
import { bannerOf, ruleOutput } from "./heartwood-rule-output.js";

test("the banner is the first rule data that is an object with a non-blank string banner", () => {
  const rules = { data: [
    { ruleId: 1, data: ["banner"] }, { ruleId: 2, data: { banner: 5 } }, { ruleId: 3, data: { banner: "  " } }, { ruleId: 4, data: "banner" },
    { ruleId: 5, data: { banner: "Free sharpening with every gouge" } }, { ruleId: 6, data: { banner: "Later" } },
  ] };
  assert.equal(bannerOf(rules), "Free sharpening with every gouge");
  assert.deepEqual([bannerOf(null), bannerOf({ data: [] }), bannerOf({ data: [{ ruleId: 1, data: null }] })], [null, null, null]);
});

test("the rule output is the banner note, then the synonyms and stopwords lines, and nothing for a search without rules", () => {
  const output = ruleOutput(fakeDocument, { synonyms: ["chisel"], stopwords: ["the", "a"], data: [{ ruleId: 1, data: { banner: "<b>Sale</b>" } }] });

  assert.deepEqual(output.map((node) => [node.className, node.getAttribute("role"), node.textContent]), [
    ["hw-banner", "note", "<b>Sale</b>"], ["hw-results__note", null, "Also searched: chisel"], ["hw-results__note", null, "Ignored: the, a"],
  ]);
  assert.deepEqual([ruleOutput(fakeDocument, null), ruleOutput(fakeDocument, { synonyms: [], stopwords: [], data: [] })], [[], []]);
});
