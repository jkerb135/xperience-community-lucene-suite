// The htmx search page: htmx swaps in a new search root after each boosted request. Its history cache is off (the page's htmx-config), so Back
// and Forward reload the page and the Suite starts that root itself, as on any first load; this starts each root htmx swaps in. startPage
// reads the URL, so it runs on htmx:afterSettle, after htmx 2 has pushed the new URL (it pushes before swapping). A root already started is
// left as it is, so nothing binds twice.
import { startPage } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";

/** Starts every search root in the page; startPage returns the existing store for a root it already started. */
const startRoots = () => document.querySelectorAll("[data-lucene-suite-page]").forEach((root) => startPage(root));

document.addEventListener("htmx:afterSettle", startRoots);
