import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { addTerm, commitPending, focusAfterRemove, matchKey, parseTerms, serializeTerms, termErrors } from "./state.ts";
import { removeAt } from "../rules/state.ts";
import { addPasted, hasSeparator, pasteMessage } from "./state.ts";
import { countText, droppedMessage, filterEntries, formatText, hiddenByFilter, listKeyAction, parseText, showsFilter, synonymSentence } from "./state.ts";

// Shared with SynonymEngineTests.MatchKey_SharedVectors: the duplicate check must agree with the server.
test("matchKey agrees with the server on the shared vectors", () => {
  const vectors: Array<[string, string]> = [
    ["  Coffee   GRINDER ", "coffee grinder"],
    ['"T-Shirt,"', "t-shirt"],
    ["...!!!", ""],
    ["V60-01 filters.", "v60-01 filters"],
    ["Café CRÈME", "café crème"],
    ["a - b", "a b"],
  ];
  for (const [text, expected] of vectors) {
    assert.equal(matchKey(text), expected, text);
  }
});

test("terms round-trip; malformed JSON reads as empty", () => {
  assert.deepEqual(parseTerms('["grinder","mill"]'), ["grinder", "mill"]);
  assert.deepEqual(parseTerms("["), []);
  assert.deepEqual(parseTerms(undefined), []);
  assert.equal(serializeTerms(["café"]), '["café"]');
  assert.equal(serializeTerms([]), "");
});

test("addTerm refuses empty, punctuation-only, too long, duplicate and over-limit terms", () => {
  assert.deepEqual(addTerm(["grinder"], "  Burr   mill ", 20, 100), { terms: ["grinder", "Burr mill"] });
  assert.ok("error" in addTerm([], "   ", 20, 100));
  assert.ok("error" in addTerm([], "!!!", 20, 100));
  assert.ok("error" in addTerm([], "x".repeat(101), 20, 100));
  assert.deepEqual(addTerm(["grinder"], "Grinder.", 20, 100), { error: '"Grinder." is already a term.' });
  assert.deepEqual(addTerm(["a", "b"], "c", 2, 100), { error: "At most 2 terms." });
});

test("commitPending adds a valid typed term, keeps an invalid one with its error, ignores empty", () => {
  assert.deepEqual(commitPending(["grinder"], "mill", 20, 100), { terms: ["grinder", "mill"], text: "", error: undefined });
  assert.deepEqual(commitPending(["grinder"], "GRINDER", 20, 100), { terms: ["grinder"], text: "GRINDER", error: '"GRINDER" is already a term.' });
  assert.deepEqual(commitPending(["grinder"], "  ", 20, 100), { terms: ["grinder"], text: "", error: undefined });
});

// Bug caught: focus falls to the page body after a removal, so the next Delete does nothing; or an arrow key runs off the list.
test("list keys stop at the ends, jump with Home and End, and a removal focuses the next, else the previous, else the input", () => {
  assert.deepEqual(listKeyAction("ArrowLeft", 0, 3), { focus: 0 });
  assert.deepEqual(listKeyAction("ArrowRight", 2, 3), { focus: 2 });
  assert.deepEqual(listKeyAction("ArrowRight", 0, 3), { focus: 1 });
  assert.deepEqual(listKeyAction("Home", 2, 3), { focus: 0 });
  assert.deepEqual(listKeyAction("End", 0, 3), { focus: 2 });
  assert.deepEqual(listKeyAction("Delete", 0, 3), { remove: 0, focus: 0 });
  assert.deepEqual(listKeyAction("Backspace", 2, 3), { remove: 2, focus: 1 });
  assert.deepEqual(listKeyAction("Delete", 0, 1), { remove: 0, focus: "input" });
  assert.equal(listKeyAction("a", 0, 3), undefined);
  assert.equal(focusAfterRemove(1, 3), 1);
});

// Bug caught: the position in the filtered list is used on the full list, so the wrong word is deleted.
test("a filtered entry keeps its stored position, so removing the second shown entry removes that entry", () => {
  const terms = ["buy", "cheap", "sale", "cheaper", "shop", "Cheapest"];
  const shown = filterEntries(terms, " CHEAP ");
  assert.deepEqual(shown.map((entry) => entry.term), ["cheap", "cheaper", "Cheapest"]);
  assert.deepEqual(removeAt(terms, shown[1].index), ["buy", "cheap", "sale", "shop", "Cheapest"]);
  assert.equal(filterEntries(terms, "").length, terms.length);
});

