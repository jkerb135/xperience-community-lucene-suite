// Wishlist page: lists the products saved in this browser through the Suite's search core, which searches the store endpoint for the
// saved SKUs. The server cannot list them itself, because the wishlist is never sent to it except as this request. The root is untracked
// and ignores the page URL, so nothing is recorded and the list shows only what this browser saved.
import { definePlugin, start } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { wishlistCard } from "./heartwood-cards.js";
import { load } from "./heartwood-wishlist.js";

/**
 * Shows the empty-wishlist message with a link to the shop.
 * @param {Element} status The status line.
 */
function showEmpty(status) {
  const shop = document.createElement("a");
  shop.href = "/shop";
  shop.textContent = "Browse the shop";
  status.replaceChildren("Your wishlist is empty. ", shop, ".");
}

// The status line: loading, the count of saved products, the empty message (nothing saved, or every saved product has left the catalog
// since it was saved), or the error.
definePlugin("heartwood-wishlist-status", {
  render(element, view) {
    if (view.status === "loading") element.textContent = "Loading your wishlist…";
    else if (view.status === "notSearched") showEmpty(element);
    else if (view.status !== "ok") element.textContent = "Your wishlist could not be loaded. Try again in a moment.";
    else {
      const count = view.response.hits?.length ?? 0;
      if (count === 0) showEmpty(element);
      else element.textContent = count === 1 ? "1 saved product" : `${count} saved products`;
    }
  },
});

// The saved products, as product cards with brand, price and stock.
definePlugin("heartwood-wishlist-hits", createHitsPlugin({ render: wishlistCard, listClass: "hw-panels hw-panels--results" }));

const root = document.querySelector("[data-hw-wishlist-page]");
const saved = load();
// Without saved products the root stays not searched (the empty message) and sends nothing.
if (root && saved.length > 0) start(root).refine("sku", saved);
