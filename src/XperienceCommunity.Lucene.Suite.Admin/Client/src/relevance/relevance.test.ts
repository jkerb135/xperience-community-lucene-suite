import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { baselineText, gradeChanges, hasChanges, panelReducer, type GradedResult, type MeasureResult, type PanelState, type SearchAnswer, type SearchResult } from "./relevance.ts";

const result = (itemGuid: string, grade: number | null, isDraft = false): SearchResult => ({ itemGuid, title: itemGuid, url: null, grade, isDraft });

const answer = (...results: SearchResult[]): SearchAnswer => ({ error: null, query: "lathe", results });

/** The panel after a search for "lathe" answered with `results`. */
const ready = (...results: SearchResult[]) => panelReducer(panelReducer({ status: "idle" }, { type: "search", query: "Lathe" }), { type: "answer", answer: answer(...results) });

const results = (state: PanelState): readonly GradedResult[] => ("results" in state ? state.results : assert.fail(`no results in ${state.status}`));

test("a search loads, then shows its results under the query as graded, or the server's refusal, or the generic error", () => {
  const loading = panelReducer({ status: "idle" }, { type: "search", query: "Lathe " });
  assert.deepEqual(loading, { status: "loading", query: "Lathe " });

  const shown = panelReducer(loading, { type: "answer", answer: answer(result("a", 3)) });
  assert.equal(shown.status, "ready");
  assert.equal("query" in shown && shown.query, "lathe");

  assert.deepEqual(panelReducer(loading, { type: "answer", answer: { ...answer(), error: "Enter a search." } }), { status: "error", query: "Lathe ", message: "Enter a search." });
  assert.deepEqual(panelReducer(loading, { type: "answer", answer: undefined }), { status: "error", query: "Lathe ", message: "The search could not run. Try again." });
});

test("a drafted grade keeps its Drafted tag until a person changes or confirms it", () => {
  const state = ready(result("a", 2, true), result("b", 1, true), result("c", null));

  const changed = panelReducer(state, { type: "grade", itemGuid: "a", grade: 3 });
  const confirmed = panelReducer(changed, { type: "confirm", itemGuid: "b" });

  assert.deepEqual(
    results(confirmed).map((row) => [row.itemGuid, row.grade, row.isDraft]),
    [
      ["a", 3, false],
      ["b", 1, false],
      ["c", null, false],
    ],
  );
});

test("Save sends every graded result, a draft as a draft, a null for a cleared stored grade, and nothing for ungraded results", () => {
  let state = ready(result("kept", 2), result("cleared", 1), result("draft", 3, true), result("never", null), result("new", null));
  state = panelReducer(state, { type: "grade", itemGuid: "cleared", grade: null });
  state = panelReducer(state, { type: "grade", itemGuid: "new", grade: 0 });

  assert.deepEqual(gradeChanges(results(state)), [
    { itemGuid: "kept", grade: 2, isDraft: false },
    { itemGuid: "cleared", grade: null, isDraft: false },
    { itemGuid: "draft", grade: 3, isDraft: true },
    { itemGuid: "new", grade: 0, isDraft: false },
  ]);
});

test("Save is offered only for unsaved grades, and a saved panel holds nothing unsaved until the next change", () => {
  const state = ready(result("a", 2), result("b", 1, true));
  assert.equal(hasChanges(results(state)), false);

  const confirmed = panelReducer(state, { type: "confirm", itemGuid: "b" });
  assert.equal(hasChanges(results(confirmed)), true);

  const saving = panelReducer(confirmed, { type: "save" });
  const saved = panelReducer(saving, { type: "saved", result: { error: null, count: 2 } });
  assert.equal(saved.status, "saved");
  assert.equal(hasChanges(results(saved)), false);
  assert.equal(hasChanges(results(panelReducer(saved, { type: "grade", itemGuid: "a", grade: null }))), true);
});

test("a refused save keeps the edits and shows why", () => {
  const edited = panelReducer(ready(result("a", null)), { type: "grade", itemGuid: "a", grade: 3 });
  const saving = panelReducer(edited, { type: "save" });

  const refused = panelReducer(saving, { type: "saved", result: { error: "Nothing was saved.", count: 0 } });
  const failed = panelReducer(saving, { type: "saved", result: undefined });

  assert.deepEqual(refused, { ...edited, error: "Nothing was saved." });
  assert.equal("error" in failed && failed.error, "The change could not be saved. Try again.");
  assert.equal(hasChanges(results(refused)), true);
});

test("the baseline names the measured ranking method, so a method switch shows in the header", () => {
  const methods = [
    { identifier: "", name: "Standard ranking", description: null },
    { identifier: "LuceneSuite.Hybrid", name: "Hybrid", description: null },
  ];
  const measure: MeasureResult = { error: null, rankingMethod: "", meanNdcg: 0.7139, scoredSearches: 24, rows: [] };

  assert.equal(baselineText(measure, methods, "en-US"), "Mean NDCG@10: 0.71 over 24 graded searches (Standard ranking)");
  assert.equal(baselineText({ ...measure, rankingMethod: "lucenesuite.hybrid", meanNdcg: 1, scoredSearches: 1 }, methods, "en-US"), "Mean NDCG@10: 1.00 over 1 graded search (Hybrid)");
  assert.equal(baselineText({ ...measure, meanNdcg: null }, methods, "en-US"), "No search has a relevant result graded yet, so there is no baseline.");
});

test("an answer arriving after the panel closed is ignored", () => {
  const closed = panelReducer(panelReducer({ status: "idle" }, { type: "search", query: "lathe" }), { type: "reset" });

  assert.deepEqual(panelReducer(closed, { type: "answer", answer: answer(result("a", 3)) }), { status: "idle" });
});

test("AI drafts fill only ungraded results, each marked Drafted, and ignore items not shown", () => {
  const state = ready(result("graded", 1), result("Empty", null), result("other", null));

  const drafted = panelReducer(state, {
    type: "drafts",
    grades: [
      { itemGuid: "graded", grade: 3 },
      { itemGuid: "empty", grade: 2 },
      { itemGuid: "unknown", grade: 3 },
    ],
  });

  assert.deepEqual(
    results(drafted).map((row) => [row.itemGuid, row.grade, row.isDraft]),
    [
      ["graded", 1, false],
      ["Empty", 2, true],
      ["other", null, false],
    ],
  );
  assert.deepEqual(gradeChanges(results(drafted)).find((change) => change.itemGuid === "Empty"), { itemGuid: "Empty", grade: 2, isDraft: true });
});
