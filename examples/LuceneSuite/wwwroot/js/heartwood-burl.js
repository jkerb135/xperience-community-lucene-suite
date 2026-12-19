// Burl, the store's chat assistant. The layout renders an empty `[data-burl]` mount holding the endpoint URL, the model provider and the
// page's language; this module adds the launcher and the panel. Each question posts the conversation's text turns to the endpoint. The answer
// is set as text, never as markup, and its result rows and links come only from the hits and search URL the endpoint returns. A row's link
// carries its result reference, and a click on it sends the Suite's click beacon, so it counts for the search Burl ran. The conversation
// is kept in sessionStorage for the tab, so it follows the shopper from page to page and is gone when the tab closes.
import { isGuid, parseResultReference, sendClick } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js";
import { el, isSafeUrl } from "./heartwood-cards.js";

/** sessionStorage key holding the conversation as JSON. */
export const STORAGE_KEY = "hw-burl";

/** Most characters of a question; the endpoint refuses longer ones. */
export const MAX_LENGTH = 500;

/** Most characters of an earlier answer the endpoint reads back. */
const MAX_ANSWER_LENGTH = 2000;

/** Most result rows under an answer, as many as the endpoint returns. */
const MAX_ROWS = 5;

/** Most characters of the visitor's words in the nothing-found search link. */
const LINK_WORDS = 60;

/** How long the panel waits for a reply; the endpoint gives up on the model after 30 seconds. */
const TIMEOUT_MS = 45_000;

/** Questions the first open offers; each finds results in the seeded catalog. */
export const EXAMPLES = Object.freeze(["A bowl gouge under $150", "What do I need to start turning pens?", "Show me chucks for bowls"]);

/** The header's provider line, by the mount's `data-provider`. */
const PROVIDERS = Object.freeze({
  anthropic: "AI assistant · Answers by Claude Haiku (Anthropic)",
  local: "AI assistant · Answers by a model running on this server",
});

/** The first open's privacy note, by the mount's `data-provider`. */
const NOTES = Object.freeze({
  anthropic: "Burl answers from Heartwood's catalog and journal. Your messages go to Anthropic to write each answer. Heartwood keeps your questions in its search statistics, as it does searches from the search box. Leave out personal details.",
  local: "Burl answers from Heartwood's catalog and journal. Your messages are processed by a model on this server. Heartwood keeps your questions in its search statistics, as it does searches from the search box. Leave out personal details.",
});

/** Burl's fixed reply when the search found nothing; the model's own text is not shown then. */
export const NOTHING_FOUND = "Nothing in the store matches that. Try other words, or search the store yourself.";

/** The texts of the notices that replace a reply, by kind; the hourly limit's text is built with its reset time. */
const NOTICES = Object.freeze({
  rateLimited: "You've asked 20 questions this hour.",
  turnLimit: "This conversation has reached 10 questions.",
  unavailable: "Burl can't answer right now. The search page still works.",
  error: "Burl didn't answer. Your message is still in the box; send it again when you're ready.",
});

/**
 * @typedef {{ title: string, url: string, image: string | null, price: string, category: string, summary: string, isProduct: boolean, itemGuid: string | null }} Row
 * @typedef {{ role: "user", text: string }} Question
 * @typedef {{ role: "assistant", status: "answer" | "noResults", text: string, rows: Row[], total: number, searchUrl: string | null }} Answer
 * @typedef {Question | Answer} Turn
 * @typedef {{ turns: Turn[], blockedUntil: number | null }} Conversation
 * @typedef {{ kind: "rateLimited" | "turnLimit" | "unavailable" | "error", text: string, until: number | null }} Notice
 */

/**
 * A value as text.
 * @param {unknown} value The value. @returns {string} The value when it is a string, else "".
 */
const text = (value) => (typeof value === "string" ? value : "");

/**
 * A URL as a link into this site.
 * @param {unknown} url The URL. @returns {string | null} The URL when it is a site path (not protocol-relative), else null.
 */
const sitePath = (url) => (typeof url === "string" && /^\/(?![/\\])/.test(url) ? url : null);