test("the filter shows above 30 entries or while it holds text; an added entry it hides clears it", () => {
  assert.equal(showsFilter(30, ""), false);
  assert.equal(showsFilter(31, ""), true);
  assert.equal(showsFilter(3, "ch"), true);
  assert.equal(hiddenByFilter(["shop"], "cheap"), true);
  assert.equal(hiddenByFilter(["cheapest"], "cheap"), false);
  assert.equal(hiddenByFilter(["shop"], ""), false);
});

test("the count names the total, and what is shown while filtered", () => {
  assert.equal(countText(175, "word", 175, "en-US"), "175 words");
  assert.equal(countText(1, "word", 1, "en-US"), "1 word");
  assert.equal(countText(175, "word", 12, "en-US"), "12 of 175 words");
  assert.equal(countText(1000, "word", 1000, "en-US"), "1,000 words");
});

const STOPWORDS = { maxTerms: 1000, maxLength: 50, splitOnSpaces: true, noun: "word" } as const;
const SYNONYMS = { maxTerms: 20, maxLength: 100, splitOnSpaces: false } as const;

// Bug caught: opening and closing the text mode rewrites the list.
test("text mode round-trips 175 words unchanged", () => {
  const words = Array.from({ length: 175 }, (_, i) => `word${i}`);
  assert.deepEqual(parseText(formatText(words), STOPWORDS), { ok: true, terms: words, duplicates: 0, blankLines: 0 });
});

test("text mode drops duplicates by match key and blank lines, and counts them; trailing blank lines are not counted", () => {
  const result = parseText("buy\n\nBuy!\ncheap\r\n  \nsale\n\n", STOPWORDS);
  assert.deepEqual(result, { ok: true, terms: ["buy", "cheap", "sale"], duplicates: 1, blankLines: 2 });
  assert.equal(droppedMessage(1, 2, "word"), "Removed 1 duplicate word and 2 blank lines.");
  assert.equal(droppedMessage(3, 0, "term"), "Removed 3 duplicate terms.");
  assert.equal(droppedMessage(0, 0, "word"), undefined);
  assert.deepEqual(parseText("  \n", STOPWORDS), { ok: true, terms: [], duplicates: 0, blankLines: 0 });
});

test("text mode keeps synonym phrases whole and splits stopword lines into words", () => {
  assert.deepEqual(parseText("new york\nbig  apple", SYNONYMS), { ok: true, terms: ["new york", "big apple"], duplicates: 0, blankLines: 0 });
  assert.deepEqual(parseText("buy now, cheap\nsale", STOPWORDS), { ok: true, terms: ["buy", "now", "cheap", "sale"], duplicates: 0, blankLines: 0 });
});

// Bug caught: an invalid line is silently dropped, or the limit is passed, and the saved list differs from the text.
test("text mode names the first invalid or over-limit line and keeps every entry for the server to refuse", () => {
  assert.deepEqual(parseText("buy\n!!!\nsale", STOPWORDS), { ok: false, error: "Line 2: A word needs a letter or digit.", line: 2, entries: ["buy", "!!!", "sale"] });
  const tooLong = parseText(`ok\n${"x".repeat(101)}`, SYNONYMS);
  assert.equal(tooLong.ok ? undefined : tooLong.error, "Line 2: At most 100 characters.");
  const overLimit = parseText("a\nb\nc", { ...STOPWORDS, maxTerms: 2 });
  assert.deepEqual(overLimit.ok ? undefined : [overLimit.line, overLimit.error], [3, "Line 3: At most 2 words."]);
});

test("the synonym sentence says what a search does, or what is missing", () => {
  assert.equal(synonymSentence("twoWay", undefined, ["sofa", "couch", "settee"]), "Searching any of sofa, couch, settee finds all three.");
  assert.equal(synonymSentence("twoWay", undefined, ["sofa", "couch"]), "Searching any of sofa, couch finds both.");
  assert.equal(synonymSentence("oneWay", " tv ", ["television", "flat screen"]), "Searching tv also finds television, flat screen.");
  assert.equal(synonymSentence("twoWay", undefined, ["sofa"]), "Add one more term.");
  assert.equal(synonymSentence(undefined, undefined, []), "Add at least two terms.");
  assert.equal(synonymSentence("oneWay", "tv", []), "Add at least one term.");
  assert.equal(synonymSentence("oneWay", "", ["television"]), "Enter the input term.");
  assert.equal(synonymSentence("oneWay", undefined, []), "Enter the input term and add at least one term.");
  const eight = ["a", "b", "c", "d", "e", "f", "g", "h"];
  assert.equal(synonymSentence("twoWay", undefined, eight), "Searching any of a, b, c, d, e and 3 more finds all eight.");
  assert.equal(synonymSentence("oneWay", "x", eight), "Searching x also finds a, b, c, d, e and 3 more.");
});

