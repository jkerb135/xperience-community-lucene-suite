import assert from "node:assert/strict";
import test from "node:test";

import { fakeDocument, FakeElement } from "./fake-dom.ts";

// The click script registers on the document when the module loads; the fakes stand in for the browser's.
globalThis.document = fakeDocument as any;
globalThis.Element = FakeElement as any;
const { clearRecentSearches, createAutocomplete, recentSearchesSource, suggestionsSource, typeAheadSource } =
  await import("../src/lucene-suite-autocomplete.ts");

const SETTINGS = { textChangeTimeoutMs: 2000, typoOneEditMinLength: 4, typoTwoEditMinLength: 8, deepBackspaceRatio: 0.5 };
const SERVER_ID = "8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b";
const ITEM = "1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b";
const EVENTS = "/lucenesuite/events";

/** A tracked product hit at a position, titled after the text it was found for. */
const product = (q, position) => ({ type: "Shop.Product", itemGuid: ITEM, position, sr: `ref.${position}`, data: { title: `${q} ${position}`, url: `/shop/${position}` } });

/** A type-ahead envelope for a request's parameters, echoing its tracking keys. */
const envelope = (params, extra = {}) => ({
  status: "ok", query: params.get("q"), searchId: params.get("sid"), sequence: Number(params.get("seq")) || null,
  hits: [product(params.get("q"), 1)], didYouMean: null, ...extra,
});

/** Lets pending promises and response bodies settle. */
const settle = async () => {
  for (let i = 0; i < 20; i++) await new Promise((resolve) => setImmediate(resolve));
};

/**
 * A fake network: settings, the suggest endpoint at /suggest, the type-ahead endpoint at /api/autocomplete and beacons (POST).
 * Handlers return a body, a Response or a promise of either.
 */
function network(t, { suggest = (params) => [`${params.get("q")} set`, `${params.get("q")} oil`], typeAhead = (params) => envelope(params) }: { suggest?: (params: URLSearchParams, init?: any) => any, typeAhead?: (params: URLSearchParams, init?: any) => any } = {}) {
  const requests = [], beacons = [], bodies = [];
  t.mock.method(globalThis, "fetch", async (url, init: any = {}) => {
    const target = new URL(url, "https://shop.test");
    if (init.method === "POST") {
      bodies.push(init.body);
      beacons.push(JSON.parse(init.body));
      return new Response(null, { status: 202 });
    }
    if (target.pathname.endsWith("/settings")) return Response.json(SETTINGS);
    requests.push(Object.assign(target, { init }));
    const body = await (target.pathname === "/suggest" ? suggest : typeAhead)(target.searchParams, init);
    return body instanceof Response ? body : Response.json(body);
  });
  return { requests, beacons, bodies, suggests: () => requests.filter((r) => r.pathname === "/suggest"), items: () => requests.filter((r) => r.pathname !== "/suggest") };
}

/** A type-ahead source whose hits render as their link holding the title. */
const items = (options = {}) => typeAheadSource({ endpoint: "/api/autocomplete", label: "Shop", render: (hit, { link, document }) => {
  const anchor = link() ?? document.createElement("span");
  anchor.append(hit.data.title);
  return anchor;
}, ...options });

/** A suggestions source on /suggest. */
const suggestions = () => suggestionsSource({ url: "/suggest", index: "store", label: "Searches" });

/** A source that lists fixed texts and records the ones chosen. */
const fixed = (name, texts, chosen = []) => ({ name, label: name, fetch: () => texts, render: (text) => text, choose: (text) => chosen.push(text) });

/**
 * A search form with the autocomplete, under mocked timers.
 * @returns The form parts and helpers that type, press keys, focus and submit.
 */