/**
 * The result rows of a reply's hits (or of stored rows): at most five, each with a title and a path into this site; the other fields are
 * kept only as text, an image only when its URL is safe, and the item GUID only when it is a GUID.
 * @param {unknown} hits The hits. @returns {Row[]} The rows, in order; empty when `hits` is not an array.
 */
export function rowsOf(hits) {
  if (!Array.isArray(hits)) return [];
  return hits.filter((hit) => typeof hit?.title === "string" && hit.title !== "" && sitePath(hit.url) !== null).slice(0, MAX_ROWS).map((hit) => ({
    title: hit.title, url: hit.url, image: isSafeUrl(hit.image) ? hit.image : null, price: text(hit.price), category: text(hit.category),
    summary: text(hit.summary), isProduct: hit.isProduct === true, itemGuid: isGuid(hit.itemGuid) ? hit.itemGuid : null,
  }));
}

/**
 * The click beacon of a row: the search, sequence and position its link's result reference names, the row's item and its title.
 * @param {Row} row The row.
 * @returns {{ searchId: string, sequence: number, position: number, itemGuid: string, title: string } | null} The payload; null when the link
 *   carries no valid result reference or the row has no item GUID.
 */
export function clickOf(row) {
  const reference = parseResultReference(new URL(row.url, "http://site.invalid").searchParams.get("sr"));
  return reference && row.itemGuid ? { ...reference, itemGuid: row.itemGuid, title: row.title } : null;
}

/**
 * A turn of the conversation, read from a reply or from storage.
 * @param {any} value The turn's fields: `role` and `text`, and for an answer `status`, `rows`, `total` and `searchUrl`.
 * @returns {Turn | null} The turn; null when its role, status or text is missing or blank, which the endpoint would refuse.
 */
function turnOf(value) {
  if (typeof value?.text !== "string" || value.text.trim() === "") return null;
  if (value.role === "user") return { role: "user", text: value.text };
  if (value.role !== "assistant" || (value.status !== "answer" && value.status !== "noResults")) return null;
  return {
    role: "assistant", status: value.status, text: value.text, rows: rowsOf(value.rows),
    total: Number.isInteger(value.total) && value.total > 0 ? value.total : 0, searchUrl: sitePath(value.searchUrl),
  };
}

/**
 * Reads the tab's conversation, dropping turns that are not well formed and an hourly block that has ended.
 * @param {Storage | null} storage The tab's sessionStorage; null when the browser blocks it.
 * @param {number} [now] The current time in milliseconds.
 * @returns {Conversation} The conversation; empty when nothing is stored or storage cannot be read.
 */
export function loadConversation(storage, now = Date.now()) {
  try {
    const raw = JSON.parse(storage?.getItem(STORAGE_KEY) ?? "null");
    const turns = Array.isArray(raw?.turns) ? raw.turns.map(turnOf).filter((turn) => turn !== null) : [];
    return { turns, blockedUntil: Number.isFinite(raw?.blockedUntil) && raw.blockedUntil > now ? raw.blockedUntil : null };
  } catch {
    return { turns: [], blockedUntil: null };
  }
}

/**
 * Stores the conversation for the tab, or removes the stored one when it has no turns and no hourly block. A storage failure keeps the
 * conversation on this page only.
 * @param {Storage | null} storage The tab's sessionStorage; null when the browser blocks it.
 * @param {Conversation} conversation The conversation.
 */
export function saveConversation(storage, conversation) {
  try {
    if (conversation.turns.length === 0 && conversation.blockedUntil === null) storage?.removeItem(STORAGE_KEY);
    else storage?.setItem(STORAGE_KEY, JSON.stringify(conversation));
  } catch {
    // Nothing to do: the panel still shows the conversation on this page.
  }
}

/**
 * The endpoint's request body for a new question: every text turn (never the rows), earlier answers cut to the length the endpoint reads,
 * then the question.
 * @param {Turn[]} turns The conversation so far. @param {string} question The visitor's new message. @param {string} language The page's language.
 * @returns {{ messages: { role: string, text: string }[], language: string }} The body.
 */
export function requestBody(turns, question, language) {
  const messages = turns.map((turn) => ({ role: turn.role, text: turn.role === "assistant" ? turn.text.slice(0, MAX_ANSWER_LENGTH) : turn.text }));
  return { messages: [...messages, { role: "user", text: question }], language };
}

