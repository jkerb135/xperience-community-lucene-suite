import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

// The vectors the server's generated plural table is tested against; the browser's Intl.PluralRules must give the same categories.
const vectors = JSON.parse(readFileSync(new URL("../../../../tests/XperienceCommunity.Lucene.Suite.Tests/plural-vectors.json", import.meta.url), "utf8"));

test("the vectors come from the CLDR version this Node carries", () => {
  // A newer Node with other CLDR data would fail the categories for data reasons, so the version is checked first.
  assert.equal(Number(process.versions.cldr), Number(vectors.cldrVersion),
    `CLDR version mismatch: the vectors come from CLDR ${vectors.cldrVersion}, this Node carries CLDR ${process.versions.cldr}. Regenerate them from the matching cldr-json release.`);
});

test("Intl.PluralRules gives every vector's category", () => {
  for (const [locale, categories] of Object.entries(vectors.locales)) {
    const rules = new Intl.PluralRules(locale);
    assert.deepEqual(vectors.counts.map((count) => rules.select(count)), categories, locale);
  }
});