function box(t, options = {}) {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const input = new FakeElement({ name: "q", id: "q" }, [], "input");
  input.value = "";
  const listbox = new FakeElement({ role: "listbox" });
  const status = new FakeElement({ role: "status" });
  const form = new FakeElement({}, [input, listbox, status], "form");
  form.action = "https://shop.test/search";
  const box = createAutocomplete(form, { sources: [suggestions(), items()], events: EVENTS, ...options });
  return {
    form, input, listbox, status, box,
    /** Types a text and waits past the debounce for the answers. */
    async type(text) {
      input.value = text;
      input.dispatch("input", {});
      t.mock.timers.tick(150);
      await settle();
    },
    /** Presses a key in the input; returns the event. */
    key(key) {
      const event = { key, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } };
      input.dispatch("keydown", event);
      return event;
    },
    /** Focuses the input and waits for the answers. */
    async focus() {
      input.dispatch("focus", {});
      t.mock.timers.tick(0);
      await settle();
    },
    /** Submits the form with a text, as Enter does. */
    submit(text) {
      input.value = text;
      form.requestSubmit();
    },
    /** The listed groups as [label, option texts]. */
    groups: () => listbox.querySelectorAll('[role="group"]').map((group) => [group.getAttribute("aria-label"), group.querySelectorAll('[role="option"]').map((option) => option.textContent)]),
    /** The text of the active option, or null. */
    active: () => listbox.querySelectorAll('[role="option"]').find((option) => option.getAttribute("id") === input.getAttribute("aria-activedescendant"))?.textContent ?? null,
    /** The hidden fields of the form as [name, value]. */
    fields: () => form.elements.filter((element) => element.type === "hidden").map((field) => [field.name, field.value]),
  };
}

/** Replaces localStorage with a recording fake (or a getter that throws) for the test. */
function storage(t, initial = {}, { throws = false } = {}) {
  const data = new Map<string, string>(Object.entries(initial)), calls = [];
  const fake = {
    getItem: (key) => (calls.push(["get", key]), data.has(key) ? data.get(key) : null),
    setItem: (key, value) => (calls.push(["set", key]), data.set(key, String(value))),
    removeItem: (key) => (calls.push(["remove", key]), data.delete(key)),
  };
  const original = Object.getOwnPropertyDescriptor(globalThis, "localStorage");
  Object.defineProperty(globalThis, "localStorage", { configurable: true, get: () => { if (throws) throw new Error("SecurityError"); return fake; } });
  t.after(() => (original ? Object.defineProperty(globalThis, "localStorage", original) : delete globalThis.localStorage));
  return { data, calls, saved: (key = "lucene-suite.recent") => JSON.parse(data.get(key) ?? "null") };
}

test("typing waits for the pause, asks each source once, and only the latest text renders when an earlier answer arrives late", async (t) => {
  const pending = [];
  const net = network(t, { typeAhead: (params) => new Promise((resolve) => pending.push(() => resolve(envelope(params)))) });
  const { input, type, groups } = box(t);
  input.value = "go";
  input.dispatch("input", {});
  t.mock.timers.tick(100);
  await type("gou");
  await type("goug");
  pending.reverse().forEach((resolve) => resolve());
  await settle();

  assert.deepEqual(net.requests.map((request) => request.searchParams.get("q")), ["gou", "gou", "goug", "goug"]);
  assert.deepEqual(net.items().map((request) => request.init.signal.aborted), [true, false]);
  assert.deepEqual(groups(), [["Searches", ["goug set", "goug oil"]], ["Shop", ["goug 1"]]]);
});

test("a source that rejects or returns a non-array lists as empty; the others render and the count covers them", async (t) => {
  t.mock.method(console, "warn", () => {});
  network(t);
  const broken = { name: "broken", label: "Broken", fetch: () => Promise.reject(new Error("down")), render: (text) => text };
  const odd = { name: "odd", label: "Odd", fetch: () => ({ not: "a list" }), render: (text) => text };
  const { type, groups, status, input } = box(t, { sources: [broken, fixed("fine", ["a", "b"]), odd] });
  await type("ab");

  assert.deepEqual(groups(), [["fine", ["a", "b"]]]);
  assert.equal(status.textContent, "2 suggestions available");
  assert.equal(input.getAttribute("aria-expanded"), "true");
});

test("keyboard: arrows wrap through options across columns in DOM order, Home/End jump, Enter chooses, Escape closes then clears", async (t) => {
  network(t);
  const chosen = [];
  const { type, key, active, listbox, input } = box(t, { sources: [fixed("one", ["a", "b"], chosen), fixed("two", ["c"], chosen)], columns: [["two"], ["one"]] });
  await type("xx");
  const moves = ["ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowUp", "End", "Home"].map((name) => (key(name), active()));
  const enter = key("Enter");
  await type("xy");
  const plainEnter = key("Enter");
  await type("xx");
  key("Escape");
  const closed = [listbox.hidden, input.value, input.getAttribute("aria-expanded")];
  key("Escape");

  assert.deepEqual(listbox.elements.map((column) => column.getAttribute("role")), ["presentation", "presentation"]);
  assert.deepEqual(moves, ["c", "a", "b", "c", "b", "b", "c"]);
  assert.deepEqual([enter.defaultPrevented, chosen], [true, ["c"]]);
  assert.equal(plainEnter.defaultPrevented, false);
  assert.deepEqual(closed, [true, "xx", "false"]);
  assert.equal(input.value, "");
});

