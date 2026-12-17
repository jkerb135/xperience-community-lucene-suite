import assert from "node:assert/strict";
import test from "node:test";

import { fakeDocument, FakeElement } from "./fake-dom.ts";

// The autocomplete's click script registers on the document when the module loads; the fakes stand in for the browser's. Node lets the
// strings tell a translation function's node from other results.
globalThis.document = fakeDocument as any;
globalThis.Element = FakeElement as any;
globalThis.Node = FakeElement as any;
const { createText } = await import("../src/lucene-suite-text.ts");
const { createAutocomplete, recentSearchesSource, suggestionsSource, typeAheadSource } = await import("../src/lucene-suite-autocomplete.ts");

/** German server strings as the search box writes them; Autocomplete.Suggestions is left out, so it stays English. */
const GERMAN = {
  "Suggestions.Available": { one: "{count} Vorschlag verfügbar", other: "{count} Vorschläge verfügbar" },
  "Autocomplete.Results": "Treffer",
  "Autocomplete.DidYouMeanLabel": "Meinten Sie",
  "Autocomplete.Recent": "Letzte Suchen (Server)",
  "Autocomplete.RecentCleared": "Gelöscht (Server)",
  "DidYouMean": "Meinten Sie {suggestion}?",
};

/**
 * A form with the given lang and strings attribute, each left out when undefined.
 * @param lang The lang attribute. @param strings The attribute's value: JSON-encoded unless a string.
 */
function form(lang: string | undefined, strings: unknown) {
  const attributes: Record<string, string> = {};
  if (lang !== undefined) attributes.lang = lang;
  if (strings !== undefined) attributes["data-lucene-suite-strings"] = typeof strings === "string" ? strings : JSON.stringify(strings);
  return new FakeElement(attributes, [], "form");
}

/** Records console warnings for the test. */
function warnings(t) {
  const seen = [];
  t.mock.method(console, "warn", (...args) => seen.push(args.join(" ")));
  return seen;
}

/** Lets pending promises settle. */
const settle = async () => {
  for (let i = 0; i < 20; i++) await new Promise((resolve) => setImmediate(resolve));
};

/**
 * An autocomplete on a form with the given attributes, under mocked timers; recent searches stored in a fake localStorage.
 * @returns The form parts and helpers that focus, type and press keys.
 */
function box(t, { lang, strings, translations, sources, recent = [] }: any) {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const data = new Map([["lucene-suite.recent", JSON.stringify(recent)]]);
  const original = Object.getOwnPropertyDescriptor(globalThis, "localStorage");
  Object.defineProperty(globalThis, "localStorage", { configurable: true, value: {
    getItem: (key) => data.get(key) ?? null, setItem: (key, value) => data.set(key, value), removeItem: (key) => data.delete(key) } });
  t.after(() => (original ? Object.defineProperty(globalThis, "localStorage", original) : delete globalThis.localStorage));
  const input = new FakeElement({ name: "q", id: "q" }, [], "input");
  input.value = "";
  const listbox = new FakeElement({ role: "listbox" });
  const status = new FakeElement({ role: "status" });
  const element = form(lang, strings);
  element.append(input, listbox, status);
  element.action = "https://shop.test/search";
  createAutocomplete(element, { sources, translations });
  return {
    listbox, status,
    async focus() {
      input.dispatch("focus", {});
      t.mock.timers.tick(0);
      await settle();
    },
    async type(text) {
      input.value = text;
      input.dispatch("input", {});
      t.mock.timers.tick(150);
      await settle();
    },
    key(name) {
      input.dispatch("keydown", { key: name, preventDefault() {} });
    },
    groups: () => listbox.querySelectorAll('[role="group"]').map((group) => [group.getAttribute("aria-label"), group.querySelectorAll('[role="option"]').map((option) => option.textContent)]),
  };
}

test("each key takes the translation of the form's language or a parent (tags ignoring case), then the server's string, then the shipped English", async (t) => {
  t.mock.method(globalThis, "fetch", async () => Response.json(["oak set"]));
  const { focus, type, key, groups, status } = box(t, {
    lang: "de-CH",
    strings: GERMAN,
    translations: { de: { "Autocomplete.Recent": "A" }, "DE-ch": { "Autocomplete.RecentCleared": "B" } },
    sources: [recentSearchesSource({ clearLabel: "x" }), suggestionsSource({ url: "/suggest", index: "store" })],
    recent: ["oak", "ash"],
  });
  await focus();
  const recent = [groups(), status.textContent];
  await type("oa");
  const typed = groups();
  key("ArrowDown");
  key("ArrowDown");
  key("Enter");
  await settle();

  assert.deepEqual(recent, [[["A", ["oak", "ash", "x"]]], "3 Vorschläge verfügbar"]);
  assert.deepEqual(typed, [["A", ["oak", "x"]], ["Suggested searches", ["oak set"]]]);
  assert.equal(status.textContent, "B");
});

test("without translations and without the attribute every key is the shipped English", () => {
  const strings = createText(form(undefined, undefined));

  assert.deepEqual([strings.lang, strings.text("Autocomplete.Recent"), strings.text("Suggestions.Available", { count: 1 }), strings.text("DidYouMean", { suggestion: "oak" })],
    ["en", "Recent searches", "1 suggestion available", "Did you mean oak?"]);
});

