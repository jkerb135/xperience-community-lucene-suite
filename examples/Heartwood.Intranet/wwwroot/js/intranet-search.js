// The intranet's search page: one request to the federated search answers the pages and the documents the member may open. Each group of the
// response renders into the section whose data-intranet-group names its search, through the Suite's hits plugin, which builds every link and
// text with DOM APIs.
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";

/**
 * A hit: its title as the link (plain text when its URL is not safe), then its summary.
 * @param {any} hit The hit. @param {any} context The plugin's renderer context.
 * @returns {Node | null} The item's content; null for a hit without a title.
 */
function card(hit, { link, document }) {
  const title = hit?.data?.title;
  if (typeof title !== "string" || title === "") return null;
  const content = document.createDocumentFragment();
  const anchor = link();
  const heading = document.createElement("h3");
  if (anchor) {
    anchor.textContent = title;
    heading.append(anchor);
  } else {
    heading.textContent = title;
  }
  content.append(heading);
  if (typeof hit.data.summary === "string" && hit.data.summary !== "") {
    const summary = document.createElement("p");
    summary.textContent = hit.data.summary;
    content.append(summary);
  }
  return content;
}

const hits = createHitsPlugin({ render: card, empty: () => "Nothing matched." });

/**
 * Writes one group's result into its section: the number of results, then the hits; a group whose search failed says so.
 * @param {Element} section The group's section. @param {any} result The group's search response.
 */
function renderGroup(section, result) {
  const total = section.querySelector("[data-intranet-total]");
  const list = section.querySelector("[data-intranet-hits]");
  if (result?.status !== "ok") {
    total.textContent = "This part of the search is unavailable right now.";
    list.replaceChildren();
    return;
  }
  total.textContent = result.totalHits === 1 ? "1 result" : `${result.totalHits} results`;
  hits.render(list, { status: "ok", response: result, state: { q: result.query, page: 1, filters: {} } }, /** @type {any} */ (null));
}

const root = document.querySelector("[data-intranet-search]");
const query = new URLSearchParams(location.search).get("q")?.trim();
if (root && query) {
  const sections = [...root.querySelectorAll("[data-intranet-group]")];
  try {
    // The member's cookie goes with the request, so each group holds only what the member may open.
    const response = await fetch(`${root.getAttribute("data-intranet-search")}?q=${encodeURIComponent(query)}`, { headers: { Accept: "application/json" } });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const body = await response.json();
    for (const section of sections) {
      renderGroup(section, body.groups?.find((group) => group.name === section.getAttribute("data-intranet-group"))?.result);
    }
    root.hidden = false;
  } catch (error) {
    console.error("Intranet search failed.", error);
    for (const section of sections) renderGroup(section, null);
    root.hidden = false;
  }
}
