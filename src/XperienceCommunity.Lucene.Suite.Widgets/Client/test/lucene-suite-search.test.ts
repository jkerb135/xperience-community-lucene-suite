import assert from "node:assert/strict";
import test from "node:test";

import { carriedUrl, definePlugin, pageUrl, readState, start } from "../src/lucene-suite-search.ts";
import { fakeDocument, FakeElement } from "./fake-dom.ts";

const SETTINGS = { textChangeTimeoutMs: 2000, typoOneEditMinLength: 4, typoTwoEditMinLength: 8, deepBackspaceRatio: 0.5 };
const SERVER_ID = "8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b";

let pluginCount = 0;
let pageCount = 0;
/** Defines a plugin under a fresh name that records every render; returns the name and the renders. */
function recorder() {
  const name = `recorder-${++pluginCount}`;
  const renders = [];
  definePlugin(name, { render: (element, view) => renders.push(view) });
  return { name, renders };
}

/** A JSON answer of the endpoint. */
const answer = (body, status = 200) => ({ ok: status >= 200 && status < 300, status, json: async () => body });

/** An ok envelope for a request URL, echoing its text, with a Did you mean and a brand filter entry. */
const envelope = (url, extra = {}) => {
  const params = new URL(url, "https://shop.test").searchParams;
  return {
    status: "ok", query: params.get("q") ?? "", searchId: params.get("sid"), sequence: Number(params.get("seq")) || null, hits: [],
    didYouMean: { text: "oak chisel", query: `?q=oak%20chisel&dym=${SERVER_ID}` },
    filters: [{ name: "brand", identifier: "Test.Facet", label: "Brand", options: [] }], ...extra,
  };
};

/**
 * A fake window at a page URL whose fetch answers with `respond`, and a root inside it. Settings come from the global fetch; each page has
 * its own events URL, since settings are kept per URL. `referrer` is the page that opened this one; `state` the current history entry's
 * state; `storage` the tab's sessionStorage (none by default, so every access throws). `replaces` lists address bar rewrites only.
 */
function page(t, url, { attributes = {}, children = [], respond = (request) => answer(envelope(request)), settings = () => answer(SETTINGS), referrer, state = null, storage }: any = {}): { win: any, root: any, requests: any[], pushes: string[], replaces: string[], back: (url: string, state?: any) => void } {
  t.mock.method(globalThis, "fetch", async () => settings());
  const target = new URL(url, "https://shop.test");
  const location = { origin: "https://shop.test", pathname: target.pathname, search: target.search };
  const requests = [], pushes = [], replaces = [], listeners = [];
  /** Moves the fake location to a URL. */
  const move = (next: string) => {
    const moved = new URL(next, "https://shop.test");
    Object.assign(location, { pathname: moved.pathname, search: moved.search });
  };
  const win = {
    location,
    sessionStorage: storage,
    ...(referrer !== undefined && { document: { referrer } }),
    history: {
      state,
      pushState(entryState, _title, next) {
        move(next);
        this.state = entryState;
        pushes.push(next);
      },
      replaceState(entryState, _title, next) {
        const moved = next !== location.pathname + location.search;
        move(next);
        this.state = entryState;
        if (moved) replaces.push(next);
      },
    },
    addEventListener: (type, listener) => type === "popstate" && listeners.push(listener),
    fetch: (request, init) => {
      const target = new URL(request, "https://shop.test");
      requests.push(Object.assign(target.searchParams, { init, path: target.origin + target.pathname }));
      return respond(request, init);
    },
  };
  const root = new FakeElement({
    "data-lucene-suite-endpoint": "/api/search", "data-lucene-suite-filters": "brand price", "data-lucene-suite-events": `/lucenesuite/events/${++pageCount}`,
    "data-lucene-suite-initial": "none", ...attributes,
  }, children);
  const back = (to, entryState = null) => {
    const moved = new URL(to, "https://shop.test");
    Object.assign(location, { pathname: moved.pathname, search: moved.search });
    win.history.state = entryState;
    listeners.forEach((listener) => listener());
  };
  return { win, root, requests, pushes, replaces, back };
}

/** Lets pending promises and the deferred start run. */
const settle = async () => {
  for (let i = 0; i < 10; i++) await new Promise((resolve) => setImmediate(resolve));
};

/** The tracking keys of a request. */
const tracking = (request) => ({ sid: request.get("sid"), seq: request.get("seq"), submit: request.get("submit") });

test("URL state: text, page and repeated declared keys are read; undeclared keys are never sent and survive every change", async (t) => {
  const { win, root, requests, pushes } = page(t, "/search?q=oak&page=2&brand=Hart&brand=Anvil&utm_source=mail&f.type=Tool&sid=x&dym=y");
  const store = start(root, win);
  await settle();
  await store.refine("price", "..50");

  assert.deepEqual(readState("?q=+oak+&page=2&brand=Hart&brand=Anvil&brand=&other=1", ["brand"]), { q: "oak", page: 2, filters: { brand: ["Hart", "Anvil"] } });
  assert.deepEqual([...requests[0].keys()], ["q", "page", "brand", "brand", "sid", "seq", "submit"]);
  assert.deepEqual(pushes, ["/search?utm_source=mail&f.type=Tool&q=oak&brand=Hart&brand=Anvil&price=..50"]);
});