/**
 * The link under an answer to the store's search page with the same text and filters.
 * @param {Row[]} rows The answer's rows. @param {number} total Documents the search matched. @param {string | null} searchUrl The search page URL.
 * @returns {{ text: string, href: string } | null} "See all N in search", or "Open this search" when every match is a row; null without a URL.
 */
export function searchLink(rows, total, searchUrl) {
  const href = sitePath(searchUrl);
  if (href === null) return null;
  return { text: total > rows.length ? `See all ${total.toLocaleString("en-US")} in search` : "Open this search", href };
}

/**
 * The nothing-found reply's link: the search page searched for the visitor's own words, which the label quotes cut to 60 characters.
 * @param {string} asked The visitor's message. @param {string | null} searchUrl The search page URL the endpoint returned, whose path is kept.
 * @returns {{ text: string, href: string } | null} The link; null without a URL.
 */
export function nothingFoundLink(asked, searchUrl) {
  const path = sitePath(searchUrl);
  if (path === null) return null;
  const words = asked.replace(/\s+/g, " ").trim();
  // Cut by code point, so a character outside the BMP is never split in half.
  const chars = Array.from(words);
  const shown = chars.length > LINK_WORDS ? `${chars.slice(0, LINK_WORDS).join("").trimEnd()}…` : words;
  return { text: `Search for “${shown}”`, href: `${new URL(path, "http://site.invalid").pathname}?${new URLSearchParams({ q: words })}` };
}

/**
 * What an answer turn shows: its text, rows and link.
 * @param {Answer} turn The answer. @param {string} asked The visitor's message it answers.
 * @returns {{ text: string, rows: Row[], link: { text: string, href: string } | null }} The view; the fixed nothing-found reply when the search
 *   found nothing.
 */
export function turnView(turn, asked) {
  if (turn.status === "noResults") return { text: NOTHING_FOUND, rows: [], link: nothingFoundLink(asked, turn.searchUrl) };
  return { text: turn.text, rows: turn.rows, link: searchLink(turn.rows, turn.total, turn.searchUrl) };
}

/**
 * The hourly limit's text, with the local time Burl can answer again.
 * @param {number | null} until When the limit resets, in milliseconds; null when the endpoint did not say.
 * @returns {string} The text; without the second sentence when the reset time is unknown.
 */
export function rateLimitText(until) {
  if (until === null) return NOTICES.rateLimited;
  return `${NOTICES.rateLimited} Burl can answer again at ${new Date(until).toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" })}.`;
}

/**
 * A notice that replaces a reply.
 * @param {Notice["kind"]} kind The notice's kind. @param {number | null} [until] When the hourly limit resets; only for `rateLimited`.
 * @returns {Notice} The notice with its text.
 */
export function noticeOf(kind, until = null) {
  return { kind, text: kind === "rateLimited" ? rateLimitText(until) : NOTICES[kind], until };
}

/**
 * The status region's one announcement of an answer: "Burl: <text>. <N> results.", without the count when the model did not search.
 * @param {Answer} turn The answer. @param {{ text: string }} view What the answer shows.
 * @returns {string} The announcement.
 */
function announcementOf(turn, view) {
  const said = view.text.trim();
  const sentence = /[.!?…]$/.test(said) ? said : `${said}.`;
  if (turn.searchUrl === null) return `Burl: ${sentence}`;
  return `Burl: ${sentence} ${turn.total} ${turn.total === 1 ? "result" : "results"}.`;
}

/**
 * The panel's state after a reply to a question. An answer (or nothing found) adds the question and the answer to the conversation and
 * empties the composer; every other reply leaves the conversation as it was, puts the question back in the composer and shows a notice.
 * @param {Conversation} conversation The conversation before the question.
 * @param {string} question The visitor's message.
 * @param {any} body The reply's parsed JSON; null when the request failed or the reply was not JSON.
 * @param {number} [now] The current time in milliseconds.
 * @returns {{ conversation: Conversation, draft: string, notice: Notice | null, announcement: string }} The new conversation, the composer's
 *   text, the notice to show and the status region's text.
 */
