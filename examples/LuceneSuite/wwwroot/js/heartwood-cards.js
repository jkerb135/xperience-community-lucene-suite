// Card renderers for the Suite's hits plugin, shared by the JavaScript search and the wishlist. Each returns the content of one result
// panel (mirroring Views/Search/_Hit.cshtml), built as text through DOM APIs; the plugin supplies the link with its click attributes.
// The header search box reuses its URL check and element helper.

/** Content type of product pages. */
export const PRODUCT_TYPE = "Heartwood.ProductPage";

/**
 * Whether a URL from the endpoint may be used as an image source: a site path or an http(s) URL.
 * @param {unknown} url The URL.
 * @returns {url is string}
 */
export const isSafeUrl = (url) => typeof url === "string" && (/^\/(?![/\\])/.test(url) || /^https?:\/\//i.test(url));

/**
 * Creates an element with a class and optional text.
 * @param {Document} document The document. @param {string} tag The tag name. @param {string} [className] The class.
 * @param {string} [text] The text.
 * @returns {HTMLElement}
 */
export function el(document, tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

/**
 * One panel: the image and name inside the hit's link (unlinked when its URL is not safe), then a meta line of the given texts.
 * @param {any} data The hit's projected data. @param {any} context The hits plugin's renderer context (its document and link).
 * @param {string} title The name shown.
 * @param {[unknown, string?][]} meta Texts of the meta line with an optional class; non-string or empty texts are left out, and the line
 *   is left out when none remain.
 * @returns {DocumentFragment} The panel's content.
 */
function panel(data, { document, link }, title, meta) {
  const content = document.createDocumentFragment();
  const head = [];
  if (isSafeUrl(data.image)) {
    const img = /** @type {HTMLImageElement} */ (el(document, "img", "hw-panel__img"));
    Object.assign(img, { src: data.image, alt: "", width: 600, height: 450, loading: "lazy" });
    head.push(img);
  }
  head.push(el(document, "span", "hw-panel__name", title));
  const anchor = link();
  if (anchor) {
    anchor.className = "hw-panel__link";
    anchor.append(...head);
    content.append(anchor);
  } else {
    content.append(...head);
  }
  const texts = meta.filter(([text]) => typeof text === "string" && text !== "");
  if (texts.length > 0) {
    const line = el(document, "p", "hw-panel__meta");
    texts.forEach(([text, className], i) => line.append(...(i > 0 ? [" "] : []), el(document, "span", className, /** @type {string} */ (text))));
    content.append(line);
  }
  return content;
}

/**
 * A search result for a product: image, name, category (or "Product") and price.
 * @param {any} hit A hit of the endpoint's response. @param {any} context The hits plugin's renderer context.
 * @returns {DocumentFragment | null} The panel's content, or null when the hit has no title.
 */
export function productCard(hit, context) {
  const data = hit?.data ?? {};
  if (typeof data.title !== "string" || data.title === "") return null;
  return panel(data, context, data.title, [[typeof data.category === "string" ? data.category : "Product"], [data.price, "hw-price"]]);
}

/**
 * A search result for a journal page or any other non-product hit: image, name, type (or "Journal") and summary.
 * @param {any} hit A hit of the endpoint's response. @param {any} context The hits plugin's renderer context.
 * @returns {DocumentFragment | null} The panel's content, or null when the hit has no title.
 */
export function articleCard(hit, context) {
  const data = hit?.data ?? {};
  if (typeof data.title !== "string" || data.title === "") return null;
  const content = panel(data, context, data.title, [[typeof data.type === "string" ? data.type : "Journal"]]);
  content.append(el(context.document, "p", "hw-panel__summary", typeof data.summary === "string" ? data.summary : ""));
  return content;
}

/**
 * A saved product on the wishlist: image, name (or "Saved product"), brand, price and stock.
 * @param {any} hit A hit of the endpoint's response. @param {any} context The hits plugin's renderer context.
 * @returns {DocumentFragment} The panel's content.
 */
export function wishlistCard(hit, context) {
  const data = hit?.data ?? {};
  const stock = typeof data.inStock === "boolean" ? (data.inStock ? "In stock" : "Ships later") : null;
  return panel(data, context, typeof data.title === "string" && data.title !== "" ? data.title : "Saved product",
    [[data.brand], [data.price, "hw-price"], [stock]]);
}
