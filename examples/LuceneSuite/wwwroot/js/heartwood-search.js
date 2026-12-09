// Header search combobox: the Suite's query suggestions, then product and journal hits rendered by the
// sample's /autocomplete partial views. Suggestions submit a search; item hits go straight to the page.
import { fetchSuggestions } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-suggest.js";

const MIN_LENGTH = 2;
const MAX_LENGTH = 100;
const DELAY_MS = 150;

/**
 * Returns the option index after a navigation key, wrapping at both ends; -1 means no active option.
 * @param {number} count Number of options.
 * @param {number} active Current index, -1 for none.
 * @param {string} key KeyboardEvent.key.
 * @returns {number | null} The new index, or null when the key is not a navigation key.
 */
export function nextIndex(count, active, key) {
  if (count === 0) return key === "ArrowDown" || key === "ArrowUp" ? -1 : null;
  switch (key) {
    case "ArrowDown": return active + 1 >= count ? 0 : active + 1;
    case "ArrowUp": return active <= 0 ? count - 1 : active - 1;
    case "Home": return 0;
    case "End": return count - 1;
    default: return null;
  }
}

/**
 * Enhances one header search form into a combobox. Network failures leave the plain search form working.
 * @param {HTMLFormElement} form A form with data-hw-autocomplete, data-hw-suggest and data-hw-index.
 */
export function enhance(form) {
  const input = /** @type {HTMLInputElement} */ (form.querySelector('input[type="search"]'));
  const listbox = /** @type {HTMLElement} */ (form.querySelector('[role="listbox"]'));
  const status = /** @type {HTMLElement} */ (form.querySelector('[role="status"]'));
  const itemsUrl = form.dataset.hwAutocomplete;
  const suggestUrl = form.dataset.hwSuggest;
  const index = form.dataset.hwIndex;
  if (!input || !listbox || !status || !itemsUrl || !suggestUrl || !index) return;

  /** @type {Map<string, {queries: string[], html: string}>} */
  const cache = new Map();
  let active = -1;
  let timer = 0;
  /** @type {AbortController | null} */
  let controller = null;

  input.setAttribute("role", "combobox");
  input.setAttribute("aria-autocomplete", "list");
  input.setAttribute("aria-expanded", "false");
  input.setAttribute("aria-controls", listbox.id);

  const options = () => /** @type {HTMLElement[]} */ ([...listbox.querySelectorAll('[role="option"]')]);

  /** Marks the active option and keeps it in view. */
  function sync() {
    options().forEach((option, i) => option.setAttribute("aria-selected", String(i === active)));
    const current = options()[active];
    if (current) {
      input.setAttribute("aria-activedescendant", current.id);
      current.scrollIntoView({ block: "nearest" });
    } else {
      input.removeAttribute("aria-activedescendant");
    }
  }

  function close() {
    active = -1;
    listbox.hidden = true;
    input.setAttribute("aria-expanded", "false");
    input.removeAttribute("aria-activedescendant");
  }

  /** @param {{queries: string[], html: string}} result @param {string} q */
  function render(result, q) {
    listbox.textContent = "";
    if (result.queries.length > 0) {
      const group = document.createElement("div");
      group.className = "hw-ac__group";
      group.setAttribute("role", "group");
      group.setAttribute("aria-label", "Searches");
      group.innerHTML = '<p class="hw-ac__heading" aria-hidden="true">Searches</p>';
      for (const text of result.queries) {
        const option = document.createElement("div");
        option.className = "hw-ac__option hw-ac__option--query";
        option.setAttribute("role", "option");
        option.dataset.query = text;
        // The typed prefix stays plain; the completion is set apart, as in most search boxes.
        const typed = text.toLowerCase().startsWith(q.toLowerCase()) ? q.length : 0;
        option.append(text.slice(0, typed));
        const rest = document.createElement("mark");
        rest.textContent = text.slice(typed);
        option.append(rest);
        group.append(option);
      }
      listbox.append(group);
    }
    // Same-origin HTML from the sample's Razor partials, already encoded by Razor.
    listbox.insertAdjacentHTML("beforeend", result.html);
    const all = options();
    all.forEach((option, i) => { option.id = `${listbox.id}-${i}`; });
    active = -1;
    listbox.hidden = all.length === 0;
    input.setAttribute("aria-expanded", String(all.length > 0));
    status.textContent = all.length === 0 ? "" : `${all.length} suggestion${all.length === 1 ? "" : "s"} available`;
    sync();
  }

  /** @param {string} q @param {AbortSignal} signal */
  async function load(q, signal) {
    const sep = itemsUrl.includes("?") ? "&" : "?";
    const [queries, html] = await Promise.all([
      fetchSuggestions(/** @type {string} */ (suggestUrl), /** @type {string} */ (index), q, { signal }).catch(() => []),
      fetch(`${itemsUrl}${sep}q=${encodeURIComponent(q)}`, { signal, headers: { Accept: "text/html" } })
        .then((response) => (response.ok ? response.text() : ""))
        .catch(() => "")
    ]);
    return { queries: queries.slice(0, 4), html };
  }

  function update() {
    const q = input.value.trim().replace(/\s+/g, " ");
    clearTimeout(timer);
    controller?.abort();
    if (q.length < MIN_LENGTH || q.length > MAX_LENGTH) {
      close();
      return;
    }
    const cached = cache.get(q.toLowerCase());
    if (cached) {
      render(cached, q);
      return;
    }
    const mine = (controller = new AbortController());
    timer = window.setTimeout(async () => {
      const result = await load(q, mine.signal);
      if (mine.signal.aborted) return;
      if (cache.size > 50) cache.delete(/** @type {string} */ (cache.keys().next().value));
      cache.set(q.toLowerCase(), result);
      render(result, q);
    }, DELAY_MS);
  }

  /** Follows an item hit, or searches for a suggested query. @param {HTMLElement} option */
  function choose(option) {
    close();
    if (option.dataset.href) {
      window.location.assign(option.dataset.href);
      return;
    }
    input.value = option.dataset.query ?? input.value;
    form.requestSubmit();
  }

  input.addEventListener("input", update);
  input.addEventListener("keydown", (event) => {
    if (event.isComposing) return;
    if (event.key === "Escape") {
      if (!listbox.hidden) close();
      else input.value = "";
      event.preventDefault();
      return;
    }
    if (event.key === "Enter" && active >= 0 && !listbox.hidden) {
      event.preventDefault();
      choose(options()[active]);
      return;
    }
    if (listbox.hidden && event.key !== "ArrowDown") return;
    const next = nextIndex(options().length, active, event.key);
    if (next === null || (listbox.hidden && options().length === 0)) return;
    event.preventDefault();
    listbox.hidden = false;
    input.setAttribute("aria-expanded", "true");
    active = next;
    sync();
  });
  input.addEventListener("blur", close);
  // pointerdown keeps focus in the input, so blur does not close the list before the choice is made.
  listbox.addEventListener("pointerdown", (event) => {
    const option = /** @type {HTMLElement | null} */ (/** @type {Element} */ (event.target).closest('[role="option"]'));
    if (!option) return;
    event.preventDefault();
    choose(option);
  });
}

if (typeof document !== "undefined") {
  for (const form of document.querySelectorAll("form[data-hw-autocomplete]")) enhance(/** @type {HTMLFormElement} */ (form));
}