export function replyState(conversation, question, body, now = Date.now()) {
  /** @param {Notice} notice @param {number | null} [blockedUntil] */
  const refused = (notice, blockedUntil = conversation.blockedUntil) =>
    ({ conversation: { ...conversation, blockedUntil }, draft: question, notice, announcement: notice.text });
  switch (body?.status) {
    case "answer":
    case "noResults": {
      const turn = /** @type {Answer | null} */ (turnOf({ role: "assistant", status: body.status, text: body.text, rows: body.hits, total: body.total, searchUrl: body.searchUrl }));
      if (turn === null) break;
      return {
        conversation: { turns: [...conversation.turns, { role: "user", text: question }, turn], blockedUntil: null }, draft: "", notice: null,
        announcement: announcementOf(turn, turnView(turn, question)),
      };
    }
    case "rateLimited": {
      const until = Date.parse(body.resetsAt);
      const blockedUntil = Number.isFinite(until) && until > now ? until : null;
      return refused(noticeOf("rateLimited", blockedUntil), blockedUntil);
    }
    case "turnLimit":
      return refused(noticeOf("turnLimit"));
    case "unavailable":
      return refused(noticeOf("unavailable"));
  }
  return refused(noticeOf("error"));
}

/**
 * What the status region says as the question's length changes: only on reaching 450 and 500 characters.
 * @param {number} previous The length before the change. @param {number} length The length now.
 * @returns {string | null} "50 characters left", "Character limit reached", or null.
 */
export function counterAnnouncement(previous, length) {
  if (length === previous) return null;
  if (length === MAX_LENGTH - 50) return "50 characters left";
  return length === MAX_LENGTH ? "Character limit reached" : null;
}

/**
 * Adds the launcher and the panel to a mount and wires them to the endpoint.
 * @param {HTMLElement} root The `[data-burl]` mount: `data-burl` is the endpoint URL, `data-provider` `anthropic` or `local`, `data-language`
 *   the page's language.
 * @remarks Reads and writes the tab's sessionStorage and posts each question to the endpoint.
 */
