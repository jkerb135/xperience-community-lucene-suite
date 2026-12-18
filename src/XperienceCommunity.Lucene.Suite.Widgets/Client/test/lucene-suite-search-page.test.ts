import assert from "node:assert/strict";
import test from "node:test";

import { definePlugin, startPage } from "../src/lucene-suite-search.ts";
import { FakeElement, FakeFormData } from "./fake-dom.ts";

const SERVER_ID = "8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b";
const COMPACT_ID = SERVER_ID.replaceAll("-", "");

/** The server's answer for a page: a tracked ok search for "oak" at sequence 3, with brand and price filters and a Did you mean. */
const envelope = (extra = {}) => ({
  status: "ok", query: "oak", totalHits: 1, page: 1, searchId: SERVER_ID, sequence: 3, hits: [],
  didYouMean: { text: "oak chisel", query: `?q=oak%20chisel&dym=${COMPACT_ID}` },
  filters: [{ name: "brand", identifier: "Test.Facet", label: "Brand" }, { name: "price", identifier: "Test.Range", label: "Price" }],
  rules: { synonyms: [], stopwords: [], data: [] }, ...extra,
});

let pluginCount = 0;
/** Defines a plugin under a fresh name that records its mounts and renders, in one list; returns the name and the list. */
function recorder(onMount = (_store) => {}) {
  const name = `page-recorder-${++pluginCount}`;
  const calls = [];
  definePlugin(name, {
    mount: (element, store) => {
      calls.push(["mount", element]);
      onMount(store);
    },
    render: (element, view) => calls.push(["render", element, view]),
  });
  return { name, calls };
}

/**
 * A fake window at a page URL and a page root holding `children` and the data block. Records navigations, history writes and fetches.
 */
function page(t, url, { data = JSON.stringify(envelope()), children = [] } = {}): { win: any, root: any, assigned: string[], log: string[], network: any[] } {
  const target = new URL(url, "https://shop.test");
  const network = [];
  t.mock.method(globalThis, "fetch", async (...args) => {
    network.push(args);
    throw new Error("A page root never fetches.");
  });
  const assigned = [];
  const log = [];
  const win = {
    location: { origin: "https://shop.test", pathname: target.pathname, search: target.search, assign: (next) => (assigned.push(next), log.push(`assign ${next}`)) },
    history: { pushState: (...args) => network.push(["pushState", ...args]), replaceState: (...args) => network.push(["replaceState", ...args]) },
    fetch: (...args) => network.push(args),
    FormData: FakeFormData,
  };
  const block = new FakeElement({ type: "application/json", "data-lucene-suite-page-data": "" }, [], "script");
  block.textContent = data;
  const root = new FakeElement({ "data-lucene-suite-page": "Store" }, [...children, block]);
  return { win, root, assigned, log, network };
}

/** Lets the deferred start run. */
const settle = async () => {
  for (let i = 0; i < 5; i++) await new Promise((resolve) => setImmediate(resolve));
};

/** Records each hook's calls into `log` as "hook q page brand". */
const watch = (store, log) => ["stateChange", "beforeSearch", "afterSearch"].forEach((hook) =>
  store.on(hook, (value) => log.push(`${hook} ${(value.state ?? value).q} ${(value.state ?? value).page} ${(value.state ?? value).filters.brand ?? ""}`)));

test("a page root mounts, then renders each plugin once with the server's answer and the URL's state, without any request or history write", async (t) => {
  const { name, calls } = recorder();
  const element = new FakeElement({ "data-lucene-suite-plugin": name });
  const { win, root, network, assigned } = page(t, "/search?q=oak&brand=Hart&utm_source=mail", { children: [new FakeElement({}, [element])] });
  startPage(root, win);
  await settle();

  assert.deepEqual(calls.map(([kind, target]) => [kind, target]), [["mount", element], ["render", element]]);
  assert.deepEqual(calls[1][2], { status: "ok", response: envelope(), state: { q: "oak", page: 1, filters: { brand: ["Hart"] } } });
  assert.deepEqual([network, assigned], [[], []]);
});

test("an interpreted page's store holds the interpreted search, so removing one filter keeps the other filter, the words left and nl=off", async (t) => {
  const interpretation = { filters: [{ name: "brand", label: "Brand", values: ["Hart"] }, { name: "price", label: "Price", values: ["..50"] }], text: "mallet" };
  const { win, root, assigned } = page(t, "/search?q=a+hart+mallet+under+50+dollars", { data: JSON.stringify(envelope({ interpretation })) });
  const store = startPage(root, win);
  await settle();
  await store.refine("brand", null);

  assert.deepEqual(store.state, { q: "mallet", page: 1, filters: { brand: ["Hart"], price: ["..50"] }, nl: "off" });
  assert.equal(new URLSearchParams(assigned[0].split("?")[1]).toString(), "q=mallet&price=..50&nl=off&sid=8b7e1f6c2a3d4e5f9a1b0c2d3e4f5a6b&seq=4");
});

