// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-cards.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";

import { createHitsPlugin } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot/lucene-suite-hits.js";
import { FakeElement } from "../../../../src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/fake-dom.ts";
import { articleCard, PRODUCT_TYPE, productCard, wishlistCard } from "./heartwood-cards.js";

const SEARCH_ID = "8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b";

/** Renders hits through the hits plugin with the given renderers; returns the list items. */
function render(options, hits) {
  const element = new FakeElement();
  createHitsPlugin(options).render(element, { status: "ok", response: { searchId: SEARCH_ID, sequence: 1, hits }, state: {} }, {});
  return element.querySelectorAll("li");
}

/** The texts of an item's meta line. */
const meta = (li) => li.querySelector("p").elements.map((span) => span.textContent);

test("search cards: the product name links with the hit's title as the click title; untitled hits are skipped, unsafe URLs unlinked", () => {
  const tracked = { itemGuid: "1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b", position: 2, sr: "ref.2" };
  const [product, article, unlinked] = render({ renderers: { [PRODUCT_TYPE]: productCard }, render: articleCard }, [
    { type: PRODUCT_TYPE, ...tracked, data: { title: "Spindle gouge", url: "/shop/gouge", image: "/img/g.jpg", category: "Tools", price: "£42" } },
    { type: "Heartwood.JournalPage", data: { title: "Bowl finishing", url: "/journal/bowl", summary: "Oil or wax?" } },
    { type: PRODUCT_TYPE, data: { url: "/shop/untitled" } },
    { type: PRODUCT_TYPE, data: { title: "Lathe", url: "javascript:alert(1)", price: "£900" } },
  ]);

  const link = product.querySelector("a");
  const href = new URL(link.getAttribute("href"), "https://heartwood.test");
  assert.deepEqual([href.pathname, href.searchParams.get("sr"), link.getAttribute("data-lucene-suite-title"), link.textContent], ["/shop/gouge", "ref.2", "Spindle gouge", "Spindle gouge"]);
  assert.deepEqual(meta(product), ["Tools", "£42"]);
  assert.deepEqual([meta(article), article.elements.at(-1).textContent], [["Journal"], "Oil or wax?"]);
  assert.deepEqual([unlinked.querySelector("a"), unlinked.textContent], [null, "LatheProduct £900"]);
});

test("wishlist cards show brand, price and stock, and name a product without a title", () => {
  const [inStock, later] = render({ render: wishlistCard }, [
    { type: PRODUCT_TYPE, data: { title: "Spindle gouge", url: "/shop/gouge", brand: "Hart", price: "£42", inStock: true } },
    { type: PRODUCT_TYPE, data: { title: null, url: "/shop/x", inStock: false } },
  ]);

  assert.deepEqual([meta(inStock), meta(later), later.querySelector("a").textContent], [["Hart", "£42", "In stock"], ["Ships later"], "Saved product"]);
});