test("tracking: type-ahead requests are steps of one search, suggestions carry nothing, and each submit replaces sid, seq and submit", async (t) => {
  const net = network(t);
  const { type, submit, fields } = box(t);
  await type("gou");
  await type("gouge");
  submit("gouge");
  const first = fields();
  submit("gouge");

  const [one, two] = net.items().map((request) => request.searchParams);
  assert.match(one.get("sid"), /^[0-9a-f-]{36}$/);
  assert.deepEqual([one.get("seq"), two.get("sid"), two.get("seq")], ["1", one.get("sid"), "2"]);
  assert.ok(net.suggests().every((request) => !request.searchParams.has("sid") && !request.searchParams.has("seq")));
  assert.deepEqual(first, [["sid", one.get("sid")], ["seq", "3"], ["submit", "1"]]);
  assert.deepEqual(fields().map(([name]) => name), ["sid", "seq", "submit"]);
});

test("language: type-ahead and suggestion requests carry the form's nearest lang, else the document's; submits never carry it", async (t) => {
  const net = network(t);
  const { form, type, submit, fields } = box(t);
  const section = new FakeElement({ lang: "de-DE" }, [form]);
  await type("gou");
  section.removeAttribute("lang");
  fakeDocument.documentElement = { lang: "en-GB" };
  t.after(() => delete fakeDocument.documentElement);
  await type("gouge");
  delete fakeDocument.documentElement;
  await type("gouges");
  submit("gouges");

  assert.deepEqual(net.items().map((request) => request.searchParams.get("lang")), ["de-DE", "en-GB", null]);
  assert.deepEqual(net.suggests().map((request) => request.searchParams.get("lang")), ["de-DE", "en-GB", null]);
  assert.ok(fields().every(([name]) => name !== "lang"));
});

test("without an events URL no request and no submit carries tracking", async (t) => {
  const net = network(t);
  const { type, submit, fields } = box(t, { events: undefined });
  await type("gou");
  submit("gou");

  assert.ok(net.requests.every((request) => !request.searchParams.has("sid")));
  assert.deepEqual(fields(), []);
});

test("previews hold hit links in a group marked for clicks; a keyboard choice and a mouse choice each send one beacon", async (t) => {
  const net = network(t);
  const { type, key, listbox } = box(t, { sources: [items()] });
  await type("gou");
  const group = listbox.querySelector('[role="group"]');
  const link = listbox.querySelector("a[href]");
  key("ArrowDown");
  key("Enter");
  const afterKeyboard = net.beacons.length;
  await type("gou");
  const mouseLink = listbox.querySelector("a[href]");
  const pointer = { target: mouseLink, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } };
  listbox.dispatch("pointerdown", pointer);
  mouseLink.click();

  const sid = net.items()[0].searchParams.get("sid");
  assert.equal(link.getAttribute("href"), "/shop/1?sr=ref.1");
  assert.deepEqual([group.getAttribute("data-lucene-suite-search"), group.getAttribute("data-lucene-suite-sequence"), group.getAttribute("data-lucene-suite-events")], [sid, "1", EVENTS]);
  assert.equal(afterKeyboard, 1);
  assert.equal(pointer.defaultPrevented, true);
  assert.equal(net.beacons.length, 2);
  assert.deepEqual(net.beacons[0], { type: "click", searchId: sid, sequence: 1, itemGuid: ITEM, position: 1, query: "gou", title: "gou 1", eventId: net.beacons[0].eventId });
});

test("Did you mean is offered only without hits, as a link to the form action with q and dym", async (t) => {
  const didYouMean = { text: "gouge", query: `?q=gouge&dym=${SERVER_ID}` };
  let hits = [];
  network(t, { typeAhead: (params) => envelope(params, { hits, didYouMean }) });
  const { type, groups, listbox } = box(t, { sources: [items()] });
  await type("guoge");
  const offered = [groups(), listbox.querySelector("a[href]")?.getAttribute("href")];
  hits = [product("gouge", 1)];
  await type("guog");

  assert.deepEqual(offered, [[["Did you mean", ["Did you mean gouge?"]]], `https://shop.test/search?q=gouge&dym=${SERVER_ID}`]);
  assert.deepEqual(groups(), [["Shop", ["gouge 1"]]]);
});

