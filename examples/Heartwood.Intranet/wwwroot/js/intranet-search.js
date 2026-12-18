// The intranet's search page: one request to the federated search answers the pages and the documents the member may open. Each group of the
// response renders into the section whose data-intranet-group names its search, through the Suite's hits plugin, which builds every link and
// text with DOM APIs. Above the groups goes one Did you mean; under each group, a link to its search's own page, which pages through the rest.
import { createHitsPlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-hits.js";
import { moreResultsUrl, pickDidYouMean } from "./intranet-federated.js";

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
 * Writes one group's result into its section: the number of results, the hits, then a "More results" link when the group has a next page;
 * a group whose search failed says so.
 * @param {Element} section The group's section, whose data-intranet-more names its search's own page.
 * @param {any} result The group's search response.
 */
function renderGroup(section, result) {
  const total = section.querySelector("[data-intranet-total]");
  const list = section.querySelector("[data-intranet-hits]");
  const more = section.querySelector("[data-intranet-more-link]");
  const url = moreResultsUrl(result, section.getAttribute("data-intranet-more") ?? "");
  more.href = url ?? "";
  more.hidden = url === null;
  if (result?.status !== "ok") {
    total.textContent = "This part of the search is unavailable right now.";
    list.replaceChildren();
    return;
  }
  total.textContent = result.totalHits === 1 ? "1 result" : `${result.totalHits} results`;
  hits.render(list, { status: "ok", response: result, state: { q: result.query, page: 1, filters: {} } }, /** @type {any} */ (null));
}

/**
 * Shows the response's one Did you mean above the groups, or hides the line when no group suggests anything.
 * @param {Element} root The results container. @param {any} body The federated response, or null when the request failed.
 */
function renderDidYouMean(root, body) {
  const line = root.querySelector("[data-intranet-did-you-mean]");
  const suggestion = pickDidYouMean(body, location.pathname);
  line.hidden = suggestion === null;
  if (suggestion === null) return;
  const anchor = line.querySelector("a");
  anchor.href = suggestion.url;
  anchor.textContent = suggestion.text;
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
    renderDidYouMean(root, body);
    for (const section of sections) {
      renderGroup(section, body.groups?.find((group) => group.name === section.getAttribute("data-intranet-group"))?.result);
    }
    root.hidden = false;
  } catch (error) {
    console.error("Intranet search failed.", error);
    renderDidYouMean(root, null);
    for (const section of sections) renderGroup(section, null);
    root.hidden = false;
  }
}