test("server errors map to their term; list-level errors stay unmatched", () => {
  const { byIndex, unmatched } = termErrors([
    { path: "terms[1]", message: "Duplicate term." },
    { path: "terms", message: "Must have 2–20 terms." },
  ]);
  assert.equal(byIndex.get(1), "Duplicate term.");
  assert.deepEqual(unmatched.map((error) => error.path), ["terms"]);
});

test("stopword paste splits on commas, new lines and spaces, in order", () => {
  const result = addPasted([], "a, an\nthe  of", { maxTerms: 1000, maxLength: 50, splitOnSpaces: true, noun: "word" });
  assert.deepEqual(result, { terms: ["a", "an", "the", "of"], added: 4, skippedDuplicates: 0, error: undefined });
});

test("synonym paste splits on commas and new lines only, so phrases stay one term", () => {
  assert.deepEqual(addPasted([], "new york, nyc", { maxTerms: 20, maxLength: 100, splitOnSpaces: false }).terms, ["new york", "nyc"]);
  assert.deepEqual(addPasted(["grinder"], "burr mill\r\ncoffee  mill", { maxTerms: 20, maxLength: 100, splitOnSpaces: false }).terms, ["grinder", "burr mill", "coffee mill"]);
  assert.equal(hasSeparator("new york", false), false);
  assert.equal(hasSeparator("new york, nyc", false), true);
  assert.equal(hasSeparator("new york", true), true);
  assert.equal(hasSeparator(" buy ", true), false);
});

test("paste skips duplicates by match key, of existing and earlier parts, and reports them once", () => {
  const result = addPasted(["Buy"], "buy, cheap, CHEAP!, sale", { maxTerms: 1000, maxLength: 50, splitOnSpaces: true, noun: "word" });
  assert.deepEqual(result, { terms: ["Buy", "cheap", "sale"], added: 2, skippedDuplicates: 2, error: undefined });
  assert.equal(pasteMessage(result, "word"), "Skipped 2 duplicate words.");
  assert.equal(pasteMessage({ skippedDuplicates: 1 }, "word"), "Skipped 1 duplicate word.");
  assert.equal(pasteMessage({ skippedDuplicates: 0 }), undefined);
});

test("paste stops at the limit with an error", () => {
  const result = addPasted(["a"], "b c d", { maxTerms: 2, maxLength: 50, splitOnSpaces: true, noun: "word" });
  assert.deepEqual(result, { terms: ["a", "b"], added: 1, skippedDuplicates: 0, error: "At most 2 words." });
  assert.equal(pasteMessage({ ...result, skippedDuplicates: 1 }, "word"), "At most 2 words. Skipped 1 duplicate word.");
});

test("paste skips an invalid part and keeps the first error; empty parts are dropped", () => {
  const result = addPasted([], ",, buy, !!!, ok,\n", { maxTerms: 10, maxLength: 50, splitOnSpaces: true, noun: "word" });
  assert.deepEqual(result, { terms: ["buy", "ok"], added: 2, skippedDuplicates: 0, error: "A word needs a letter or digit." });
});

test("the word noun changes the messages; the default stays term", () => {
  assert.deepEqual(addTerm(["buy"], "BUY", 1000, 50, "word"), { error: '"BUY" is already a word.' });
  assert.deepEqual(addTerm(["a", "b"], "c", 2, 50, "word"), { error: "At most 2 words." });
  assert.deepEqual(commitPending([], "   ", 10, 50, "word"), { terms: [], text: "", error: undefined });
  assert.deepEqual(commitPending([], "?", 10, 50, "word"), { terms: [], text: "?", error: "A word needs a letter or digit." });
  assert.deepEqual(addTerm(["buy"], "BUY", 1000, 50), { error: '"BUY" is already a term.' });
});

test("stopword server errors map by the words path", () => {
  const { byIndex, unmatched } = termErrors(
    [
      { path: "words[2]", message: "One word only." },
      { path: "terms[1]", message: "Not mine." },
      { path: "words", message: "At most 1000 words." },
    ],
    "words",
  );
  assert.equal(byIndex.get(2), "One word only.");
  assert.deepEqual(unmatched.map((error) => error.path), ["terms[1]", "words"]);
});

test("handed entries are added whole, and the ones that fail the checks are skipped", async () => {
  const { addEach } = await import("./state.ts");
  assert.deepEqual(addEach([], ["cofee", "coffee"], 10, 100), ["cofee", "coffee"]);
  // A comma is kept, not split; a duplicate (by match key), a blank and an overlong entry are dropped.
  assert.deepEqual(addEach([], ["salt, pepper", "COFEE", "cofee!", " ", "x".repeat(101)], 10, 100), ["salt, pepper", "COFEE"]);
  assert.deepEqual(addEach(["a"], ["b", "c"], 2, 100), ["a", "b"]);
});
