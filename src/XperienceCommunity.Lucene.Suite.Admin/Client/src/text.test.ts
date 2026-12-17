import { englishStrings } from "./test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import i18next from "i18next";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { Trans } from "react-i18next";
import { formatElapsed, formatScore } from "./query-tester/state.ts";
import { dayLabel, formatRate } from "./reports/report.ts";
import { rangeText } from "./rules/listing.ts";
import { formatCount, text } from "./text.ts";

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

test("every link or styled part of a text wraps its own words, and a part the code fills shows its text as typed", () => {
  const typed = `Tom & <b>Jerry</b>`;
  const withParts = Object.entries(english).filter(([, value]) => /<\w+\s*\/?>/.test(value));
  assert.ok(withParts.length > 0);
  for (const [key, value] of withParts) {
    const values = Object.fromEntries([...value.matchAll(/\{\{(\w+)\}\}/g)].map(([, name]) => [name, `[${name}]`]));
    const paired = [...value.matchAll(/<(\w+)>(.*?)<\/\1>/g)];
    const single = [...value.matchAll(/<(\w+)\s*\/>/g)].map(([, name]) => name);
    const components = Object.fromEntries([
      ...paired.map(([, name]) => [name, createElement("i")]),
      ...single.map((name) => [name, createElement("i", null, typed)]),
    ]);
    const markup = renderToStaticMarkup(createElement(Trans, { i18n: i18next, i18nKey: key, values, components }));
    for (const [, , inner] of paired) {
      assert.ok(markup.includes(`<i>${filled(inner, 0)}</i>`), `${key}: ${markup}`);
    }
    for (const _ of single) {
      assert.ok(markup.includes("<i>Tom &amp; &lt;b&gt;Jerry&lt;/b&gt;</i>"), `${key}: ${markup}`);
    }
  }
});

test("numbers, percentages, scores, durations and days follow the admin locale, not a fixed English one", () => {
  assert.equal(formatCount(1240, "de-DE"), "1.240");
  assert.equal(rangeText(1001, 1025, 1234, "rules", "de-DE"), "1.001–1.025 of 1.234 rules");
  assert.equal(formatRate(0.123, "de-DE"), "12,3\u00a0%");
  assert.equal(formatScore(1234.56789, "de-DE"), "1234,5679");
  assert.equal(formatElapsed(12.34, "de-DE"), "12,3 ms");
  assert.equal(dayLabel("2030-10-01", "de-DE"), "1. Okt. 2030");
});
