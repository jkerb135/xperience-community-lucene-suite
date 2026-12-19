// Run: node --test examples/LuceneSuite/wwwroot/js/heartwood-burl.test.mjs
//
// Behaviors:
// - A conversation saved for the tab loads back the same; saving an empty one removes the key; stored turns that are not well formed are
//   dropped, and an hourly block that has ended is forgotten.
// - The request carries every text turn and the new question, never the rows.
// - Rows come only from hits with a title and a path into this site, at most five, and keep the hit's URL.
// - A row's click beacon names the search, sequence and position of its link's result reference and the row's item; a row without a valid
//   reference or item GUID sends none.
// - The hourly limit, the conversation limit, an unavailable model and any other failure (no JSON, a 400 problem) leave the conversation
//   unchanged, put the question back in the composer and show their notice; the hourly limit keeps its reset time.
// - Nothing found shows the fixed copy, not the model's text, with a link searching the visitor's words; the label cuts them to 60 characters.
// - The search link counts all matches, and reads "Open this search" when every match is a row.
// - An answer is announced once, with its text and the number of results.
// - The counter is announced at 450 and 500 characters only.
import { test } from "node:test";
import assert from "node:assert/strict";
import { copyFileSync, mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

// The module imports the Suite's script by site path; the test points that import at the package's file and loads a copy beside the card
// module it also imports.
const suite = new URL("../../../../src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot/lucene-suite.js", import.meta.url).href;
const folder = mkdtempSync(join(tmpdir(), "hw-burl-"));
copyFileSync(fileURLToPath(new URL("./heartwood-cards.js", import.meta.url)), join(folder, "heartwood-cards.js"));
const copy = join(folder, "heartwood-burl.mjs");
writeFileSync(copy, readFileSync(new URL("./heartwood-burl.js", import.meta.url), "utf8")
  .replace("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite.js", suite));
const { clickOf, counterAnnouncement, loadConversation, NOTHING_FOUND, replyState, requestBody, saveConversation, searchLink, STORAGE_KEY, turnView } =
  await import(pathToFileURL(copy).href);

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

test("rows come from hits with a title and a path into this site, at most five, linking the hit's URL", () => {
  const hits = [hit(1), hit(2, { url: "javascript:alert(1)" }), hit(3, { url: "//evil.example/x" }), hit(4, { title: "" }), hit(5, { image: "javascript:x" }),
    hit(6), hit(7, { url: "https://evil.example/x" }), hit(8), hit(9), hit(10)];
  const { conversation } = replyState({ turns: [], blockedUntil: null }, QUESTION, answer({ hits, total: 10 }), NOW);
  const rows = conversation.turns[1].rows;
  assert.deepEqual(rows.map((row) => row.url), ["/shop/gouge-1", "/shop/gouge-5", "/shop/gouge-6", "/shop/gouge-8", "/shop/gouge-9"]);
  assert.equal(rows[1].image, null);
});

test("a row's click names its link's search, sequence and position and the row's item; a row without a reference or item sends none", () => {
  const item = "53860939-1372-4f9e-9810-d4c463b8f360";
  const tracked = hit(1, { url: "/shop/gouge-1?sr=4ecf208b70b84f609f1c9c64c0ffd15c.1.3", itemGuid: item });
  const { conversation } = replyState({ turns: [], blockedUntil: null }, QUESTION,
    answer({ hits: [tracked, hit(2, { itemGuid: item }), hit(3, { url: "/shop/gouge-3?sr=4ecf208b70b84f609f1c9c64c0ffd15c.1.3", itemGuid: "x" })], total: 3 }), NOW);
  const [first, untracked, noItem] = conversation.turns[1].rows;
  assert.deepEqual(clickOf(first), { searchId: "4ecf208b-70b8-4f60-9f1c-9c64c0ffd15c", sequence: 1, position: 3, itemGuid: item, title: "Gouge 1" });
  assert.equal(clickOf(untracked), null);
  assert.equal(clickOf(noItem), null);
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