test("interpretation: the answer's interpreted search becomes the state, so a removed filter keeps the other filter, the words left and nl=off", async (t) => {
  const interpretation = { filters: [{ name: "brand", label: "Brand", values: ["Hart"] }, { name: "price", label: "Price", values: ["..50"] }], text: "mallet" };
  const { win, root, requests, replaces } = page(t, "/search?q=a+hart+mallet+under+50+dollars", {
    respond: (request) => answer(envelope(request, requests.length === 1 ? { interpretation } : {})),
  });
  const store = start(root, win);
  await settle();
  await store.refine("brand", null);

  assert.deepEqual(store.state, { q: "mallet", page: 1, filters: { price: ["..50"] }, nl: "off" });
  assert.deepEqual(replaces, ["/search?q=mallet&brand=Hart&price=..50&nl=off"]);
  assert.deepEqual([requests[1].get("q"), requests[1].getAll("brand"), requests[1].get("price"), requests[1].get("nl")], ["mallet", [], "..50", "off"]);
});

test("language: endpoint requests carry the root's nearest lang, else the document's, canonical and only when valid; the address bar never does", async (t) => {
  const { win, root, requests, pushes } = page(t, "/search?q=oak");
  const section = new FakeElement({ lang: "DE-de" }, [root]);
  const store = start(root, win);
  await settle();
  section.removeAttribute("lang");
  win.document = { documentElement: { lang: "en-GB" } };
  await store.refine("brand", "Hart");
  win.document = { documentElement: { lang: "" } };
  await store.refine("brand", "Anvil");
  win.document = { documentElement: { lang: "de_DE" } };
  await store.refine("brand", "Hart");

  assert.deepEqual(requests.map((request) => request.get("lang")), ["de-DE", "en-GB", null, null]);
  assert.ok(pushes.length > 0 && pushes.every((url) => !new URL(url, "https://shop.test").searchParams.has("lang")));
});

test("pageUrl keeps foreign keys and drops request-only keys", () => {
  const url = pageUrl({ pathname: "/s", search: "?a=1&seq=2&submit=1&nl=off&q=old" }, { q: "new", page: 3, filters: { brand: ["Hart"], other: ["x"] } }, ["brand"]);
  assert.equal(url, "/s?a=1&q=new&page=3&brand=Hart");
});