test("a submit removes sid, seq and submit fields the form's markup already had", async (t) => {
  network(t);
  const { submit, fields, form } = box(t);
  const stale = Object.assign(form.ownerDocument.createElement("input"), { type: "hidden", name: "sid", value: "stale" });
  form.append(stale);
  await settle();
  submit("gouge");

  assert.deepEqual(fields().filter(([name]) => name === "sid").length, 1);
  assert.notEqual(fields().find(([name]) => name === "sid")[1], "stale");
});

test("a group name used twice by the sources is refused when the box is created", (t) => {
  assert.throws(() => box(t, { sources: [suggestions(), suggestions()] }), /"suggestions" is used twice/);
});

test("recent searches: saved on submit normalized, deduplicated and capped; listed on focus, filtered by prefix, and cleared", async (t) => {
  const store = storage(t);
  const net = network(t);
  const recent = recentSearchesSource({ max: 3, clearLabel: "Clear recent searches" });
  const { focus, type, submit, groups, key, status, input } = box(t, { sources: [recent, suggestions(), items()] });
  for (const text of ["  Lathe   tools ", "gouge", "oak", "LATHE TOOLS", "x".repeat(120)]) submit(text);
  const saved = store.saved();
  submit("ash");
  input.value = "";
  await focus();
  const onFocus = groups();
  await type("l");
  const filtered = groups();
  await type("la");
  key("ArrowDown");
  key("ArrowDown");
  key("Enter");
  await settle();

  assert.deepEqual(saved, ["x".repeat(100), "LATHE TOOLS", "oak"]);
  assert.deepEqual(onFocus, [["Recent searches", ["ash", "x".repeat(100), "LATHE TOOLS", "Clear recent searches"]]]);
  assert.deepEqual(filtered, [["Recent searches", ["LATHE TOOLS", "Clear recent searches"]]]);
  assert.equal(store.saved(), null);
  assert.deepEqual([status.textContent, groups().map(([name]) => name)], ["Recent searches cleared", ["Searches", "Shop"]]);
  const sent = [...net.requests.map(String), ...net.bodies].join(" ").toLowerCase();
  assert.ok(!sent.includes("lathe") && !sent.includes("ash") && !sent.includes("oak"), sent);
});

for (const [label, initial, throws] of [["a storage that throws", {}, true], ["malformed JSON", { "lucene-suite.recent": "{oops" }, false], ["a non-list", { "lucene-suite.recent": "{\"a\":1}" }, false]] as [string, Record<string, string>, boolean][]) {
  test(`recent searches treat ${label} as empty and never break the box`, async (t) => {
    storage(t, initial, { throws });
    network(t);
    const { focus, type, submit, groups, fields } = box(t, { sources: [recentSearchesSource(), suggestions(), items()] });
    await focus();
    const onFocus = groups();
    await type("go");
    submit("go");

    assert.deepEqual(onFocus, []);
    assert.deepEqual(groups().map(([name]) => name), ["Searches", "Shop"]);
    assert.deepEqual(fields().map(([name]) => name), ["sid", "seq", "submit"]);
  });
}

test("clearRecentSearches empties the list", (t) => {
  const store = storage(t, { "lucene-suite.recent": "[\"oak\"]", other: "[\"ash\"]" });
  clearRecentSearches();
  clearRecentSearches("other");
  assert.deepEqual([store.saved(), store.saved("other")], [null, null]);
});

test("without a recent source the box never touches storage", async (t) => {
  const store = storage(t);
  network(t);
  const { focus, type, submit } = box(t);
  await focus();
  await type("gou");
  submit("gou");

  assert.deepEqual(store.calls, []);
});

test("results are kept per text; a partial result is not kept", async (t) => {
  let failSuggest = true;
  t.mock.method(console, "warn", () => {});
  const net = network(t, { suggest: (params) => (params.get("q") === "oak" && failSuggest ? new Response(null, { status: 500 }) : [params.get("q")]) });
  const { type, groups } = box(t);
  await type("Gou");
  await type("oak");
  const partial = groups();
  failSuggest = false;
  const before = net.requests.length;
  await type("gou");
  const cached = [net.requests.length, groups()];
  await type("oak");

  assert.deepEqual(partial, [["Shop", ["oak 1"]]]);
  assert.deepEqual(cached, [before, [["Searches", ["Gou"]], ["Shop", ["Gou 1"]]]]);
  assert.equal(net.requests.length, before + 2);
  assert.deepEqual(groups().map(([name]) => name), ["Searches", "Shop"]);
});

