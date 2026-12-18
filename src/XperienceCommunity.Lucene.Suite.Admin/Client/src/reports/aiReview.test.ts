import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { contentGapText, contentGaps, reviewReducer, synonymHandoff, synonymOf, triageActions, type AiReviewResult, type ReviewState, type TriageRow } from "./aiReview.ts";

const empty: AiReviewResult = { error: null, failed: false, noResults: [], synonyms: [], suggestions: [] };

const row = (overrides: Partial<TriageRow>): TriageRow => ({ queryText: "q", hasPlaceholder: false, searches: 3, kind: "typo", suggestion: null, ...overrides });

test("a run shows its results, the service's failure the generic error, and the server's refusal its own message", () => {
  const running = reviewReducer({ status: "idle" }, { type: "run" });
  assert.deepEqual(running, { status: "running" });

  assert.deepEqual(reviewReducer(running, { type: "answer", kind: "synonyms", result: empty }), { status: "results", kind: "synonyms", result: empty });
  for (const result of [{ ...empty, failed: true }, undefined]) {
    assert.deepEqual(reviewReducer(running, { type: "answer", kind: "noResults", result }), { status: "error", message: "The AI service did not answer. Try again." });
  }
  assert.deepEqual(reviewReducer(running, { type: "answer", kind: "noResults", result: { ...empty, error: "AI review is off." } }), {
    status: "error",
    message: "AI review is off.",
  });
});

test("Cancel stops the run, and an answer arriving after it is ignored", () => {
  const canceled = reviewReducer({ status: "running" }, { type: "cancel" });

  assert.deepEqual(canceled, { status: "idle" });
  assert.deepEqual(reviewReducer(canceled, { type: "answer", kind: "noResults", result: empty }), { status: "idle" });
});

test("picking another kind discards the last results but never a running review", () => {
  const results: ReviewState = { status: "results", kind: "noResults", result: empty };

  assert.deepEqual(reviewReducer(results, { type: "kind" }), { status: "idle" });
  assert.deepEqual(reviewReducer({ status: "running" }, { type: "kind" }), { status: "running" });
});

test("typos and missing synonyms hand over Add synonym with the suggested word; gaps and out-of-scope searches offer a rule", () => {
  assert.deepEqual(triageActions("typo"), ["tester", "synonym"]);
  assert.deepEqual(triageActions("missingSynonym"), ["tester", "synonym"]);
  assert.deepEqual(triageActions("missingContent"), ["tester", "rule"]);
  assert.deepEqual(triageActions("outOfScope"), ["tester", "rule"]);

  assert.equal(synonymOf(row({ kind: "typo", suggestion: "walnut" })), "walnut");
  assert.equal(synonymOf(row({ kind: "missingContent", suggestion: "bowls" })), undefined);
  assert.equal(synonymOf(row({ kind: "missingSynonym", suggestion: null })), undefined);
});

test("Copy writes exactly the content gaps, one per line, with their topic", () => {
  const rows = [
    row({ queryText: "bowl gouge", kind: "missingContent", suggestion: "bowl turning tools" }),
    row({ queryText: "walnt", kind: "typo", suggestion: "walnut" }),
    row({ queryText: "resin kits", kind: "missingContent", suggestion: null }),
    row({ queryText: "pizza", kind: "outOfScope" }),
  ];

  assert.deepEqual(contentGaps(rows).map((gap) => gap.queryText), ["bowl gouge", "resin kits"]);
  assert.equal(contentGapText(rows), "bowl gouge (bowl turning tools)\nresin kits");
});

test("Add synonym hands an idea's first term as the query and the rest as more terms", () => {
  assert.deepEqual(synonymHandoff({ kind: "oneWay", input: "wood", terms: ["walnut", "maple", "oak"], fixes: [], searches: 1 }), {
    query: "walnut",
    terms: ["maple", "oak"],
  });
});
