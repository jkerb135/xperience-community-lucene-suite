// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-burl.test.mjs
//
// Behaviors:
// - A conversation saved for the tab loads back the same; saving an empty one removes the key; stored turns that are not well formed are
//   dropped, and an hourly block that has ended is forgotten.
// - The request carries every text turn and the new question, never the rows.
// - Rows come only from hits with a title and a safe URL, at most five, and keep the hit's URL.
// - The hourly limit, the conversation limit, an unavailable model and any other failure (no JSON, a 400 problem) leave the conversation
//   unchanged, put the question back in the composer and show their notice; the hourly limit keeps its reset time.
// - Nothing found shows the fixed copy, not the model's text, with a link searching the visitor's words; the label cuts them to 60 characters.
// - The search link counts all matches, and reads "Open this search" when every match is a row.
// - An answer is announced once, with its text and the number of results.
// - The counter is announced at 450 and 500 characters only.
import { test } from "node:test";
import assert from "node:assert/strict";

import { counterAnnouncement, loadConversation, NOTHING_FOUND, replyState, requestBody, saveConversation, searchLink, STORAGE_KEY, turnView } from "./heartwood-burl.js";

/** A sessionStorage stand-in over a Map. */
const memoryStorage = () => {
  const map = new Map();
  return { map, getItem: (key) => map.get(key) ?? null, setItem: (key, value) => map.set(key, String(value)), removeItem: (key) => map.delete(key) };
};

const NOW = Date.parse("2026-12-19T15:00:00Z");
const hit = (n, extra = {}) => ({ title: `Gouge ${n}`, url: `/shop/gouge-${n}`, type: "Heartwood.ProductPage", summary: "", image: `/img/${n}.jpg`, price: "$129.00", category: "Turning Tools", isProduct: true, ...extra });
const answer = (extra = {}) => ({ status: "answer", text: "The Ironbark gouge fits.", hits: [hit(1)], total: 1, searchUrl: "/search?q=bowl+gouge", resetsAt: null, ...extra });
const QUESTION = "A bowl gouge under $150";

test("a saved conversation loads back the same; saving an empty one removes it; malformed turns and an ended block are dropped", () => {
  const storage = memoryStorage();
  const { conversation } = replyState({ turns: [], blockedUntil: null }, QUESTION, answer(), NOW);
  saveConversation(storage, conversation);
  assert.deepEqual(loadConversation(storage, NOW), conversation);

  saveConversation(storage, { turns: [], blockedUntil: null });
  assert.equal(storage.map.has(STORAGE_KEY), false);

  storage.setItem(STORAGE_KEY, JSON.stringify({ turns: [{ role: "user", text: "hi" }, { role: "system", text: "x" }, { role: "assistant", status: "answer", text: " " }], blockedUntil: NOW - 1 }));
  assert.deepEqual(loadConversation(storage, NOW), { turns: [{ role: "user", text: "hi" }], blockedUntil: null });
  storage.setItem(STORAGE_KEY, "not json");
  assert.deepEqual(loadConversation(storage, NOW), { turns: [], blockedUntil: null });
});

test("the request sends the text turns and the new question, never the rows", () => {
  const { conversation } = replyState({ turns: [], blockedUntil: null }, QUESTION, answer(), NOW);
  assert.deepEqual(requestBody(conversation.turns, "And a skew?", "en"), {
    messages: [{ role: "user", text: QUESTION }, { role: "assistant", text: "The Ironbark gouge fits." }, { role: "user", text: "And a skew?" }], language: "en",
  });
});

test("rows come from hits with a title and a safe URL, at most five, linking the hit's URL", () => {
  const hits = [hit(1), hit(2, { url: "javascript:alert(1)" }), hit(3, { url: "//evil.example/x" }), hit(4, { title: "" }), hit(5, { image: "javascript:x" }), hit(6), hit(7), hit(8), hit(9)];
  const { conversation } = replyState({ turns: [], blockedUntil: null }, QUESTION, answer({ hits, total: 9 }), NOW);
  const rows = conversation.turns[1].rows;
  assert.deepEqual(rows.map((row) => row.url), ["/shop/gouge-1", "/shop/gouge-5", "/shop/gouge-6", "/shop/gouge-7", "/shop/gouge-8"]);
  assert.equal(rows[1].image, null);
});