/** Hits of mixed types for the split tests: articles at 1 and 4, products at 2 and 3. */
const mixed = (q) => [
  { ...product(q, 1), type: "Shop.Article" }, product(q, 2), product(q, 3), { ...product(q, 4), type: "Shop.Article" },
];

/** A type-ahead source split into Shop (products) and an empty Tools group; other hits stay in its own Pages group. */
const split = () => items({ label: "Pages", groups: [{ name: "shop", label: "Shop", types: ["Shop.Product"] }, { name: "tools", label: "Tools", types: ["Shop.Tool"] }] });

test("groups split one type-ahead response by hit type: leftovers last, empty groups left out, server positions, every group marked", async (t) => {
  const net = network(t, { typeAhead: (params) => envelope(params, { hits: mixed(params.get("q")) }) });
  const { type, groups, listbox } = box(t, { sources: [split()] });
  await type("gou");

  const sid = net.items()[0].searchParams.get("sid");
  const rendered = listbox.querySelectorAll('[role="group"]');
  assert.equal(net.items().length, 1);
  assert.deepEqual(groups(), [["Shop", ["gou 2", "gou 3"]], ["Pages", ["gou 1", "gou 4"]]]);
  assert.deepEqual(rendered.map((group) => group.querySelectorAll("a[href]").map((link) => link.getAttribute("data-lucene-suite-position"))), [["2", "3"], ["1", "4"]]);
  assert.deepEqual(rendered.map((group) => [group.hasAttribute("data-lucene-suite-results"), group.getAttribute("data-lucene-suite-search"), group.getAttribute("data-lucene-suite-sequence")]),
    [[true, sid, "1"], [true, sid, "1"]]);
});

for (const [label, columns, expected] of [
  ["columns place split groups by their names", [["shop"], ["items"]], [["Shop"], ["Pages"]]],
  ["a column listing the source name takes all its groups", [["items"]], [["Shop", "Pages"]]],
] as [string, string[][], string[][]][]) {
  test(label, async (t) => {
    network(t, { typeAhead: (params) => envelope(params, { hits: mixed(params.get("q")) }) });
    const { type, listbox } = box(t, { sources: [split()], columns });
    await type("gou");

    assert.deepEqual(listbox.elements.map((column) => column.elements.map((group) => group.getAttribute("aria-label"))), expected);
  });
}

test("a type-ahead source whose endpoint answered 429 fails without a request until Retry-After; the other sources still list", async (t) => {
  // A path of its own and no budget header, so the wait (on the real clock) pauses no endpoint of the other tests.
  t.mock.method(console, "warn", () => {});
  const net = network(t, { typeAhead: () => new Response(null, { status: 429, headers: { "Retry-After": "30" } }) });
  const { type, groups } = box(t, { sources: [suggestions(), items({ endpoint: "/api/limited" })] });
  await type("gou");
  await type("goug");

  assert.deepEqual(net.items().map((request) => request.searchParams.get("q")), ["gou"]);
  assert.deepEqual(net.suggests().map((request) => request.searchParams.get("q")), ["gou", "goug"]);
  assert.deepEqual(groups(), [["Searches", ["goug set", "goug oil"]]]);
});

test("a picked suggestion or link option dispatches lucene-suite:suggestion with its source before submitting or opening; a throwing listener stops neither", async (t) => {
  const net = network(t);
  const { form, type, key } = box(t, { sources: [suggestions(), items()] });
  const seen = [];
  let submits = 0;
  form.requestSubmit = () => submits++;
  form.addEventListener("lucene-suite:suggestion", () => {
    throw new Error("listener failed");
  });
  form.addEventListener("lucene-suite:suggestion", (event) => seen.push([event.detail, event.bubbles, submits, net.beacons.length]));
  await type("gou");
  key("ArrowDown");
  key("Enter");
  await type("gou");
  key("ArrowDown");
  key("ArrowDown");
  key("ArrowDown");
  key("Enter");

  assert.deepEqual(seen, [[{ text: "gou set", source: "suggestions" }, true, 0, 0], [{ text: "gou 1", source: "items" }, true, 1, 0]]);
  assert.deepEqual([submits, net.beacons.length], [1, 1]);
});
