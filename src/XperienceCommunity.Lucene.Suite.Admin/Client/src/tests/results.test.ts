import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { pointsText } from "../reports/report.ts";
import {
  applyEvidence,
  countedText,
  missingForApply,
  requiresText,
  significanceNote,
  variantName,
  verdictText,
  verdictTone,
  type Comparison,
  type ResultsReport,
  type ResultsVariant,
  type Verdict,
} from "./results.ts";

const compared = (verdict: Verdict): Comparison => ({ differencePoints: 1, verdict });

const variant = (verdicts: [Verdict, Verdict, Verdict], changes: Partial<ResultsVariant> = {}): ResultsVariant => ({
  key: "b",
  name: "Lighter synonyms",
  searches: 0,
  sessionDays: 0,
  clickThroughRate: null,
  noResultRate: null,
  conversionRate: null,
  averageClickPosition: null,
  clickThrough: compared(verdicts[0]),
  noResult: compared(verdicts[1]),
  conversion: compared(verdicts[2]),
  changes: [],
  changesSettings: false,
  changesRules: false,
  ...changes,
});

// Bug: a significant no-result difference is colored by the click-through rule, so fewer empty searches look bad, or a verdict below the sample gets a color.
test("verdicts are worded first and only significant ones get a direction, which a lower no-result rate makes good", () => {
  assert.deepEqual(
    (["notEnoughData", "tooFewEvents", "notSignificant", "higher", "lower"] as const).map((verdict) => [
      verdictText("noResult", verdict),
      verdictTone("clickThrough", verdict),
      verdictTone("noResult", verdict),
    ]),
    [
      ["Not enough data yet", null, null],
      ["Too few no-result searches to compare", null, null],
      ["No significant difference", null, null],
      ["Significantly higher", "good", "bad"],
      ["Significantly lower", "bad", "good"],
    ],
  );
  assert.equal(verdictText("conversion", "tooFewEvents"), "Too few conversions to compare");
});

// Bug: the Apply dialog claims an untested difference is not significant, or calls a variant with a significant difference unsupported.
test("the Apply dialog's evidence sentence follows the verdicts", () => {
  assert.equal(applyEvidence(variant(["notEnoughData", "notEnoughData", "notEnoughData"])), "The test hasn't reached the minimum sample, so no difference has been tested yet.");
  assert.equal(applyEvidence(variant(["notSignificant", "tooFewEvents", "notSignificant"])), "None of variant B's differences from the control is significant.");
  assert.equal(applyEvidence(variant(["notSignificant", "lower", "notSignificant"])), null);
});

// Bug: Apply is offered without the permission a change kind needs, or the reason names permissions the user already has.
test("Apply needs Manage A/B tests plus the permission of each kind of change, and the reason names only the missing ones", () => {
  const both = variant(["notEnoughData", "notEnoughData", "notEnoughData"], { changesSettings: true, changesRules: true });
  const rulesOnly = variant(["notEnoughData", "notEnoughData", "notEnoughData"], { changesRules: true });
  const all = { canManageTests: true, canManageIndexSettings: true, canManageRules: true };
  assert.deepEqual(missingForApply(both, all), []);
  assert.deepEqual(missingForApply(rulesOnly, { ...all, canManageIndexSettings: false }), []);
  assert.deepEqual(missingForApply(rulesOnly, { ...all, canManageRules: false }), ["Manage rules"]);
  assert.equal(
    requiresText(missingForApply(both, { canManageTests: false, canManageIndexSettings: false, canManageRules: true }), "en-US"),
    "Requires Site search → Manage A/B tests and Manage index settings",
  );
});

// Bug: a variant removed from an ended test shows another's name, or the control gets a variant label.
test("variants are named by key and name, a removed one by its key", () => {
  assert.deepEqual([variantName("control", "control"), variantName("b", "Lighter"), variantName("c", null)], ["Control", 'Variant B "Lighter"', "Variant C (removed)"]);
});

// Bug: the counted share divides by zero, reads above 100% when the index's totals are incomplete, or is not a percentage of the index's
// searches.
test("the counted share is of the index's searches, and without complete index totals only the counted searches are named", () => {
  const report = { counted: 314, total: 1000, cookieLevel: "Visitor" } as ResultsReport;
  assert.match(countedText(report, "en-US"), /^Counted 314 of 1,000 searches on this index since the test started \(31\.4%\)\./);
  assert.match(countedText({ ...report, total: 314 }, "en-US"), /^Counted 314 of 314 searches on this index since the test started \(100/);
  for (const total of [0, 313]) {
    const shown = countedText({ ...report, total }, "en-US");
    assert.match(shown, /^Counted 314 searches since the test started\. Only visitors with this test's variant cookie are counted\./);
    assert.doesNotMatch(shown, /%|—/);
    assert.match(shown, /at the Visitor level/);
  }
});

// Bug: the adjustment clause shows for a single variant, or is missing for several.
test("the significance note mentions the adjustment only when several variants are compared", () => {
  assert.doesNotMatch(significanceNote(1), /adjusted/);
  assert.match(significanceNote(3), /adjusted for comparing 3 variants with the control/);
});

// Bug: a difference loses its sign or shows a zero for a missing rate.
test("differences are signed percentage points with one decimal, a dash without a rate", () => {
  assert.deepEqual([pointsText(2.14, "en-US"), pointsText(-0.3, "en-US"), pointsText(null, "en-US")], ["+2.1 pp", "−0.3 pp", "—"]);
});