for (const [label, attribute] of [["not JSON", "{oops"], ["JSON but not an object", "[\"Letzte\"]"]]) {
  test(`an attribute that is ${label} is ignored with one warning`, (t) => {
    const seen = warnings(t);
    const strings = createText(form("de", attribute));

    assert.deepEqual([strings.text("Autocomplete.Recent"), strings.text("Autocomplete.Recent")], ["Recent searches", "Recent searches"]);
    assert.equal(seen.length, 1);
    assert.match(seen[0], /data-lucene-suite-strings/);
  });
}

test("counts are written in the form's language and pick their category with its plural rules", () => {
  const german = createText(form("de-DE", GERMAN));
  const polish = createText(form("pl", undefined), { pl: { "Suggestions.Available": { one: "one {count}", few: "few {count}", many: "many {count}", other: "other {count}" } } });
  const partial = createText(form("pl", undefined), { pl: { "Suggestions.Available": { one: "one {count}", other: "other {count}" } } });

  assert.deepEqual([1234, 1].map((count) => german.text("Suggestions.Available", { count })), ["1.234 Vorschläge verfügbar", "1 Vorschlag verfügbar"]);
  assert.deepEqual([2, 5, 22, 1].map((count) => polish.text("Suggestions.Available", { count })), ["few 2", "many 5", "few 22", "one 1"]);
  assert.deepEqual([2, 5].map((count) => partial.text("Suggestions.Available", { count })), ["other 2", "other 5"]);
});

test("a function value is called at every render with the key's values, the formatted count and the category", () => {
  let suffix = "first";
  const calls = [];
  const strings = createText(form("de-DE", undefined), { de: { "Suggestions.Available": (values) => (calls.push(values), `${values.formattedCount} ${suffix}`) } });

  const three = strings.text("Suggestions.Available", { count: 3 });
  suffix = "second";
  const four = strings.text("Suggestions.Available", { count: 1001 });

  assert.deepEqual([three, four], ["3 first", "1.001 second"]);
  assert.deepEqual(calls, [{ count: 3, formattedCount: "3", category: "other" }, { count: 1001, formattedCount: "1.001", category: "other" }]);
});

test("a function's Node is inserted as is, and its string as text", async (t) => {
  const mine = new FakeElement({ class: "site-dym" }, [], "strong");
  const didYouMean = { text: "<img src=x onerror=alert(1)>", query: "?q=x" };
  t.mock.method(globalThis, "fetch", async () => Response.json({ status: "ok", hits: [], didYouMean }));
  const ofNode = box(t, { lang: "fr", translations: { fr: { "DidYouMean": () => mine } }, sources: [typeAheadSource({ endpoint: "/api/ta", render: () => null })] });
  await ofNode.type("oka");
  const link = ofNode.listbox.querySelector("a[href]");
  const strings = createText(form("fr", undefined), { fr: { "DidYouMean": ({ suggestion }) => `<b>${suggestion}</b>` } });
  const fragment = strings.node("DidYouMean", { suggestion: "oak" });

  assert.deepEqual(link.elements, [mine]);
  assert.deepEqual((fragment as any).children.map((child) => [child instanceof FakeElement, child.textContent]), [[false, "<b>oak</b>"]]);
});

for (const [label, value] of [["throws", () => { throw new Error("broken"); }], ["returns a number", () => 7]]) {
  test(`a function that ${label} gives way to the next source, with one warning per key`, (t) => {
    const seen = warnings(t);
    const strings = createText(form("de", GERMAN), { de: { "Autocomplete.Recent": value as any, "DidYouMean": value as any } });

    const texts = [strings.text("Autocomplete.Recent"), strings.text("Autocomplete.Recent"), strings.text("DidYouMean", { suggestion: "Eiche" })];

    assert.deepEqual(texts, ["Letzte Suchen (Server)", "Letzte Suchen (Server)", "Meinten Sie Eiche?"]);
    assert.equal(seen.length, 2);
  });
}

test("the suggestion is a mark whose text is the suggestion; template and values are never parsed as HTML", async (t) => {
  const didYouMean = { text: "<img src=x onerror=alert(1)>", query: "?q=x" };
  t.mock.method(globalThis, "fetch", async () => Response.json({ status: "ok", hits: [], didYouMean }));
  const { type, listbox, groups } = box(t, { lang: "de", strings: { ...GERMAN, "DidYouMean": "<i>Meinten</i> Sie {suggestion}?" }, sources: [typeAheadSource({ endpoint: "/api/ta", render: () => null })] });
  await type("oka");
  const link = listbox.querySelector("a[href]");

  assert.deepEqual(link.children.map((child) => [child.tagName ?? "#text", child.textContent]), [["#text", "<i>Meinten</i> Sie "], ["MARK", didYouMean.text], ["#text", "?"]]);
  assert.deepEqual(groups(), [["Meinten Sie", [`<i>Meinten</i> Sie ${didYouMean.text}?`]]]);
});

for (const [label, value] of [
  ["a template without its placeholder", "Meinten Sie?"],
  ["a template with another placeholder", "Meinten Sie {vorschlag}?"],
  ["a plural object on a key without a count", { one: "Meinten Sie {suggestion}?", other: "Meinten Sie {suggestion}?" }],
]) {
  test(`${label} gives way to the next source, with one warning`, (t) => {
    const seen = warnings(t);
    const strings = createText(form("de", { "DidYouMean": value }), { de: { "DidYouMean": value as any } });

    const texts = [strings.text("DidYouMean", { suggestion: "oak" }), strings.text("DidYouMean", { suggestion: "ash" })];

    assert.deepEqual(texts, ["Did you mean oak?", "Did you mean ash?"]);
    assert.equal(seen.length, 2, "one for the translation and one for the attribute");
  });
}
