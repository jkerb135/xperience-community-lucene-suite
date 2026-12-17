import { englishStrings } from "./test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { text } from "./text.ts";

const english = englishStrings();

/** Every counted text: its key without the plural ending. */
const counted = [...new Set(Object.keys(english).filter((key) => key.endsWith("_one")).map((key) => key.slice(0, -"_one".length)))];

/** A form with each placeholder filled by its own name in brackets, and the count by the count. */
const filled = (form: string, count: number) => form.replace(/\{\{(\w+)\}\}/g, (_, name: string) => (name === "count" ? String(count) : `[${name}]`));

/** Values naming each placeholder after itself, for every form of a counted text. */
const valuesOf = (key: string) =>
  Object.fromEntries([english[`${key}_one`], english[`${key}_other`]].flatMap((form) => [...form.matchAll(/\{\{(\w+)\}\}/g)].map(([, name]) => [name, `[${name}]`])));

test("a typed search text with &, < and quotes is shown as typed, not HTML-escaped", () => {
  assert.equal(
    text("lucenesuite.client.reports.block.failed", { query: `Tom & Jerry <b> "it's"` }),
    `"Tom & Jerry <b> "it's"" could not be blocked. Try again.`,
  );
});

test("every counted text takes its one form for 1 and its other form for 0 and 2", () => {
  assert.ok(counted.length > 0);
  for (const key of counted) {
    for (const [count, form] of [[0, "_other"], [1, "_one"], [2, "_other"]] as const) {
      assert.equal(text(key, { ...valuesOf(key), count }), filled(english[key + form], count), `${key} with ${count}`);
    }
  }
});

test("no counted text says the same for one as for many", () => {
  for (const key of counted) {
    assert.notEqual(english[`${key}_one`], english[`${key}_other`], key);
  }
});
