// Wishlist: SKUs kept in this browser only (no cookie, no server state). Saving a product the visitor reached
// from a tracked search result also credits that result with a conversion.
import { parseResultReference, sendConversion } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";

/** localStorage key holding the saved SKUs as a JSON array. */
export const STORAGE_KEY = "hw-wishlist";

/** At most this many products: the SKU filter reads at most 20 values, so the wishlist page always lists every one. */
export const MAX_ITEMS = 20;

/** A stored value counts as a SKU only in this shape, so edited storage cannot put other text into the wishlist link. */
const SKU = /^[A-Za-z0-9-]{1,64}$/;

/**
 * Reads the saved SKUs from storage text, dropping anything that is not a SKU, duplicates and entries past the limit.
 * @param {string | null} text The stored JSON, or null when nothing is stored.
 * @returns {string[]} The valid SKUs, in saved order.
 */
export function parseList(text) {
  let raw;
  try {
    raw = JSON.parse(text ?? "[]");
  } catch {
    return [];
  }
  if (!Array.isArray(raw)) return [];
  return [...new Set(raw.filter((sku) => typeof sku === "string" && SKU.test(sku)))].slice(0, MAX_ITEMS);
}

/**
 * Adds or removes one SKU.
 * @param {string[]} list The current SKUs.
 * @param {string} sku The product's SKU.
 * @returns {{ list: string[], saved: boolean, full: boolean }} The new list; whether the SKU is now saved; whether a save was refused because the list is full.
 */
export function toggle(list, sku) {
  if (list.includes(sku)) return { list: list.filter((s) => s !== sku), saved: false, full: false };
  if (list.length >= MAX_ITEMS) return { list, saved: false, full: true };
  return { list: [...list, sku], saved: true, full: false };
}

/**
 * Returns a sender that sends the conversion for this page view's result reference at most once.
 * @param {string | null} sr The page URL's sr value.
 * @param {string} itemGuid The product page's indexed item GUID.
 * @param {(payload: object) => void} send Sends the conversion event.
 * @returns {() => boolean} Call on each save; returns whether a conversion was sent.
 */
export function conversionOnce(sr, itemGuid, send) {
  const reference = parseResultReference(sr);
  let sent = false;
  return () => {
    // Without a valid reference (opened directly, or a tampered value) there is no search to credit.
    if (sent || !reference || !itemGuid) return false;
    sent = true;
    send({ searchId: reference.searchId, sequence: reference.sequence, position: reference.position, itemGuid });
    return true;
  };
}

/** Reads the list, or an empty one when storage is unavailable (private mode, blocked storage). @returns {string[]} */
export function load() {
  try {
    return parseList(localStorage.getItem(STORAGE_KEY));
  } catch {
    return [];
  }
}

/** Stores the list; a storage failure keeps the change for this page only. @param {string[]} list */
function store(list) {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(list));
  } catch {
    // Nothing to do: the button still reflects the choice on this page.
  }
}

/** Shows the wishlist link's label (rendered by the server in the page's language) with the count, "Wishlist (n)", in the header once something is saved; the link itself goes to the wishlist page. @param {string[]} list */
function renderHeader(list) {
  const link = /** @type {HTMLAnchorElement | null} */ (document.querySelector("[data-hw-wishlist-link]"));
  if (!link) return;
  link.hidden = list.length === 0;
  link.textContent = `${link.dataset.label ?? "Wishlist"} (${list.length})`;
}

/**
 * Renders the save button into a product's container; the button exists only when this module runs.
 * @param {HTMLElement} box The container, whose data attributes hold the product and the texts in the page's language: `data-save`,
 *   `data-saved`, and `data-full` with {0} for the limit.
 */
function mountButton(box) {
  const sku = box.dataset.sku ?? "";
  if (!SKU.test(sku)) return;
  const convert = conversionOnce(new URL(location.href).searchParams.get("sr"), box.dataset.item ?? "",
    (payload) => box.dataset.events && sendConversion(box.dataset.events, payload));
  const { save = "", saved: savedText = "", full = "" } = box.dataset;
  const button = document.createElement("button");
  button.type = "button";
  button.className = "hw-wish";
  const note = document.createElement("p");
  note.className = "hw-wish__note";
  note.setAttribute("role", "status");
  const show = (/** @type {boolean} */ saved) => {
    button.setAttribute("aria-pressed", String(saved));
    button.textContent = saved ? savedText : save;
  };
  show(load().includes(sku));
  button.addEventListener("click", () => {
    const result = toggle(load(), sku);
    note.textContent = result.full ? full.replace("{0}", String(MAX_ITEMS)) : "";
    if (result.full) return;
    store(result.list);
    show(result.saved);
    renderHeader(result.list);
    if (result.saved) convert();
  });
  box.append(button, note);
}

if (typeof document !== "undefined") {
  renderHeader(load());
  document.querySelectorAll("[data-hw-wishlist]").forEach((box) => mountButton(/** @type {HTMLElement} */ (box)));
}