test("afterSearch fires once with the view, also for a hook a plugin adds in mount; starting the root again returns the same store", async (t) => {
  const seen = [];
  const { name } = recorder((store) => store.on("afterSearch", (view) => seen.push(view)));
  const { win, root } = page(t, "/search?q=oak", { children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
  const store = startPage(root, win);
  await settle();

  assert.equal(startPage(root, win), store);
  assert.deepEqual(seen.map((view) => [view.status, view.response?.query]), [["ok", "oak"]]);
});

test("a plugin defined after the root started renders there once, and the elements already rendered are not rendered again", async (t) => {
  const early = recorder();
  const lateName = `page-late-${++pluginCount}`;
  const { win, root } = page(t, "/search?q=oak", {
    children: [new FakeElement({ "data-lucene-suite-plugin": early.name }), new FakeElement({ "data-lucene-suite-plugin": lateName })],
  });
  startPage(root, win);
  await settle();
  const late = [];
  definePlugin(lateName, { render: (_, view) => late.push(view.status) });

  assert.deepEqual(late, ["ok"]);
  assert.equal(early.calls.filter(([kind]) => kind === "render").length, 1);
});

for (const [label, data, status] of [
  ["data that is not JSON", "{oops", "unavailable"],
  ["a missing data block", null, "unavailable"],
  ["an unknown status", "{\"status\":\"maybe\"}", "unavailable"],
  ["an invalid request", "{\"status\":\"invalid\"}", "invalid"],
]) {
  test(`${label} renders status ${status} with no response`, async (t) => {
    const errors = t.mock.method(console, "error", () => {});
    const { name, calls } = recorder();
    const { win, root } = page(t, "/search?q=oak", { data: data ?? "", children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
    if (data === null) root.children.pop();
    startPage(root, win);
    await settle();

    assert.deepEqual(calls.filter(([kind]) => kind === "render").map(([, , view]) => [view.status, view.response]), [[status, null]]);
    assert.equal(errors.mock.callCount(), status === "invalid" ? 0 : 1);
  });
}

test("refine, setPage and clear fire stateChange then beforeSearch, then go to the server's URL continuing the search once", async (t) => {
  const { win, root, log } = page(t, `/search?q=oak&brand=Hart&utm_source=mail&sid=${COMPACT_ID}&seq=2&submit=1&dym=${COMPACT_ID}`);
  const store = startPage(root, win);
  watch(store, log);
  await settle();
  log.length = 0;

  await store.refine("brand", ["Anvil"]);
  await store.setPage(2);
  await store.clear();

  assert.deepEqual(log, [
    "stateChange oak 1 Anvil", "beforeSearch oak 1 Anvil", `assign /search?utm_source=mail&q=oak&brand=Anvil&sid=${COMPACT_ID}&seq=4`,
    "stateChange oak 2 Hart", "beforeSearch oak 2 Hart", `assign /search?utm_source=mail&q=oak&page=2&brand=Hart&sid=${COMPACT_ID}&seq=4`,
    "stateChange oak 1 ", "beforeSearch oak 1 ", `assign /search?utm_source=mail&q=oak&sid=${COMPACT_ID}&seq=4`,
  ]);
});

test("an untracked answer's URLs carry no sid or seq; url() navigates nowhere; unchanged state goes nowhere", async (t) => {
  const { win, root, assigned } = page(t, "/search?q=oak&sid=old&seq=9", { data: JSON.stringify(envelope({ searchId: null, sequence: null })) });
  const store = startPage(root, win);
  await settle();

  assert.equal(store.url({ q: "oak", page: 3, filters: {} }), "/search?q=oak&page=3");
  await store.setPage(1);
  await store.refine("brand", null);
  assert.deepEqual(assigned, []);
  await store.refine("brand", "Hart");
  assert.deepEqual(assigned, ["/search?q=oak&brand=Hart"]);
});

test("followDidYouMean goes to the answer's Did you mean link exactly, after the hooks see the suggested state", async (t) => {
  const { win, root, log } = page(t, "/search?q=oka&brand=Hart");
  const store = startPage(root, win);
  watch(store, log);
  await settle();
  log.length = 0;

  await store.followDidYouMean();

  assert.deepEqual(log, ["stateChange oak chisel 1 ", "beforeSearch oak chisel 1 ", `assign ?q=oak%20chisel&dym=${COMPACT_ID}`]);
});

test("a page whose path starts with // navigates only on its own origin, and a Did you mean link to another origin goes nowhere", async (t) => {
  const data = JSON.stringify(envelope({ searchId: null, sequence: null, didYouMean: { text: "oak chisel", query: "//evil.example/y?q=oak" } }));
  const { win, root, log } = page(t, "/search?q=oak", { data });
  win.location.pathname = "//evil.example/x";
  const store = startPage(root, win);
  watch(store, log);
  await settle();
  log.length = 0;

  assert.equal(store.url({ q: "oak", page: 2, filters: {} }), "https://shop.test//evil.example/x?q=oak&page=2");
  await store.setPage(2);
  await store.followDidYouMean();

  assert.deepEqual(log, ["stateChange oak 2 ", "beforeSearch oak 2 ", "assign https://shop.test//evil.example/x?q=oak&page=2"]);
});

/** A click event on a target, unmodified primary button unless overridden. */
const click = (target, extra = {}) => ({ type: "click", target, button: 0, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; }, ...extra });

test("a click on a link to this page inside the root reports the link's state once and never stops the navigation", async (t) => {
  const own = new FakeElement({ href: "?q=oak&brand=Hart&brand=Anvil&page=2" }, [new FakeElement({}, [], "span")], "a");
  const absolute = new FakeElement({ href: "https://shop.test/search?q=gouge" }, [], "a");
  const other = new FakeElement({ href: "/journal?q=oak" }, [], "a");
  const foreign = new FakeElement({ href: "https://other.test/search?q=oak" }, [], "a");
  const { win, root } = page(t, "/search?q=oak", { children: [own, absolute, other, foreign] });
  const store = startPage(root, win);
  const states = [];
  store.on("stateChange", (state) => states.push(state));
  await settle();

  const events = [click(own.children[0]), click(absolute), click(own, { ctrlKey: true }), click(own, { metaKey: true }), click(own, { shiftKey: true }),
    click(own, { button: 1 }), click(other), click(foreign), click(own, { defaultPrevented: true })];
  for (const event of events) root.dispatch("click", event);

  assert.deepEqual(states, [{ q: "oak", page: 2, filters: { brand: ["Hart", "Anvil"] } }, { q: "gouge", page: 1, filters: {} }]);
  assert.ok(events.slice(0, -1).every((event) => !event.defaultPrevented));
});

test("a GET form to this page inside the root reports the state its fields carry, a range's sides as one value; other forms report nothing", async (t) => {
  const field = (name, value) => Object.assign(new FakeElement({ name }, [], "input"), { value });
  const range = new FakeElement({ method: "get" }, [field("q", "oak"), field("brand", "Hart"), field("price.min", " 10 "), field("price.max", ""), field("sid", COMPACT_ID)], "form");
  const cleared = new FakeElement({}, [field("q", "oak"), field("price", "..5"), field("price.min", ""), field("price.max", "")], "form");
  const elsewhere = new FakeElement({ action: "/journal" }, [field("q", "oak")], "form");
  const posted = new FakeElement({ method: "post" }, [field("q", "oak")], "form");
  const { win, root } = page(t, "/search?q=oak", { children: [range, cleared, elsewhere, posted] });
  const store = startPage(root, win);
  const states = [];
  store.on("stateChange", (state) => states.push(state));
  await settle();

  const events = [range, cleared, elsewhere, posted].map((form) => ({ type: "submit", target: form, defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } }));
  for (const event of events) root.dispatch("submit", event);

  assert.deepEqual(states, [{ q: "oak", page: 1, filters: { brand: ["Hart"], price: ["10.."] } }, { q: "oak", page: 1, filters: {} }]);
  assert.ok(events.every((event) => !event.defaultPrevented));
});

test("a submit-on-change form submits when its select changes and hides its submit button; a form without the marker does neither", async (t) => {
  const form = (attributes) => {
    const select = new FakeElement({ name: "sort" }, [], "select");
    const input = new FakeElement({ name: "q" }, [], "input");
    const button = new FakeElement({ type: "submit" }, [], "button");
    const element = new FakeElement({ method: "get", ...attributes }, [input, select, button], "form");
    element.submits = 0;
    element.requestSubmit = () => element.submits++;
    return { element, select, input, button };
  };
  const marked = form({ "data-lucene-suite-submit-on-change": "" });
  const plain = form({});
  const { win, root } = page(t, "/search?q=oak", { children: [marked.element, plain.element] });
  startPage(root, win);
  await settle();

  for (const { element, select, input } of [marked, plain]) {
    element.dispatch("change", { type: "change", target: select });
    element.dispatch("change", { type: "change", target: input });
  }

  assert.deepEqual([marked.element.submits, marked.button.hidden], [1, true]);
  assert.deepEqual([plain.element.submits, plain.button.hidden], [0, undefined]);
});

test("on load, a submit-on-change form outside any root (the filters widget's sort) submits on change like one inside the page root, once even with the module loaded twice", async (t) => {
  const form = () => {
    const select = new FakeElement({ name: "sort" }, [], "select");
    const button = new FakeElement({ type: "submit" }, [], "button");
    const element = new FakeElement({ method: "get", "data-lucene-suite-submit-on-change": "" }, [select, button], "form");
    element.submits = 0;
    element.requestSubmit = () => element.submits++;
    return { element, select, button };
  };
  const inside = form();
  const outside = form();
  const { win, root } = page(t, "/search?q=oak", { children: [inside.element] });
  // The results widget's root and, next to it, the filters widget's sort; the document has finished loading.
  const document = new FakeElement({}, [root, outside.element], "html");
  document.readyState = "complete";
  const saved = Object.fromEntries(["document", "location"].map((name) => [name, Object.getOwnPropertyDescriptor(globalThis, name)]));
  for (const [name, value] of [["document", document], ["location", win.location]]) {
    Object.defineProperty(globalThis, name, { configurable: true, writable: true, value });
  }
  t.after(() => {
    for (const [name, descriptor] of Object.entries(saved)) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor);
      else delete globalThis[name];
    }
  });
  await import("../src/lucene-suite-search.ts?submit-on-change-first");
  await import("../src/lucene-suite-search.ts?submit-on-change-second");
  await settle();

  for (const { element, select } of [inside, outside]) element.dispatch("change", { type: "change", target: select });

  assert.deepEqual([inside.element.submits, inside.button.hidden], [1, true]);
  assert.deepEqual([outside.element.submits, outside.button.hidden], [1, true]);
});

