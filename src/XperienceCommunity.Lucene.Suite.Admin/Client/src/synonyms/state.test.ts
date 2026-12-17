import { test } from "node:test";
import assert from "node:assert/strict";
import { addTerm, commitPending, focusAfterRemove, matchKey, parseTerms, serializeTerms, termErrors } from "./state.ts";
import { addPasted, hasSeparator, pasteMessage } from "./state.ts";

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

test("focus after removing a chip goes to the next, else the previous, else the input", () => {
  assert.equal(focusAfterRemove(0, 3), 0);
  assert.equal(focusAfterRemove(2, 3), 1);
  assert.equal(focusAfterRemove(0, 1), "input");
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
