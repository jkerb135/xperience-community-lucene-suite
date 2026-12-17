// Click beacons for the server-rendered Lucene Suite results: reads the data attributes the results view renders.
import { isGuid, sendClick } from "./lucene-suite.ts";

/** An attribute's whole number within a range; null when it is missing, not a number or out of range. */
const int = (value: string | null, min: number, max: number) =>
  value != null && /^\d{1,10}$/.test(value) && +value >= min && +value <= max ? +value : null;

/**
 * Beacon text: whitespace collapsed, control characters and lone surrogates removed, cut to 100 UTF-16 units without
 * splitting a pair, so a click carrying both texts stays under the 1 KB body limit.
 */
export function clip(value: string | null | undefined) {
  const text = (value ?? "").replace(/\s+/g, " ").trim()
    .replace(/[\u0000-\u001f\u007f-\u009f]|[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/g, "")
    .slice(0, 100);
  return /[\ud800-\udbff]$/.test(text) ? text.slice(0, -1) : text;
}

/**
 * The click event of a tracked result link, or null when its attributes are missing or invalid.
 * Adds the list's query and the link's title when present; the server uses them only for the contact activity. The title is the link's
 * `data-lucene-suite-title`, else its text.
 */
export function clickPayload(link: Element): { searchId: string, sequence: number, itemGuid: string, position: number, query?: string, title?: string } | null {
  const list = link.closest("[data-lucene-suite-results]");
  const searchId = list?.getAttribute("data-lucene-suite-search") ?? "";
  const itemGuid = link.getAttribute("data-lucene-suite-item") ?? "";
  const sequence = int(list?.getAttribute("data-lucene-suite-sequence") ?? null, 1, 2147483647);
  const position = int(link.getAttribute("data-lucene-suite-position"), 1, 1000);
  const query = clip(list?.getAttribute("data-lucene-suite-query"));
  const title = clip(link.getAttribute("data-lucene-suite-title") ?? link.textContent);
  return isGuid(searchId) && isGuid(itemGuid) && sequence && position
    ? { searchId, sequence, itemGuid, position, ...(query && { query }), ...(title && { title }) }
    : null;
}

/**
 * Sends the click beacon of an activated tracked result link, then dispatches a bubbling `lucene-suite:hit-click` event on the link with
 * the click payload as its detail. A listener that throws is reported by the browser and stops nothing.
 * @param event A click, or an auxclick (middle button only).
 */
function onActivate(event: MouseEvent) {
  if (event.type === "auxclick" && event.button !== 1) return;
  const link = event.target instanceof Element ? event.target.closest("a[data-lucene-suite-item]") : null;
  const eventsUrl = link?.closest("[data-lucene-suite-results]")?.getAttribute("data-lucene-suite-events");
  const payload = link && eventsUrl ? clickPayload(link) : null;
  if (!payload) return;
  sendClick(eventsUrl as string, payload);
  (link as Element).dispatchEvent(new CustomEvent("lucene-suite:hit-click", { bubbles: true, detail: payload }));
}

/** Flag on globalThis set by the first copy of this module that registers its listeners. */
const REGISTERED = Symbol.for("XperienceCommunity.LuceneSuite.results.v1");

// A page can load this module twice (the results view with a version suffix, and an import from another module); only the first copy
// listens, so a click sends one beacon.
if (typeof document !== "undefined" && !(globalThis as any)[REGISTERED]) {
  (globalThis as any)[REGISTERED] = true;
  document.addEventListener("click", onActivate);
  document.addEventListener("auxclick", onActivate);
}