function mount(root) {
  const { burl: endpoint = "", language = "", events = "" } = root.dataset;
  const provider = root.dataset.provider === "anthropic" ? "anthropic" : "local";
  /** @type {Storage | null} */
  let storage = null;
  try {
    storage = window.sessionStorage;
  } catch {
    // Blocked storage: the conversation lasts for this page only.
  }
  // The store's search page in the page's language, which the header search submits to.
  const searchPage = document.querySelector("form.hw-search")?.getAttribute("action") || "/search";
  const narrow = matchMedia("(max-width: 55.99rem)");

  /**
   * A button that does not submit.
   * @param {string} className The class. @param {string} [label] The text. @returns {HTMLButtonElement}
   */
  const button = (className, label) => {
    const node = /** @type {HTMLButtonElement} */ (el(document, "button", className, label));
    node.type = "button";
    return node;
  };

  const launcher = button("hw-burl-launcher", "Ask Burl");
  launcher.setAttribute("aria-expanded", "false");
  launcher.setAttribute("aria-controls", "hw-burl-panel");
  launcher.setAttribute("aria-haspopup", "dialog");

  const dialog = /** @type {HTMLDialogElement} */ (el(document, "dialog", "hw-burl"));
  dialog.id = "hw-burl-panel";
  dialog.setAttribute("aria-labelledby", "hw-burl-name");

  const name = el(document, "h2", "hw-burl__name", "Burl");
  name.id = "hw-burl-name";
  const title = el(document, "div", "hw-burl__title");
  title.append(name, el(document, "p", "hw-burl__provider", PROVIDERS[provider]));
  const restart = button("hw-burl__new", "New conversation");
  const close = button("hw-burl__close");
  close.setAttribute("aria-label", "Close Burl");
  close.append(cross());
  const head = el(document, "header", "hw-burl__head");
  head.append(title, restart, close);

  const transcript = el(document, "ol", "hw-burl__transcript");
  const examples = el(document, "ul", "hw-burl__examples");
  const exampleButtons = EXAMPLES.map((example) => {
    const item = el(document, "li");
    const choose = button("hw-burl__pill", example);
    choose.addEventListener("click", () => {
      input.value = example;
      changed();
      send();
    });
    item.append(choose);
    examples.append(item);
    return choose;
  });
  const intro = el(document, "div", "hw-burl__intro");
  intro.append(el(document, "p", "hw-burl__note", NOTES[provider]), examples);
  const noticeBox = el(document, "div", "hw-burl__notice");
  const scroller = el(document, "div", "hw-burl__body");
  scroller.append(transcript, intro, noticeBox);

  const label = /** @type {HTMLLabelElement} */ (el(document, "label", "hw-visually-hidden", "Ask Burl about the store's tools, supplies and guides"));
  label.htmlFor = "hw-burl-q";
  const input = /** @type {HTMLTextAreaElement} */ (el(document, "textarea", "hw-search__input hw-burl__input"));
  Object.assign(input, { id: "hw-burl-q", rows: 1, maxLength: MAX_LENGTH, placeholder: "Ask about tools, supplies or techniques" });
  const ask = /** @type {HTMLButtonElement} */ (el(document, "button", "hw-search__submit", "Ask"));
  ask.type = "submit";
  const field = el(document, "div", "hw-search__field");
  field.append(input, ask);
  const count = el(document, "p", "hw-burl__count", `0 / ${MAX_LENGTH}`);
  const form = /** @type {HTMLFormElement} */ (el(document, "form", "hw-burl__composer"));
  form.append(label, field, count);

  // The one live region: each reply, the waiting text and the counter's two thresholds. The transcript itself is not live.
  const status = el(document, "div", "hw-visually-hidden");
  status.setAttribute("role", "status");
  status.setAttribute("aria-live", "polite");
  status.setAttribute("aria-atomic", "true");

  dialog.append(head, scroller, form, status);
  root.append(launcher, dialog);

  let conversation = loadConversation(storage);
  /** @type {Notice | null} */
  let notice = conversation.blockedUntil === null ? null : noticeOf("rateLimited", conversation.blockedUntil);
  /** The question waiting for its reply; null when none is. */
  let pending = /** @type {string | null} */ (null);
  /** Bumped when the conversation is cleared, so a reply to a cleared conversation is dropped. */
  let generation = 0;
  let length = 0;
  /** @type {ReturnType<typeof setTimeout> | undefined} */
  let unblock;

  /**
   * Sets the status region's text, after clearing it so a repeated text is announced again.
   * @param {string} message The text.
   */
  function announce(message) {
    status.textContent = "";
    setTimeout(() => { status.textContent = message; }, 50);
  }

  /**
   * One turn of the transcript under its "You" or "Burl" label.
   * @param {string} who The label. @param {string} message The turn's text, set as text. @param {string} [modifier] An extra class of the text.
   * @returns {HTMLLIElement} The list item.
   */
  function turnItem(who, message, modifier) {
    const item = /** @type {HTMLLIElement} */ (el(document, "li", "hw-burl__turn"));
    item.append(el(document, "p", "hw-burl__who", who), el(document, "p", modifier ? `hw-burl__text ${modifier}` : "hw-burl__text", message));
    return item;
  }

  /**
   * A result row: the whole row is one link to the hit's page, in the autocomplete's product or page layout. Opening it (a click, or a
   * middle-button click) sends its click beacon when the mount names the events URL and the row is tracked.
   * @param {Row} row The row. @returns {HTMLLIElement} The list item.
   */
  function rowItem(row) {
    const item = /** @type {HTMLLIElement} */ (el(document, "li", row.isProduct ? "hw-ac__option--product" : "hw-ac__option--page"));
    const link = /** @type {HTMLAnchorElement} */ (el(document, "a", "hw-ac__link"));
    link.href = row.url;
    const click = events ? clickOf(row) : null;
    if (click) {
      /** @param {MouseEvent} event */
      const opened = (event) => {
        if (event.type === "click" || event.button === 1) sendClick(events, click);
      };
      link.addEventListener("click", opened);
      link.addEventListener("auxclick", opened);
    }
    if (row.isProduct) {
      if (row.image) {
        const image = /** @type {HTMLImageElement} */ (el(document, "img", "hw-ac__thumb"));
        Object.assign(image, { src: row.image, alt: "", width: 64, height: 48, loading: "lazy" });
        link.append(image);
      }
      link.append(el(document, "span", "hw-ac__title", row.title), el(document, "span", "hw-ac__meta", row.category), el(document, "span", "hw-ac__price", row.price));
    } else {
      link.append(el(document, "span", "hw-ac__title", row.title), el(document, "span", "hw-ac__type", "Journal"), el(document, "span", "hw-ac__summary", row.summary));
    }
    item.append(link);
    return item;
  }

  /**
   * A text link of the panel.
   * @param {{ text: string, href: string }} target The link's text and URL. @returns {HTMLAnchorElement}
   */
  function textLink(target) {
    const link = /** @type {HTMLAnchorElement} */ (el(document, "a", "hw-burl__more", target.text));
    link.href = target.href;
    return link;
  }

  /** Shows the current notice under the transcript, with its button or link; hides the box when there is none. */
  function renderNotice() {
    noticeBox.replaceChildren();
    noticeBox.hidden = notice === null;
    if (notice === null) return;
    noticeBox.append(el(document, "p", "hw-burl__text", notice.text));
    if (notice.kind === "turnLimit") {
      const again = button("hw-burl__pill", "Start a new conversation");
      again.addEventListener("click", startOver);
      noticeBox.append(again);
    } else if (notice.kind === "unavailable") {
      noticeBox.append(textLink({ text: "Go to search", href: searchPage }));
    }
  }

  /** Rebuilds the transcript, the first-open intro and the notice, and disables the composer while waiting or blocked; keeps the scroll at the newest turn unless the shopper scrolled up, with a new answer shown from the question it answers. */
  function render() {
    const pinned = scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight < 24;
    let asked = "";
    /** @type {HTMLElement | null} */
    let lastQuestion = null;
    transcript.replaceChildren(...conversation.turns.map((turn) => {
      if (turn.role === "user") {
        asked = turn.text;
        lastQuestion = turnItem("You", turn.text);
        return lastQuestion;
      }
      const view = turnView(turn, asked);
      const item = turnItem("Burl", view.text);
      if (view.rows.length > 0) {
        const rows = el(document, "ul", "hw-burl__rows");
        rows.append(...view.rows.map(rowItem));
        item.append(rows);
      }
      if (view.link) item.append(textLink(view.link));
      return item;
    }));
    if (pending !== null) transcript.append(turnItem("You", pending), turnItem("Burl", "Searching the store…", "hw-burl__text--waiting"));
    intro.hidden = conversation.turns.length > 0 || pending !== null;
    restart.hidden = conversation.turns.length === 0;
    renderNotice();
    const blocked = pending !== null || conversation.blockedUntil !== null;
    input.disabled = blocked;
    ask.disabled = blocked;
    exampleButtons.forEach((choose) => { choose.disabled = blocked; });
    if (!pinned) return;
    // An answer opens at its question, so its first line is read before its rows; scrolling to the bottom would hide a long answer's text.
    scroller.scrollTop = pending === null && lastQuestion !== null
      ? lastQuestion.getBoundingClientRect().top - scroller.getBoundingClientRect().top + scroller.scrollTop
      : scroller.scrollHeight;
  }

  /** Re-enables the composer when the hourly block ends, once the panel is showing one. */
  function scheduleUnblock() {
    clearTimeout(unblock);
    if (conversation.blockedUntil === null) return;
    // setTimeout fires at once past 2^31 - 1 ms; an hourly reset is far below that.
    unblock = setTimeout(() => {
      conversation = { ...conversation, blockedUntil: null };
      if (notice?.kind === "rateLimited") notice = null;
      saveConversation(storage, conversation);
      render();
    }, Math.min(conversation.blockedUntil - Date.now(), 2 ** 31 - 1));
  }

  /** Grows the composer with its text; the stylesheet caps it at four lines. */
  function grow() {
    input.style.height = "auto";
    input.style.height = `${input.scrollHeight + 2}px`;
  }

  /** Updates the counter and the composer's height after the text changed, announcing the counter's thresholds. */
  function changed() {
    const said = counterAnnouncement(length, input.value.length);
    length = input.value.length;
    count.textContent = `${length} / ${MAX_LENGTH}`;
    grow();
    if (said) announce(said);
  }

  /** Clears the conversation and its storage (an hourly block stays), and moves focus to the composer. */
  function startOver() {
    generation++;
    pending = null;
    conversation = { turns: [], blockedUntil: conversation.blockedUntil };
    notice = conversation.blockedUntil === null ? null : noticeOf("rateLimited", conversation.blockedUntil);
    saveConversation(storage, conversation);
    render();
    (input.disabled ? close : input).focus();
  }

  /**
   * Sends the composer's text with the conversation and shows the reply.
   * @remarks Posts to the endpoint, then stores the conversation and announces the reply once.
   */
  async function send() {
    const question = input.value.trim();
    if (question === "" || input.disabled) return;
    const sent = generation;
    pending = question;
    notice = null;
    input.value = "";
    changed();
    render();
    announce("Searching the store");
    let body = null;
    try {
      const response = await fetch(endpoint, {
        method: "POST", headers: { "Content-Type": "application/json", Accept: "application/json" },
        body: JSON.stringify(requestBody(conversation.turns, question, language)), signal: AbortSignal.timeout(TIMEOUT_MS),
      });
      body = await response.json().catch(() => null);
    } catch {
      // Offline, timed out or refused: the reply maps to the error notice.
    }
    if (sent !== generation) return;
    const next = replyState(conversation, question, body);
    pending = null;
    conversation = next.conversation;
    notice = next.notice;
    input.value = next.draft;
    saveConversation(storage, conversation);
    render();
    changed();
    scheduleUnblock();
    announce(next.announcement);
    // Disabling the composer while waiting took focus from it; give it back when the panel is still open and nothing else took it.
    if (dialog.open && !input.disabled && (document.activeElement === document.body || document.activeElement === dialog)) input.focus();
  }

  launcher.addEventListener("click", () => {
    launcher.hidden = true;
    launcher.setAttribute("aria-expanded", "true");
    // A bottom sheet below 56rem is modal and traps focus; the desktop panel leaves the page usable beside it.
    if (narrow.matches) dialog.showModal();
    else dialog.show();
    scroller.scrollTop = scroller.scrollHeight;
    (input.disabled ? close : input).focus();
  });
  close.addEventListener("click", () => dialog.close());
  restart.addEventListener("click", startOver);
  // Esc closes both the panel and the sheet; a non-modal dialog does not close on Esc by itself.
  dialog.addEventListener("keydown", (event) => {
    if (event.key !== "Escape" || event.isComposing) return;
    event.preventDefault();
    dialog.close();
  });
  // A tap on the sheet's scrim reaches the dialog with a point outside its box.
  dialog.addEventListener("click", (event) => {
    if (event.target !== dialog) return;
    const box = dialog.getBoundingClientRect();
    if (event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom) dialog.close();
  });
  dialog.addEventListener("close", () => {
    launcher.hidden = false;
    launcher.setAttribute("aria-expanded", "false");
    launcher.focus();
  });
  input.addEventListener("input", changed);
  // Enter sends; Shift+Enter, and Enter while an input method is composing, add to the text.
  input.addEventListener("keydown", (event) => {
    if (event.key !== "Enter" || event.shiftKey || event.isComposing) return;
    event.preventDefault();
    form.requestSubmit();
  });
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    send();
  });

  render();
  scheduleUnblock();
}

/**
 * The close button's walnut cross, drawn as the search field's clear button is.
 * @returns {SVGSVGElement} The icon, hidden from assistive technology.
 */
function cross() {
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  svg.setAttribute("viewBox", "0 0 12 12");
  svg.setAttribute("aria-hidden", "true");
  svg.setAttribute("focusable", "false");
  const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
  path.setAttribute("d", "M1 1l10 10M11 1L1 11");
  svg.append(path);
  return svg;
}

if (typeof document !== "undefined") {
  const root = document.querySelector("[data-burl]");
  if (root instanceof HTMLElement) mount(root);
}
