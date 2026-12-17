import assert from "node:assert/strict";
import test from "node:test";

import { createHitsPlugin, hitLink } from "../src/lucene-suite-hits.ts";
import { fakeDocument, FakeElement } from "./fake-dom.ts";

const SEARCH_ID = "8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b";
const ITEM = "1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b";

/** A tracked hit of a type at a position, linking to a URL. */
const hit = (type, position, url: unknown = `/p/${position}`, extra = {}) =>
  ({ type, itemGuid: ITEM, position, sr: `ref.${position}`, data: { title: `Hit ${position}`, url }, ...extra });

/** An ok view of hits from a tracked search. */
const ok = (hits, response = {}): any => ({ status: "ok", response: { status: "ok", searchId: SEARCH_ID, sequence: 2, query: "gouge", hits, ...response }, state: {} });

/** A renderer that returns the hit's link holding its title, or the title as text when unlinked; records the hits it saw. */
function titled(seen = []) {
  return (h, context) => {
    seen.push(h.position);
    const link = context.link();
    if (!link) return context.document.createTextNode(h.data.title);
    link.append(h.data.title);
    return link;
  };
}

/** A hits element inside a root with an events URL, and the element's render. */
function mount(options?) {
  const element = new FakeElement({ "data-lucene-suite-plugin": "hits" });
  new FakeElement({ "data-lucene-suite-endpoint": "/api/search", "data-lucene-suite-events": "/lucenesuite/events" }, [element]);
  const plugin = createHitsPlugin(options);
  return { element, render: (view) => plugin.render(element, view, {} as any) };
}

/** The attributes of an element as an object. */
const attrs = (element) => Object.fromEntries(element.attributes);

test("hits render through the renderer of their type, else the default; a null renderer result skips the hit", () => {
  const products = [], others = [];
  const { element, render } = mount({
    renderers: { "Test.Product": titled(products) },
    render: (h, context) => (h.position === 3 ? null : titled(others)(h, context)),
  });
  render(ok([hit("Test.Product", 1), hit("Test.Article", 2), hit("Test.Article", 3), hit("constructor", 4)]));

  assert.deepEqual([products, others], [[1], [2, 4]]);
  assert.deepEqual(element.querySelectorAll("li").map((li) => li.textContent), ["Hit 1", "Hit 2", "Hit 4"]);
});

test("an ok response renders one tracked list with the root's events URL and the response's search, sequence and query", () => {
  const { element, render } = mount({ render: titled(), listClass: "cards" });
  render(ok([hit("A", 1), hit("A", 2)]));

  const [list] = element.elements;
  assert.equal(element.elements.length, 1);
  assert.equal(list.tagName, "OL");
  assert.equal(list.className, "cards");
  assert.deepEqual(attrs(list), {
    role: "list", "data-lucene-suite-results": "", "data-lucene-suite-events": "/lucenesuite/events",
    "data-lucene-suite-search": SEARCH_ID, "data-lucene-suite-sequence": "2", "data-lucene-suite-query": "gouge",
  });
  assert.deepEqual(list.elements.map((li) => li.tagName), ["LI", "LI"]);
});

// Bug: clicks on a server-rendered page are not recorded, because the list has no events URL.
test("in a server-rendered page root the list is marked with that root's events URL", () => {
  const element = new FakeElement({ "data-lucene-suite-plugin": "hits" });
  new FakeElement({ "data-lucene-suite-page": "Store", "data-lucene-suite-events": "/shop/lucenesuite/events" }, [element]);
  createHitsPlugin({ render: titled() }).render(element, ok([hit("A", 1)]), {} as any);

  assert.equal(element.elements[0].getAttribute("data-lucene-suite-events"), "/shop/lucenesuite/events");
});

test("an untracked response gives a list and links without any Suite attribute", () => {
  const { element, render } = mount({ render: titled() });
  render(ok([{ type: "A", data: { title: "Plain", url: "/plain" } }], { searchId: null, sequence: null }));

  const [list] = element.elements;
  assert.deepEqual(attrs(list), { role: "list" });
  assert.deepEqual(attrs(list.querySelector("a")), { href: "/plain" });
});

test("statuses: ok without hits renders empty, loading keeps the list, the others clear it", () => {
  const { element, render } = mount({ render: titled(), empty: (view) => `Nothing for ${view.response.query}` });
  render(ok([]));
  const emptyText = element.textContent;
  for (const status of ["notSearched", "invalid", "unavailable"]) {
    render(ok([hit("A", 1)]));
    render({ status: "loading", response: null, state: {} });
    const kept = element.elements.length;
    render({ status, response: null, state: {} });
    assert.deepEqual([kept, element.children.length], [1, 0], status);
  }
  assert.equal(emptyText, "Nothing for gouge");
});

test("a renderer that throws for one hit is logged and the others render with their server positions", (t) => {
  const errors = t.mock.method(console, "error", () => {});
  const { element, render } = mount({ render: (h, context) => (h.position === 2 ? h.data.missing.title : titled()(h, context)) });
  render(ok([hit("A", 1), hit("A", 2), hit("A", 3)]));

  assert.equal(errors.mock.callCount(), 1);
  assert.deepEqual(element.querySelectorAll("a").map((a) => a.getAttribute("data-lucene-suite-position")), ["1", "3"]);
});

test("hitLink: a tracked hit gets sr through the URL and the click attributes, title only when it is a non-empty string", () => {
  const link = (url, extra = {}) => attrs(hitLink(hit("A", 4, url, extra), fakeDocument));
  assert.deepEqual(link("/p/4"), {
    href: "/p/4?sr=ref.4", "data-lucene-suite-item": ITEM, "data-lucene-suite-position": "4", "data-lucene-suite-title": "Hit 4",
  });
  assert.equal(link("/p?x=1").href, "/p?x=1&sr=ref.4");
  assert.equal(link("/journal/bowl#finishing").href, "/journal/bowl?sr=ref.4#finishing");
  assert.equal(link("/p?sr=old&x=1").href, "/p?sr=ref.4&x=1");
  assert.equal(link("https://shop.test/p").href, "https://shop.test/p?sr=ref.4");
  for (const title of ["", "  ", 5, null]) {
    assert.equal(link("/p", { data: { title, url: "/p" } })["data-lucene-suite-title"], undefined, String(title));
  }
});

test("hitLink: a hit without a string sr, a GUID item or a whole position from 1 gets a plain link; unsafe or missing URLs give null", () => {
  for (const extra of [{ sr: undefined }, { sr: 5 }, { itemGuid: undefined }, { itemGuid: "nope" }, { position: 0 }, { position: 1.5 }, { position: "2" }]) {
    assert.deepEqual(attrs(hitLink(hit("A", 2, "/p", extra), fakeDocument)), { href: "/p" }, JSON.stringify(extra));
  }
  for (const url of ["javascript:alert(1)", "//evil.test/p", "/\\evil.test", "p/relative", "", null, 5]) {
    assert.equal(hitLink(hit("A", 1, url), fakeDocument), null, String(url));
  }
  assert.equal(hitLink({ type: "A" }, fakeDocument), null);
  assert.equal(attrs(hitLink(hit("A", 1, "/p/1"), fakeDocument, "/other")).href, "/other?sr=ref.1");
});

test("a renderer's unsafe URL renders the hit unlinked", () => {
  const { element, render } = mount({ render: titled() });
  render(ok([hit("A", 1, "javascript:alert(1)"), hit("A", 2)]));

  assert.deepEqual(element.querySelectorAll("li").map((li) => [li.textContent, li.querySelector("a") !== null]), [["Hit 1", false], ["Hit 2", true]]);
});
