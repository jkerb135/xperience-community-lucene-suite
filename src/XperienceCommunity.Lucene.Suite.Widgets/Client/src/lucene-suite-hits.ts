// Lucene Suite hits: a plugin for the search core that renders an endpoint response's hits through the page's renderers, one per
// projected content type. The plugin builds the list and the links, with the result reference and the attributes the click script reads,
// so page code never writes them. Everything is built with DOM APIs; nothing is parsed as HTML.
import { editQuery, isGuid } from "./lucene-suite.ts";
import "./lucene-suite-results.ts";
import type { SearchPlugin, SearchStore, SearchView } from "./lucene-suite-search.ts";

/** What a renderer gets besides the hit. */
export type HitContext = {
  /** Returns the hit's link (by default to `hit.data.url`), or null when the URL is not safe. */
  link: (url?: unknown) => HTMLAnchorElement | null;
  /** Builds elements. */
  document: Document;
  /** The search's response. */
  response: any;
  /** The search's store. */
  store: SearchStore;
};

/** Returns the content of the hit's list item, or null to skip the hit. */
export type HitRenderer = (hit: any, context: HitContext) => Node | null;

/** The options of `createHitsPlugin`. */
export type HitsOptions = {
  renderers?: Record<string, HitRenderer>;
  render?: HitRenderer;
  empty?: (view: SearchView, document: Document) => string | Node | null;
  listClass?: string;
};

/**
 * Whether a URL may be used as a link: a site path (not `//host`) or an http(s) URL.
 * @param url The URL.
 */
const isSafeUrl = (url: unknown): url is string => typeof url === "string" && (/^\/(?![/\\])/.test(url) || /^https?:\/\//i.test(url));

/**
 * The link of a hit. A tracked hit (string `sr`, GUID `itemGuid`, whole `position` from 1) gets `sr` set in the URL's query (the fragment
 * stays last, an existing `sr` is replaced) and the click attributes: item, position and, when `hit.data.title` is a non-empty string, the
 * title. Any other hit gets a plain link with no click attribute.
 * @param hit A hit of the endpoint's response.
 * @param document The document that creates the anchor.
 * @param url The link's URL; `hit.data.url` by default.
 * @returns A new anchor without content; null when the URL is missing or not a site path or http(s) URL.
 */
export function hitLink(hit: any, document: Document, url: unknown = hit?.data?.url): HTMLAnchorElement | null {
  if (!isSafeUrl(url)) return null;
  const link = document.createElement("a");
  const tracked = typeof hit?.sr === "string" && isGuid(hit.itemGuid) && Number.isInteger(hit.position) && hit.position >= 1;
  if (!tracked) {
    link.setAttribute("href", url);
    return link;
  }
  // The result reference lets the landing page attribute a conversion to this result. A relative URL stays relative.
  link.setAttribute("href", editQuery(url, (params) => params.set("sr", hit.sr)));
  link.setAttribute("data-lucene-suite-item", hit.itemGuid);
  link.setAttribute("data-lucene-suite-position", String(hit.position));
  // The click's title is the hit's title, not whatever else the renderer puts in the link (price, category).
  const title = hit.data?.title;
  if (typeof title === "string" && title.trim() !== "") link.setAttribute("data-lucene-suite-title", title);
  return link;
}

/**
 * Creates a plugin for `definePlugin` that renders the hits of each response as one ordered list. Each hit renders through the renderer of
 * its `type`, else `render`; a hit without a renderer, or whose renderer returns null, is skipped; a renderer that throws is logged and
 * its hit skipped. Positions are the server's, so clicks record the right position. The list is marked for the click script when the
 * response has a search ID and sequence (with the root's events URL and the response's query); an untracked list has no Suite attribute.
 * Statuses: `ok` renders the list, or `empty`'s text or node when nothing renders; `loading` keeps the previous content; any other status
 * clears the element.
 * @param options Renderers by content type, the default renderer, the empty content, and the list's class.
 * @returns The plugin.
 */
export function createHitsPlugin({ renderers = {}, render, empty, listClass }: HitsOptions = {}): SearchPlugin {
  return {
    /**
     * Replaces the element's content with the view's hits, its empty content, or nothing, by status.
     * @param element The bound element. @param view The view.
     * @param store The root's store, passed on to renderers.
     */
    render(element: Element, view: SearchView, store: SearchStore) {
      if (view.status === "loading") return;
      if (view.status !== "ok") {
        element.replaceChildren();
        return;
      }
      const document = element.ownerDocument;
      const response = view.response;
      const items = [];
      for (const hit of Array.isArray(response?.hits) ? response.hits : []) {
        const renderer = Object.hasOwn(renderers, hit?.type) ? renderers[hit.type] : render;
        if (typeof renderer !== "function") continue;
        try {
          const content = renderer(hit, { link: (url = hit?.data?.url) => hitLink(hit, document, url), document, response, store });
          if (!content) continue;
          const item = document.createElement("li");
          item.append(content);
          items.push(item);
        } catch (error) {
          console.error("Lucene Suite hits: a renderer failed; its hit is skipped.", hit, error);
        }
      }
      if (items.length === 0) {
        const content = empty?.(view, document);
        element.replaceChildren(...(content == null ? [] : [content]));
        return;
      }
      const list = document.createElement("ol");
      if (listClass) list.className = listClass;
      list.setAttribute("role", "list");
      if (typeof response.searchId === "string" && response.searchId !== "" && Number.isInteger(response.sequence)) {
        // The click script records clicks on tracked links inside this list.
        list.setAttribute("data-lucene-suite-results", "");
        const events = element.closest("[data-lucene-suite-endpoint], [data-lucene-suite-page]")?.getAttribute("data-lucene-suite-events");
        if (events) list.setAttribute("data-lucene-suite-events", events);
        list.setAttribute("data-lucene-suite-search", response.searchId);
        list.setAttribute("data-lucene-suite-sequence", String(response.sequence));
        if (typeof response.query === "string" && response.query !== "") list.setAttribute("data-lucene-suite-query", response.query);
      }
      list.append(...items);
      element.replaceChildren(list);
    },
  };
}