test("empty root without text or filter sends nothing and renders notSearched", async (t) => {
  const { name, renders } = recorder();
  const { win, root, requests } = page(t, "/search?utm_source=mail", { children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
  start(root, win);
  await settle();

  assert.equal(requests.length, 0);
  assert.deepEqual(renders.map((view) => [view.status, view.response]), [["notSearched", null]]);
});

test("empty root with text searches once on load as a submit with a new search ID", async (t) => {
  const { win, root, requests } = page(t, "/search?q=gouge");
  start(root, win);
  await settle();

  assert.equal(requests.length, 1);
  assert.match(requests[0].get("sid"), /^[0-9a-f-]{36}$/);
  assert.deepEqual([requests[0].get("q"), requests[0].get("seq"), requests[0].get("submit")], ["gouge", "1", "1"]);
});

test("takeover root sends nothing on load and its first change continues the server's search", async (t) => {
  const { win, root, requests } = page(t, "/search?q=gouge", { attributes: { "data-lucene-suite-search-id": SERVER_ID, "data-lucene-suite-sequence": "3" } });
  root.attributes.delete("data-lucene-suite-initial");
  const store = start(root, win);
  await settle();
  const before = requests.length;
  await store.refine("brand", ["Hart"]);

  assert.equal(before, 0);
  assert.deepEqual(tracking(requests[0]), { sid: SERVER_ID, seq: "4", submit: null });
});

test("refine, clear and setPage send one request each in the same search, reset the page and push one entry each", async (t) => {
  const { win, root, requests, pushes } = page(t, "/search?q=gouge&page=3");
  const store = start(root, win);
  await settle();
  await store.refine("brand", ["Hart", "Anvil"]);
  await store.setPage(2);
  await store.clear("brand");
  await store.setPage(2);
  await store.refine("price", "..50");
  await store.clear();

  const sid = requests[0].get("sid");
  assert.deepEqual(requests.map(tracking), ["1", "2", "3", "4", "5", "6", "7"].map((seq, i) => ({ sid, seq, submit: i === 0 ? "1" : null })));
  assert.deepEqual(requests.map((request) => request.get("page")), ["3", null, "2", null, "2", null, null]);
  assert.deepEqual(pushes, [
    "/search?q=gouge&brand=Hart&brand=Anvil", "/search?q=gouge&page=2&brand=Hart&brand=Anvil", "/search?q=gouge", "/search?q=gouge&page=2",
    "/search?q=gouge&price=..50", "/search?q=gouge",
  ]);
});

test("a form submit sends submit=1, and submitting the same text again starts a new search", async (t) => {
  const input = { value: " oak " };
  const { win, root, requests, pushes } = page(t, "/search?brand=Hart");
  start(root, win);
  await settle();
  let prevented = 0;
  const submit = () => root.dispatch("submit", { target: { elements: { namedItem: (name) => (name === "q" ? input : null) } }, preventDefault: () => prevented++ });
  submit();
  await settle();
  submit();
  await settle();

  assert.equal(prevented, 2);
  assert.deepEqual(requests.slice(1).map((request) => [request.get("q"), request.get("brand"), request.get("seq"), request.get("submit")]),
    [["oak", null, "1", "1"], ["oak", null, "1", "1"]]);
  assert.notEqual(requests[1].get("sid"), requests[2].get("sid"));
  assert.deepEqual(pushes, ["/search?q=oak"]);
});

test("Back and Forward search the URL's state in the same search without pushing history", async (t) => {
  const { win, root, requests, pushes, back } = page(t, "/search?q=gouge&utm_source=mail");
  const store = start(root, win);
  await settle();
  await store.refine("brand", "Hart");
  // The landing URL as the visitor arrived, with the search keys before a foreign key.
  back("/search?q=gouge&utm_source=mail");
  await settle();

  assert.equal(pushes.length, 1);
  assert.deepEqual(store.state, { q: "gouge", page: 1, filters: {} });
  assert.deepEqual(requests.map(tracking).at(-1), { sid: requests[0].get("sid"), seq: "3", submit: null });
});

test("latest wins: a superseded request is aborted and its answer never renders", async (t) => {
  const { name, renders } = recorder();
  const pending: ((value?: any) => void)[] = [];
  const { win, root, requests } = page(t, "/search?q=gouge", {
    children: [new FakeElement({ "data-lucene-suite-plugin": name })],
    respond: (request) => new Promise((resolve) => pending.push(() => resolve(answer(envelope(request))))),
  });
  const store = start(root, win);
  await settle();
  const first = store.refine("brand", "Hart");
  await settle();
  const second = store.refine("brand", "Anvil");
  await settle();
  const busyWhileSecondRuns = root.getAttribute("aria-busy");
  pending.forEach((resolve) => resolve());
  await Promise.all([first, second]);

  assert.deepEqual(requests.map((request) => request.init.signal.aborted), [true, true, false]);
  assert.equal(busyWhileSecondRuns, "true");
  assert.equal(root.getAttribute("aria-busy"), "false");
  assert.deepEqual(renders.filter((view) => view.status === "ok").map((view) => view.state.filters.brand), [["Anvil"]]);
});

for (const [label, respond, expected] of [
  ["400", () => answer({}, 400), "invalid"],
  ["500", () => answer({}, 500), "unavailable"],
  ["network error", () => Promise.reject(new TypeError("offline")), "unavailable"],
  ["non-JSON body", () => ({ ok: true, status: 200, json: () => Promise.reject(new SyntaxError("<html>")) }), "unavailable"],
  ["endpoint unavailable", (request) => answer(envelope(request, { status: "unavailable" })), "unavailable"],
]) {
  test(`${label} renders ${expected}, fires afterSearch and clears aria-busy`, async (t) => {
    const { name, renders } = recorder();
    const { win, root } = page(t, "/search?q=gouge", { respond, children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
    const after = [];
    start(root, win).on("afterSearch", (view) => after.push(view.status));
    await settle();

    assert.deepEqual(renders.map((view) => view.status), ["loading", expected]);
    assert.deepEqual(after, [expected]);
    assert.equal(root.getAttribute("aria-busy"), "false");
  });
}

test("followDidYouMean searches the suggestion as a new submitted search marked with dym", async (t) => {
  const { win, root, requests } = page(t, "/search?q=oak+chisle&brand=Hart");
  const store = start(root, win);
  await settle();
  await store.followDidYouMean();

  const last = requests.at(-1);
  assert.deepEqual([last.get("q"), last.get("brand"), last.get("dym"), last.get("submit")], ["oak chisel", null, SERVER_ID, "1"]);
});

test("hooks fire stateChange, beforeSearch then afterSearch; a throwing hook is logged and stops nothing; unsubscribe works", async (t) => {
  const errors = t.mock.method(console, "error", () => {});
  const { win, root, requests } = page(t, "/search?q=gouge");
  const store = start(root, win);
  const calls = [];
  store.on("stateChange", () => { throw new Error("hook bug"); });
  const off = store.on("stateChange", (state) => calls.push(["stateChange", state.filters.brand]));
  store.on("beforeSearch", (state) => calls.push(["beforeSearch", state.filters.brand]));
  store.on("afterSearch", (view) => calls.push(["afterSearch", view.status]));
  await settle();
  await store.refine("brand", "Hart");
  off();
  await store.refine("brand", "Anvil");

  assert.deepEqual(calls, [
    ["beforeSearch", undefined], ["afterSearch", "ok"],
    ["stateChange", ["Hart"]], ["beforeSearch", ["Hart"]], ["afterSearch", "ok"],
    ["beforeSearch", ["Anvil"]], ["afterSearch", "ok"],
  ]);
  assert.equal(requests.length, 3);
  assert.equal(errors.mock.callCount(), 2);
});

test("plugins bind by marker and by filter identifier, bind late, and a throwing plugin leaves the others rendered", async (t) => {
  const errors = t.mock.method(console, "error", () => {});
  const marker = recorder();
  const broken = `broken-${++pluginCount}`;
  definePlugin(broken, { render: () => { throw new Error("plugin bug"); } });
  const mounted = [];
  const facet = { name: "", renders: [] };
  const late = `late-${++pluginCount}`;
  const lateRenders = [];
  const { win, root } = page(t, "/search?q=gouge", {
    children: [
      new FakeElement({ "data-lucene-suite-plugin": broken }),
      new FakeElement({ "data-lucene-suite-plugin": marker.name }),
      new FakeElement({ "data-lucene-suite-filter": "brand" }),
      new FakeElement({ "data-lucene-suite-plugin": late }),
    ],
  });
  definePlugin("Test.Facet", { mount: (element) => mounted.push(element.getAttribute("data-lucene-suite-filter")), render: (_, view) => facet.renders.push(view) });
  start(root, win);
  await settle();
  definePlugin(late, { render: (_, view) => lateRenders.push(view.status) });

  assert.throws(() => definePlugin(marker.name, { render() {} }), /already defined/);
  assert.deepEqual(marker.renders.map((view) => view.status), ["loading", "ok"]);
  assert.deepEqual(mounted, ["brand"]);
  assert.deepEqual(facet.renders.map((view) => [view.status, view.filter.label]), [["ok", "Brand"]]);
  assert.deepEqual(lateRenders, ["ok"]);
  assert.equal(errors.mock.callCount(), 2);
});

test("a second history-syncing root runs without history and logs an error; a history=none root never touches the URL", async (t) => {
  const errors = t.mock.method(console, "error", () => {});
  const { win, root, pushes, requests, back } = page(t, "/search?q=gouge");
  const second = new FakeElement({ ...Object.fromEntries(root.attributes) });
  const quiet = new FakeElement({ ...Object.fromEntries(root.attributes), "data-lucene-suite-history": "none" });
  start(root, win);
  const secondStore = start(second, win);
  const quietStore = start(quiet, win);
  await settle();
  await secondStore.refine("brand", "Hart");
  await quietStore.setPage(2);
  const sent = requests.length;
  back("/search?q=other");
  await settle();

  assert.equal(errors.mock.callCount(), 1);
  assert.deepEqual(pushes, []);
  assert.equal(requests.length, sent + 1);
  assert.deepEqual([secondStore.state.q, quietStore.state.q], ["gouge", "gouge"]);
});

test("no-op changes send nothing, push nothing and fire no hook", async (t) => {
  const { win, root, requests, pushes, back } = page(t, "/search?q=gouge&brand=Hart&page=2");
  const store = start(root, win);
  await settle();
  const hooks = [];
  for (const hook of ["beforeSearch", "afterSearch", "stateChange"] as const) store.on(hook, () => hooks.push(hook));
  await store.refine("brand", ["Hart"]);
  await store.clear("price");
  await store.setPage(2);
  back("/search?q=gouge&brand=Hart&page=2#reviews");
  await settle();

  assert.deepEqual([requests.length, pushes.length, hooks.length], [1, 0, 0]);
});

test("a failed settings load is retried before the next request; requests meanwhile carry no sid or seq", async (t) => {
  const warnings = t.mock.method(console, "warn", () => {});
  let settingsCalls = 0;
  const { win, root, requests } = page(t, "/search?q=gouge", {
    settings: () => (++settingsCalls <= 2 ? answer({}, 503) : answer(SETTINGS)),
  });
  const store = start(root, win);
  await settle();
  await store.refine("brand", "Hart");

  assert.equal(settingsCalls, 3);
  assert.deepEqual(tracking(requests[0]), { sid: null, seq: null, submit: "1" });
  assert.deepEqual([tracking(requests[1]).seq, requests[1].has("sid")], ["1", true]);
  assert.equal(warnings.mock.callCount(), 1);
});

for (const [label, searchId, expected] of [["an untracked endpoint logs nothing", null, 0], ["a tracking endpoint warns once", SERVER_ID, 1]]) {
  test(`a root without an events URL sends no sid or seq; ${label}`, async (t) => {
    const warnings = t.mock.method(console, "warn", () => {});
    const { win, root, requests } = page(t, "/search?q=gouge", { respond: (request) => answer(envelope(request, { searchId, sequence: searchId && 1 })) });
    root.attributes.delete("data-lucene-suite-events");
    const store = start(root, win);
    await settle();
    await store.setPage(2);
    await store.setPage(3);

    assert.deepEqual(requests.map(tracking), [{ sid: null, seq: null, submit: "1" }, { sid: null, seq: null, submit: null }, { sid: null, seq: null, submit: null }]);
    assert.equal(warnings.mock.callCount(), expected);
  });
}

test("a change right after start replaces the load step: one request, and no notSearched view", async (t) => {
  for (const url of ["/search?q=gouge", "/search"]) {
    const { name, renders } = recorder();
    const { win, root, requests } = page(t, url, { children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
    start(root, win).refine("brand", "Hart");
    await settle();

    assert.deepEqual(requests.map((request) => [request.get("q"), request.get("brand")]), [[url.includes("q=") ? "gouge" : null, "Hart"]], url);
    assert.deepEqual(renders.map((view) => view.status), ["loading", "ok"], url);
  }
});

test("an ignore root starts empty on a URL with search keys, sends nothing on load, never pushes and ignores Back; a none root reads the URL", async (t) => {
  const { name, renders } = recorder();
  const { win, root, requests, pushes, back } = page(t, "/wishlist?q=gouge&brand=Hart",
    { attributes: { "data-lucene-suite-history": "ignore" }, children: [new FakeElement({ "data-lucene-suite-plugin": name })] });
  const none = new FakeElement({ ...Object.fromEntries(root.attributes), "data-lucene-suite-history": "none" });
  const store = start(root, win);
  const noneStore = start(none, win);
  await settle();
  const onLoad = requests.length;
  await store.refine("brand", "Anvil");
  back("/wishlist?q=other");
  await settle();

  assert.deepEqual(noneStore.state, { q: "gouge", page: 1, filters: { brand: ["Hart"] } });
  assert.equal(onLoad, 1);
  assert.deepEqual(renders[0], { status: "notSearched", response: null, state: { q: "", page: 1, filters: {} } });
  assert.deepEqual(store.state, { q: "", page: 1, filters: { brand: ["Anvil"] } });
  assert.deepEqual([requests.length, pushes.length], [2, 0]);
});

test("a second copy of the module shares roots and plugins: starting a root again sends nothing, and its plugins render there", async (t) => {
  const copy = await import("../src/lucene-suite-search.ts?second-copy");
  const { win, root, requests } = page(t, "/search?q=gouge", { children: [new FakeElement({ "data-lucene-suite-plugin": "copy-plugin" })] });
  const renders = [];
  copy.definePlugin("copy-plugin", { render: (element, view) => renders.push(view.status) });
  const store = start(root, win);
  assert.equal(copy.start(root, win), store);
  await settle();

  assert.equal(requests.length, 1);
  assert.deepEqual(renders, ["loading", "ok"]);
  assert.throws(() => definePlugin("copy-plugin", { render() {} }));
});

test("carried links follow the history root's state: own path and other keys stay, only the listed keys change; only this site's get the step", async (t) => {
  const { win, root, requests } = page(t, "/search/js?q=gouge");
  const switcher = new FakeElement({ "data-lucene-suite-carry": "q page", href: "/search/mvc?q=gouge&tab=2" }, [], "a");
  const filtered = new FakeElement({ "data-lucene-suite-carry": "q brand", href: "https://other.test/all?q=old" }, [], "a");
  win.document = new FakeElement({}, [switcher, filtered]);
  const store = start(root, win);
  await settle();
  await store.refine("brand", "Hart");
  await store.setPage(2);
  win.document.children.length = 0;

  assert.equal(switcher.getAttribute("href"), `/search/mvc?tab=2&q=gouge&page=2&sid=${requests[0].get("sid")}&seq=3`);
  assert.equal(filtered.getAttribute("href"), "https://other.test/all?q=old", "the visitor's search stays on this site");
  assert.equal(carriedUrl("/a?q=x", { q: "", page: 1, filters: {} }, [], ["q", "sid"]), "/a");
});

test("a search handed over from the site continues at the URL's sequence as the submit, then without the keys in the address bar", async (t) => {
  const { win, root, requests, replaces } = page(t, `/search/js?q=gouge&sid=${SERVER_ID}&seq=3&submit=1&utm_source=mail`, { referrer: "https://shop.test/" });
  const store = start(root, win);
  await settle();
  await store.refine("brand", "Hart");

  assert.deepEqual(requests.map(tracking), [{ sid: SERVER_ID, seq: "3", submit: "1" }, { sid: SERVER_ID, seq: "4", submit: null }]);
  assert.deepEqual(replaces, ["/search/js?q=gouge&utm_source=mail"]);
});

for (const [label, query, referrer] of [
  ["a sid that is not a GUID", "sid=nope&seq=3", "https://shop.test/"],
  ["the empty GUID", `sid=${"0".repeat(32)}&seq=3`, "https://shop.test/"],
  ["a seq of 0", `sid=${SERVER_ID}&seq=0`, "https://shop.test/"],
  ["no referrer", `sid=${SERVER_ID}&seq=3&submit=1`, ""],
  ["a referrer from another site", `sid=${SERVER_ID}&seq=3&submit=1`, "https://mail.example/inbox"],
]) {
  test(`${label} starts a new search and removes the keys from the address bar`, async (t) => {
    const { win, root, requests, replaces } = page(t, `/search/js?q=gouge&${query}`, { referrer });
    start(root, win);
    await settle();

    assert.notEqual(requests[0].get("sid"), SERVER_ID);
    assert.deepEqual([requests[0].get("seq"), requests[0].get("submit")], ["1", "1"]);
    assert.deepEqual(replaces, ["/search/js?q=gouge"]);
  });
}

for (const [label, query, referrer, sent] of [
  ["a Did you mean link from the site is credited with dym on the load search", `dym=${SERVER_ID}`, "https://shop.test/search?q=guoge", SERVER_ID],
  ["a Did you mean link from another site is not credited", `dym=${SERVER_ID}`, "https://mail.example/inbox", null],
  ["an empty-GUID dym is not credited", `dym=${"0".repeat(32)}`, "https://shop.test/", null],
]) {
  test(`${label}, and dym leaves the address bar`, async (t) => {
    const { win, root, requests, replaces } = page(t, `/search/js?q=gouge&${query}`, { referrer });
    start(root, win);
    await settle();

    assert.deepEqual([requests[0].get("dym"), requests[0].get("q")], [sent, "gouge"]);
    assert.deepEqual(replaces, ["/search/js?q=gouge"]);
  });
}

/** A section root on the journal endpoint following the given keys; it declares its own `topic` filter and has an events URL it must ignore. */
const section = (follow = "q", attributes = {}) => new FakeElement({
  "data-lucene-suite-endpoint": "/api/journal", "data-lucene-suite-filters": "brand topic", "data-lucene-suite-follow": follow,
  "data-lucene-suite-events": "/lucenesuite/events/section", ...attributes,
});

/** A request's search and tracking keys and its record-off header, for comparing follower requests. */
const sent = (request) => ({
  q: request.get("q"), page: request.get("page"), brand: request.get("brand"), topic: request.get("topic"),
  sid: request.get("sid"), seq: request.get("seq"), submit: request.get("submit"), dym: request.get("dym"),
  record: request.init.headers["Lucene-Suite-Record"] ?? null,
});

/** A request of the journal section with its keys; the rest null and the record-off header sent. */
const journal = (keys) => ({ q: null, page: null, brand: null, topic: null, sid: null, seq: null, submit: null, dym: null, record: "off", ...keys });

/** Submits a root's search form with a text, as the visitor's Enter does. */
const submitText = (root, q) => root.dispatch("submit", { target: { elements: { namedItem: () => ({ value: q }) } }, preventDefault() {} });

test("a follower takes the leader's text on load and after refine, submit and Back, with page 1 and its own filters, never touching the URL", async (t) => {
  const { win, root, requests, pushes, back } = page(t, "/search?q=bowl&brand=Hart&topic=care");
  const follower = section();
  // Started before the leader, as when it comes first in the document.
  const followerStore = start(follower, win);
  const leader = start(root, win);
  await settle();
  await followerStore.refine("topic", "care");
  await followerStore.setPage(2);
  const pushesBySection = pushes.length;
  await leader.refine("brand", "Anvil");
  submitText(root, "oil");
  await settle();
  back("/search?q=bowl&brand=Anvil");
  await settle();

  const journalRequests = requests.filter((request) => request.path.endsWith("/api/journal")).map(sent);
  assert.deepEqual(journalRequests, [
    journal({ q: "bowl" }),
    journal({ q: "bowl", topic: "care" }),
    journal({ q: "bowl", topic: "care", page: "2" }),
    journal({ q: "oil", topic: "care" }),
    journal({ q: "bowl", topic: "care" }),
  ]);
  assert.equal(pushesBySection, 0);
  assert.equal(win.location.search, "?q=bowl&brand=Anvil");
});

test("a follower never sends submit or dym, even after the leader's Did you mean or its own", async (t) => {
  const { win, root, requests } = page(t, "/search?q=oak+chisle");
  const followerStore = start(section(), win);
  const leader = start(root, win);
  await settle();
  await leader.followDidYouMean();
  await settle();
  await followerStore.followDidYouMean();

  const leaderLast = requests.filter((request) => request.path.endsWith("/api/search")).at(-1);
  assert.deepEqual([leaderLast.get("dym"), leaderLast.get("submit")], [SERVER_ID, "1"]);
  assert.deepEqual(requests.filter((request) => request.path.endsWith("/api/journal")).map(sent), [
    journal({ q: "oak chisle" }), journal({ q: "oak chisel" }), journal({ q: "oak chisel" }),
  ]);
});

test("a follower sends the record-off header only to an endpoint of the page's origin", async (t) => {
  const { win, root, requests } = page(t, "/search?q=bowl");
  start(section("q", { "data-lucene-suite-endpoint": "https://journal.example/api/journal" }), win);
  start(root, win);
  await settle();

  const crossOrigin = requests.find((request) => request.path === "https://journal.example/api/journal");
  const leaderRequest = requests.find((request) => request.path === "https://shop.test/api/search");
  assert.deepEqual([crossOrigin.get("q"), crossOrigin.init.headers["Lucene-Suite-Record"]], ["bowl", undefined]);
  assert.equal(leaderRequest.init.headers["Lucene-Suite-Record"], undefined);
});

test("a followed key that is not declared by both roots logs one error naming it; the other keys follow", async (t) => {
  const errors = [];
  t.mock.method(console, "error", (message) => errors.push(message));
  const { win, root, requests } = page(t, "/search?q=bowl");
  start(section("q brand colour price"), win);
  const leader = start(root, win);
  await settle();
  await leader.refine("brand", "Hart");
  await settle();

  assert.equal(errors.length, 2);
  assert.match(errors[0], /"colour"/);
  assert.match(errors[1], /"price"/);
  assert.deepEqual(requests.filter((request) => request.path.endsWith("/api/journal")).map(sent), [journal({ q: "bowl" }), journal({ q: "bowl", brand: "Hart" })]);
});

test("a follower without a leader logs one error and reads the page URL once", async (t) => {
  const errors = [];
  t.mock.method(console, "error", (message) => errors.push(message));
  const { win, requests, back } = page(t, "/search?q=bowl&topic=care");
  start(section(), win);
  await settle();
  back("/search?q=oil");
  await settle();

  assert.equal(errors.length, 1);
  assert.deepEqual(requests.map(sent), [journal({ q: "bowl", topic: "care" })]);
});

test("a 429 is waited out, never dropped: the change is sent again after Retry-After, and the budget's other endpoints wait too", async (t) => {
  // Mocked from a fixed instant, so the wait recorded here has passed for the tests that follow on the real clock.
  t.mock.timers.enable({ apis: ["Date", "setTimeout"], now: 1_000_000 });
  const { name, renders } = recorder();
  let limited = true;
  const { win, root, requests } = page(t, "/search?q=bowl", {
    children: [new FakeElement({ "data-lucene-suite-plugin": name })],
    respond: (request) => (limited && request.includes("/api/search")
      ? { ok: false, status: 429, headers: new Headers({ "Retry-After": "3", "Lucene-Suite-Limit": "searches" }), json: async () => ({}) }
      : answer(envelope(request))),
  });
  start(root, win);
  await settle();
  limited = false;
  const other = start(new FakeElement({ "data-lucene-suite-endpoint": "/api/other", "data-lucene-suite-filters": "brand", "data-lucene-suite-history": "ignore", "data-lucene-suite-initial": "none" }), win);
  const pending = other.refine("brand", "Hart");
  await settle();
  const whileWaiting = requests.map((request) => request.path);
  t.mock.timers.tick(3000);
  await settle();
  await pending;

  assert.deepEqual(whileWaiting, ["https://shop.test/api/search"]);
  assert.deepEqual(requests.map((request) => request.path), ["https://shop.test/api/search", "https://shop.test/api/search", "https://shop.test/api/other"]);
  assert.deepEqual(renders.map((view) => view.status), ["loading", "ok"]);
});

/** The `history.state` key of the step an entry shows. */
const STEP = "XperienceCommunity.LuceneSuite.step";

/** A tab's sessionStorage; a failing one throws on every access, as when the browser blocks storage. */
function tabStorage(failing = false) {
  const items = new Map();
  /** Throws when the storage is failing. */
  const check = () => {
    if (failing) throw new Error("SecurityError: storage is blocked");
  };
  return {
    getItem: (key) => (check(), items.get(key) ?? null),
    setItem: (key, value) => (check(), void items.set(key, String(value))),
  };
}

test("a recorded answer is kept in its history entry next to the site's keys, without changing the URL", async (t) => {
  const { win, root, requests, replaces } = page(t, "/search?q=gouge", { state: { scroll: 40 } });
  const store = start(root, win);
  await settle();
  const landing = win.history.state;
  await store.refine("brand", "Hart");

  const sid = requests[0].get("sid");
  assert.deepEqual(landing, { scroll: 40, [STEP]: { searchId: sid, sequence: 1 } });
  assert.deepEqual(win.history.state, { [STEP]: { searchId: sid, sequence: 2 } });
  assert.deepEqual([win.location.search, replaces], ["?q=gouge&brand=Hart", []]);
});

test("a history state the site set to a string is left alone", async (t) => {
  const { win, root, requests } = page(t, "/search?q=gouge", { state: "site-tab" });
  start(root, win);
  await settle();

  assert.equal(requests.length, 1);
  assert.equal(win.history.state, "site-tab");
});

test("a superseded answer arriving last is not kept; the current one is", async (t) => {
  const pending = [];
  const { win, root, requests } = page(t, "/search", {
    respond: (request) => new Promise((resolve) => pending.push(() => resolve(answer(envelope(request))))),
  });
  start(root, win);
  await settle();
  submitText(root, "oak");
  await settle();
  submitText(root, "oak");
  await settle();
  pending[1]();
  await settle();
  pending[0]();
  await settle();

  assert.notEqual(requests[0].get("sid"), requests[1].get("sid"));
  assert.deepEqual(win.history.state, { [STEP]: { searchId: requests[1].get("sid"), sequence: 1 } });
});

test("an untracked answer and a follower's answer keep nothing in the history entry", async (t) => {
  const { win, root } = page(t, "/search?q=gouge", { respond: (request) => answer(envelope(request, { searchId: null, sequence: null })) });
  start(root, win);
  await settle();
  const untracked = win.history.state;

  // The journal answer arrives after the leader's and carries a step, as a misconfigured endpoint might.
  const followed = page(t, "/search?q=bowl", {
    respond: async (request) => {
      if (!request.includes("/api/journal")) return answer(envelope(request));
      await settle();
      return answer(envelope(request, { searchId: SERVER_ID, sequence: 9 }));
    },
  });
  start(followed.root, followed.win);
  start(section(), followed.win);
  await settle();
  await settle();

  assert.equal(untracked, null);
  assert.deepEqual(followed.win.history.state, { [STEP]: { searchId: followed.requests.find((request) => request.path.endsWith("/api/search")).get("sid"), sequence: 1 } });
});

/**
 * A tab that sent (S,1) "lathe", (S,2) a filter and (S,3) page 2, keeping each entry's state.
 */
async function lathe(t, storage): Promise<{ first: ReturnType<typeof page>, store: any, entries: any[], sid: string }> {
  const first = page(t, "/search?q=lathe", { storage });
  const store = start(first.root, first.win);
  await settle();
  const entries = [first.win.history.state];
  await store.refine("brand", "Hart");
  entries.push(first.win.history.state);
  await store.setPage(2);
  entries.push(first.win.history.state);
  return { first, store, entries, sid: first.requests[0].get("sid") };
}

for (const failing of [false, true]) {
  const next = failing ? "a new search" : "high-water + 1";
  test(`Back inside the page resends each entry's step without submit, and the next change sends ${next}`, async (t) => {
    const { first, store, entries, sid } = await lathe(t, tabStorage(failing));
    first.back("/search?q=lathe&brand=Hart", entries[1]);
    await settle();
    first.back("/search?q=lathe", entries[0]);
    await settle();
    await store.refine("brand", "Anvil");

    const sent = first.requests.map(tracking);
    assert.deepEqual(sent.slice(0, 5), [
      { sid, seq: "1", submit: "1" }, { sid, seq: "2", submit: null }, { sid, seq: "3", submit: null },
      { sid, seq: "2", submit: null }, { sid, seq: "1", submit: null },
    ]);
    if (failing) assert.deepEqual([sent[5].sid !== sid, sent[5].seq, sent[5].submit], [true, "1", null]);
    else assert.deepEqual(sent[5], { sid, seq: "4", submit: null });
  });

  test(`a reload on an older entry resends its step without submit or dym, and the next change sends ${next}`, async (t) => {
    const storage = tabStorage(failing);
    const { entries, sid } = await lathe(t, storage);
    const reload = page(t, `/search?q=lathe&dym=${SERVER_ID}`, { storage, state: entries[0], referrer: "https://shop.test/search?q=lathe" });
    const store = start(reload.root, reload.win);
    await settle();
    await store.refine("brand", "Anvil");

    const [resent, change] = reload.requests;
    assert.deepEqual([tracking(resent), resent.get("dym")], [{ sid, seq: "1", submit: null }, null]);
    if (failing) assert.deepEqual([change.get("sid") !== sid, change.get("seq")], [true, "1"]);
    else assert.deepEqual(tracking(change), { sid, seq: "4", submit: null });
  });
}

test("a server-rendered root ignores the entry's step on load", async (t) => {
  const { win, root, requests } = page(t, "/search?q=gouge", {
    attributes: { "data-lucene-suite-search-id": SERVER_ID, "data-lucene-suite-sequence": "5" },
    state: { [STEP]: { searchId: SERVER_ID, sequence: 2 } },
  });
  root.attributes.delete("data-lucene-suite-initial");
  start(root, win);
  await settle();

  assert.equal(requests.length, 0);
});

for (const [label, step] of [
  ["a search ID that is not a GUID", { searchId: "nope", sequence: 2 }],
  ["the empty GUID", { searchId: "0".repeat(32), sequence: 2 }],
  ["a sequence of 0", { searchId: SERVER_ID, sequence: 0 }],
  ["a fractional sequence", { searchId: SERVER_ID, sequence: 1.5 }],
  ["a sequence above the server's range", { searchId: SERVER_ID, sequence: 2147483648 }],
]) {
  test(`an entry step with ${label} is ignored: the load starts a new submitted search`, async (t) => {
    const { win, root, requests } = page(t, "/search?q=gouge", { state: { [STEP]: step }, storage: tabStorage() });
    start(root, win);
    await settle();

    assert.notEqual(requests[0].get("sid"), SERVER_ID);
    assert.deepEqual([requests[0].get("seq"), requests[0].get("submit")], ["1", "1"]);
  });
}

test("a carry link hands the shown step over without submit; the target resends it and continues after it", async (t) => {
  const storage = tabStorage();
  const source = page(t, "/search/js?q=gouge", { storage });
  const switcher = new FakeElement({ "data-lucene-suite-carry": "q", href: "/search/mvc" }, [], "a");
  source.win.document = new FakeElement({}, [switcher]);
  const store = start(source.root, source.win);
  await settle();
  await store.refine("brand", "Hart");
  const href = switcher.getAttribute("href");
  source.win.document.children.length = 0;

  const sid = source.requests[0].get("sid");
  const target = page(t, href, { storage, referrer: "https://shop.test/search/js?q=gouge&brand=Hart" });
  const targetStore = start(target.root, target.win);
  await settle();
  await targetStore.setPage(2);

  assert.equal(href, `/search/mvc?q=gouge&sid=${sid}&seq=2`);
  assert.deepEqual(target.requests.map(tracking), [{ sid, seq: "2", submit: null }, { sid, seq: "3", submit: null }]);
});

test("carry links lose sid and seq when the page shows an untracked answer", async (t) => {
  const { win, root } = page(t, "/search/js?q=gouge", {
    respond: (request) => answer(envelope(request, request.includes("brand=") ? { searchId: null, sequence: null } : {})),
  });
  const switcher = new FakeElement({ "data-lucene-suite-carry": "q brand", href: "/search/mvc" }, [], "a");
  win.document = new FakeElement({}, [switcher]);
  const store = start(root, win);
  await settle();
  const tracked = switcher.getAttribute("href");
  await store.refine("brand", "Hart");
  win.document.children.length = 0;

  assert.match(tracked, /&sid=[0-9a-f-]{36}&seq=1$/);
  assert.equal(switcher.getAttribute("href"), "/search/mvc?q=gouge&brand=Hart");
});

/** Defines a plugin that renders its element anew from a list of attributes, one link each; returns its name. */
function rebuilder(links, prepare = (_element) => {}) {
  const name = `rebuilder-${++pluginCount}`;
  definePlugin(name, {
    render(element) {
      prepare(element);
      element.replaceChildren(...links().map((attributes) => new FakeElement({ href: "#", ...attributes }, [], "a")));
    },
  });
  return name;
}

// Bug: a keyboard visitor who uses a filter or page link is thrown to the top of the page when the results change.
test("a render that rebuilds the focused control moves focus to its replacement by key, by id, or to the plugin's element", async (t) => {
  const quoted = `brand:6" "fine" 'x'\\]`;
  let links = [{ "data-lucene-suite-focus": "brand:Hart" }, { "data-lucene-suite-focus": quoted }, { id: "next" }, { id: "gone", "data-lucene-suite-focus": "gone" }];
  // Another root earlier in the page repeats the key.
  const other = new FakeElement({ "data-lucene-suite-endpoint": "/api/other" }, [new FakeElement({ href: "#", "data-lucene-suite-focus": quoted }, [], "a")]);
  const element = new FakeElement({ "data-lucene-suite-plugin": rebuilder(() => links) });
  const { win, root } = page(t, "/search?q=oak", { children: [element] });
  new FakeElement({}, [other, root], "body");
  const store = start(root, win);
  await settle();

  for (const [index, key, value] of [[1, "data-lucene-suite-focus", quoted], [2, "id", "next"]]) {
    const before = element.elements[index];
    before.focus();
    await store.refine("brand", `value-${index}`);
    const after = fakeDocument.activeElement;
    assert.notEqual(after, before);
    assert.equal(after.getAttribute(key), value);
    assert.ok(root.contains(after));
  }

  element.elements[3].focus();
  links = links.slice(0, 3);
  await store.refine("brand", "last");
  assert.equal(fakeDocument.activeElement, element);
  assert.equal(element.getAttribute("tabindex"), "-1");
});

// Bug: the core takes the focus away from the search box while the visitor types, or from a place a plugin chose.
test("a render leaves focus alone outside the root, on an element that survives, and where a plugin put it", async (t) => {
  const outside = new FakeElement({}, [], "button");
  const kept = new FakeElement({ "data-lucene-suite-focus": "kept" }, [], "button");
  const chosen = new FakeElement({}, [], "button");
  let choose = false;
  const element = new FakeElement({ "data-lucene-suite-plugin": rebuilder(() => [{ "data-lucene-suite-focus": "link" }]) });
  const chooser = new FakeElement({ "data-lucene-suite-plugin": rebuilder(() => [], () => choose && chosen.focus()) });
  const { win, root } = page(t, "/search?q=oak", { children: [element, kept, chosen, chooser] });
  new FakeElement({}, [outside, root], "body");
  const store = start(root, win);
  await settle();

  for (const focused of [outside, kept]) {
    focused.focus();
    await store.refine("brand", `value-${focused === kept}`);
    assert.equal(fakeDocument.activeElement, focused);
  }
  element.elements[0].focus();
  choose = true;
  await store.refine("brand", "chosen");
  assert.equal(fakeDocument.activeElement, chosen);
});