test("starting a root again binds no second handler, and a root swapped in for it (as htmx does) starts once with the URL pushed for it", async (t) => {
  const { name, calls } = recorder();
  const link = () => new FakeElement({ href: "?q=oak&page=2" }, [], "a");
  const firstLink = link();
  const firstPlugin = new FakeElement({ "data-lucene-suite-plugin": name });
  const { win, root } = page(t, "/search?q=oak", { children: [firstLink, firstPlugin] });
  const store = startPage(root, win);
  const states = [];
  store.on("stateChange", (state) => states.push(state.q));
  assert.equal(startPage(root, win), store);
  await settle();
  root.dispatch("click", click(firstLink));

  // htmx pushes the next page's URL, then the module starts the root it swapped in, also on a history restore that brings the same root back.
  win.location.search = "?q=gouge";
  const nextLink = link();
  const nextPlugin = new FakeElement({ "data-lucene-suite-plugin": name });
  const next = page(t, "/search?q=gouge", { children: [nextLink, nextPlugin] }).root;
  const nextStore = startPage(next, win);
  assert.equal(startPage(next, win), nextStore);
  nextStore.on("stateChange", (state) => states.push(state.q));
  await settle();
  next.dispatch("click", click(nextLink));

  assert.notEqual(nextStore, store);
  assert.deepEqual(states, ["oak", "oak"]);
  assert.deepEqual(calls.filter(([kind]) => kind === "render").map(([, element, view]) => [element, view.state.q]), [[firstPlugin, "oak"], [nextPlugin, "gouge"]]);
});

test("a root removed from the page is dropped: a plugin defined after its replacement started binds only in the replacement", async (t) => {
  const name = `page-late-${++pluginCount}`;
  const oldElement = new FakeElement({ "data-lucene-suite-plugin": name });
  const { win, root } = page(t, "/search?q=oak", { children: [oldElement] });
  startPage(root, win);
  await settle();
  root.remove();
  const newElement = new FakeElement({ "data-lucene-suite-plugin": name });
  const next = page(t, "/search?q=gouge", { children: [newElement] }).root;
  startPage(next, win);
  await settle();

  const calls = [];
  definePlugin(name, { mount: (element) => calls.push(["mount", element]), render: (element) => calls.push(["render", element]) });

  assert.deepEqual(calls, [["mount", newElement], ["render", newElement]]);
});
