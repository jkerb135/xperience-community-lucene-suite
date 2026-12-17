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
 * The link of a hit. A tracked hit (string `sr`, GUID `itemGuid`, whole `position` from 1) gets `sr` set in the URL's query (the fragment
 * stays last, an existing `sr` is replaced) and the click attributes: item, position and, when `hit.data.title` is a non-empty string, the
 * title. Any other hit gets a plain link with no click attribute.
 * @param hit A hit of the endpoint's response.
 * @param document The document that creates the anchor.
 * @param url The link's URL; `hit.data.url` by default.
 * @returns A new anchor without content; null when the URL is missing or not a site path or http(s) URL.
 */
export declare function hitLink(hit: any, document: Document, url?: unknown): HTMLAnchorElement | null;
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
export declare function createHitsPlugin({ renderers, render, empty, listClass }?: HitsOptions): SearchPlugin;
