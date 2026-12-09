// The JavaScript search interface: reads the search state from the URL, fetches /search/api with the same query
// string and renders the JSON with DOM APIs. Filter, page and Did you mean links push history entries, so Back works.

const root = document.getElementById("hw-js-search");

/**
 * Creates an element with a class and optional text.
 * @param {string} tag @param {string} [className] @param {string} [text]
 */
function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

/**
 * Builds a same-page link that the click handler turns into a fetch instead of a navigation.
 * @param {string} query Query string starting with "?". @param {string} text
 */
function stateLink(query, text) {
  const link = el("a", "", text);
  link.href = location.pathname + query;
  link.rel = "nofollow";
  link.dataset.hwState = query;
  return link;
}

/** Renders one result panel; mirrors Views/Search/_Hit.cshtml. @param {any} hit */
function renderHit(hit) {
  const item = el("li", "hw-panel");
  const link = el("a", "hw-panel__link");
  link.href = hit.url;
  if (hit.tracked) {
    link.dataset.luceneSuiteItem = hit.itemGuid;
    link.dataset.luceneSuitePosition = String(hit.position);
  }
  if (hit.image) {
    const img = el("img", "hw-panel__img");
    Object.assign(img, { src: hit.image, alt: "", width: 600, height: 450, loading: "lazy" });
    link.append(img);
  }
  link.append(el("span", "hw-panel__name", hit.title));
  const meta = el("p", "hw-panel__meta");
  meta.append(el("span", "", hit.category ?? hit.type));
  if (hit.price) meta.append(" ", el("span", "hw-price", hit.price));
  item.append(link, meta);
  if (!hit.isProduct) item.append(el("p", "hw-panel__summary", hit.summary));
  return item;
}

/** Renders the filters column inside its disclosure. @param {any[]} facets */
function renderFacets(facets) {
  const nav = el("nav", "lucene-suite-facets");
  nav.setAttribute("aria-label", "Filters");
  for (const group of facets) {
    const section = el("section", "lucene-suite-facets__group");
    const list = el("ul", "lucene-suite-facets__list");
    for (const option of group.options) {
      const link = stateLink(option.query, "");
      link.className = "lucene-suite-facets__link" + (option.selected ? " lucene-suite-facets__link--selected" : "");
      if (option.selected) link.setAttribute("aria-current", "true");
      link.append(el("span", "lucene-suite-facets__label", option.label), el("span", "lucene-suite-facets__count", `(${option.count})`));
      const li = el("li");
      li.append(link);
      list.append(li);
    }
    section.append(el("h2", "lucene-suite-facets__title", group.label), list);
    nav.append(section);
  }
  // Same disclosure as the server-rendered interfaces: collapsed on narrow screens, open from 56rem up (CSS).
  const details = el("details", "hw-filters");
  const selected = facets.reduce((sum, group) => sum + group.options.filter(option => option.selected).length, 0);
  details.append(el("summary", "hw-filters__summary", selected > 0 ? `Filters (${selected} selected)` : "Filters"), nav);
  return details;
}

/** Replaces the results area with the search in `model`. @param {any} model */
function render(model) {
  const target = /** @type {HTMLElement} */ (root.querySelector(".hw-js-results"));
  /** @type {HTMLInputElement} */ (root.querySelector("input[name=q]")).value = model.query;
  target.textContent = "";
  const statusText = { invalid: "This search could not be run. Try different words or remove some filters.", unavailable: "Search is unavailable right now. Please try again later." };
  const status = String(model.status).toLowerCase();
  if (status === "notsearched") {
    target.append(el("p", "hw-empty", "Search the shop and the journal."));
    return;
  }
  if (statusText[status]) {
    target.append(el("p", "hw-results__status", statusText[status]));
    return;
  }
  const grid = el("div", "hw-grid");
  const side = el("div", "hw-col-3");
  side.append(renderFacets(model.facets));
  const main = el("section", "hw-col-9 hw-results");
  main.setAttribute("aria-label", "Search results");
  if (model.didYouMean) {
    const dym = el("p", "hw-dym", "Did you mean ");
    dym.append(stateLink(model.didYouMeanQuery, model.didYouMean), "?");
    main.append(dym);
  }
  const count = model.totalHits === 1 ? "1 result" : `${model.totalHits} results`;
  main.append(el("p", "hw-results__status", model.query ? `${count} for “${model.query}”` : count));
  if (model.hits.length === 0) {
    main.append(el("p", "hw-empty", "Nothing matched. Check the spelling or use fewer words."));
  } else {
    const list = el("ol", "hw-panels hw-panels--results");
    list.setAttribute("role", "list");
    // The Suite's click script reads these to send beacons for tracked links.
    list.setAttribute("data-lucene-suite-results", "");
    if (model.eventsUrl) list.dataset.luceneSuiteEvents = model.eventsUrl;
    list.dataset.luceneSuiteSearch = model.searchId ?? "";
    list.dataset.luceneSuiteSequence = String(model.sequence);
    list.append(...model.hits.map(renderHit));
    main.append(list);
  }
  if (model.pages.length > 1) {
    const pages = el("nav", "hw-pages");
    pages.setAttribute("aria-label", "Search results pages");
    for (const page of model.pages) {
      const link = stateLink(page.query, String(page.page));
      if (page.current) link.setAttribute("aria-current", "page");
      pages.append(link);
    }
    main.append(pages);
  }
  grid.append(side, main);
  target.append(grid);
}

let controller = /** @type {AbortController | null} */ (null);

/** Fetches and renders the search for a query string; a newer search cancels an older one. @param {string} query */
async function load(query) {
  controller?.abort();
  controller = new AbortController();
  const target = /** @type {HTMLElement} */ (root.querySelector(".hw-js-results"));
  target.setAttribute("aria-busy", "true");
  try {
    const response = await fetch(root.dataset.api + query, { signal: controller.signal, headers: { Accept: "application/json" } });
    if (!response.ok) throw new Error(String(response.status));
    render(await response.json());
  } catch (error) {
    if (/** @type {Error} */ (error).name === "AbortError") return;
    render({ status: "Unavailable", query: new URLSearchParams(query).get("q") ?? "" });
  } finally {
    target.setAttribute("aria-busy", "false");
  }
}

/** Records the new state in history and loads it. @param {string} query */
function go(query) {
  history.pushState(null, "", location.pathname + query);
  load(query);
}

if (root) {
  root.querySelector("form")?.addEventListener("submit", (event) => {
    event.preventDefault();
    const q = /** @type {HTMLInputElement} */ (root.querySelector("input[name=q]")).value.trim();
    go(q ? `?q=${encodeURIComponent(q)}` : "");
  });
  root.addEventListener("click", (event) => {
    const link = /** @type {HTMLAnchorElement | null} */ (/** @type {Element} */ (event.target).closest("a[data-hw-state]"));
    // Modified clicks open the URL in a new tab as usual; the server renders nothing there, so the page script loads it.
    if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0) return;
    event.preventDefault();
    go(link.dataset.hwState ?? "");
  });
  window.addEventListener("popstate", () => load(location.search));
  load(location.search);
}
