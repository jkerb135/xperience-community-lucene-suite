// What the intranet's search page derives from a federated search response, apart from rendering: the one Did you mean it shows, and the link
// from each group to its own search's paged page. No DOM and no imports, so node tests it directly.

/**
 * The Did you mean the page shows: the first group, in response order (pages before documents), whose search answered `ok` with a
 * non-empty suggestion. Its link searches the federated page again for the suggested text; the federated search takes only `q`, so the
 * group's own `didYouMean.query` (which may carry tracking keys) is not used.
 * @param {any} response The federated response.
 * @param {string} pagePath The search page's path, such as `/search`.
 * @returns {{ text: string, url: string } | null} The suggestion and its link, or null when no group has one.
 */
export function pickDidYouMean(response, pagePath) {
  for (const group of Array.isArray(response?.groups) ? response.groups : []) {
    const result = group?.result;
    const text = result?.didYouMean?.text;
    if (result?.status === "ok" && typeof text === "string" && text.trim() !== "") {
      return { text, url: `${pagePath}?q=${encodeURIComponent(text)}` };
    }
  }
  return null;
}

/**
 * The link from a group to its search's own page, which pages through every result: only when the group answered `ok` and has more results
 * than the federated answer's first page.
 * @param {any} result The group's search response.
 * @param {string} path The search's own page, such as `/search/pages`.
 * @returns {string | null} The page with the group's query text, or null.
 */
export function moreResultsUrl(result, path) {
  if (result?.status !== "ok" || result.hasNext !== true || typeof result.query !== "string" || result.query === "") return null;
  return `${path}?q=${encodeURIComponent(result.query)}`;
}