const before = { turns: [{ role: "user", text: "Earlier" }, { role: "assistant", status: "answer", text: "Earlier answer.", rows: [], total: 0, searchUrl: null }], blockedUntil: null };
const RESET = NOW + 40 * 60_000;
for (const [name, body, kind] of [
  ["the hourly limit", { status: "rateLimited", resetsAt: new Date(RESET).toISOString() }, "rateLimited"],
  ["the conversation limit", { status: "turnLimit" }, "turnLimit"],
  ["an unavailable model", { status: "unavailable" }, "unavailable"],
  ["a failed request", null, "error"],
  ["a 400 problem", { title: "Bad Request", status: 400, detail: "A message is too long." }, "error"],
]) {
  test(`${name} keeps the conversation, puts the question back in the composer and shows its notice`, () => {
    const next = replyState(before, QUESTION, body, NOW);
    assert.deepEqual(next.conversation.turns, before.turns);
    assert.equal(next.draft, QUESTION);
    assert.equal(next.notice?.kind, kind);
    assert.equal(next.announcement, next.notice?.text);
    assert.equal(next.conversation.blockedUntil, kind === "rateLimited" ? RESET : null);
  });
}

test("the hourly limit names the local time Burl answers again, or only the limit when the reset is unknown", () => {
  assert.match(replyState(before, QUESTION, { status: "rateLimited", resetsAt: new Date(RESET).toISOString() }, NOW).notice.text,
    /^You've asked 20 questions this hour\. Burl can answer again at \d{1,2}:\d{2}\s[AP]M\.$/);
  assert.equal(replyState(before, QUESTION, { status: "rateLimited", resetsAt: null }, NOW).notice.text, "You've asked 20 questions this hour.");
});

test("nothing found shows the fixed copy and searches the visitor's words, quoting at most 60 characters", () => {
  const long = `${"walnut ".repeat(12)}bowl\nblank`;
  const { conversation } = replyState({ turns: [], blockedUntil: null }, long, answer({ status: "noResults", text: "Model text.", hits: [], total: 0, searchUrl: "/de/search?q=x&brand=Hart" }), NOW);
  const view = turnView(conversation.turns[1], long);
  const words = long.replace(/\s+/g, " ");
  assert.equal(view.text, NOTHING_FOUND);
  assert.equal(view.link.text, `Search for “${words.slice(0, 60).trimEnd()}…”`);
  assert.equal(view.link.href, `/de/search?${new URLSearchParams({ q: words })}`);
  assert.equal(turnView(conversation.turns[1], "short words").link.text, "Search for “short words”");
});

test("the search link counts every match, and opens the search when every match is a row", () => {
  const rows = [{}, {}];
  assert.deepEqual(searchLink(rows, 12, "/search?q=gouge"), { text: "See all 12 in search", href: "/search?q=gouge" });
  assert.equal(searchLink(rows, 2, "/search?q=gouge").text, "Open this search");
  assert.equal(searchLink(rows, 12, "https://evil.example/search"), null);
});

test("an answer is announced once with its text and the number of results", () => {
  assert.equal(replyState(before, QUESTION, answer({ total: 12 }), NOW).announcement, "Burl: The Ironbark gouge fits. 12 results.");
  assert.equal(replyState(before, QUESTION, answer({ text: "No search needed", searchUrl: null, hits: [], total: 0 }), NOW).announcement, "Burl: No search needed.");
});

test("the counter is announced at 450 and 500 characters only", () => {
  assert.deepEqual([[0, 449], [449, 450], [450, 451], [451, 450], [450, 450], [499, 500], [400, 500], [500, 499]].map(([from, to]) => counterAnnouncement(from, to)),
    [null, "50 characters left", null, "50 characters left", null, "Character limit reached", "Character limit reached", null]);
});
