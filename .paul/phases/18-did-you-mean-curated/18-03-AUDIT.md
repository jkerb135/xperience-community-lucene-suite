# Enterprise Plan Audit Report

**Plan:** .paul/phases/18-did-you-mean-curated/18-03-PLAN.md
**Audited:** 2026-12-08
**Verdict:** Conditionally acceptable. I would approve it with the fixes below applied.

---

## 1. Executive Verdict

**Conditionally acceptable.** The data design is sound. Acceptance is linked by the id of the search that showed the suggestion, so it lands on the typed query's row. The schema change only adds columns, and the UI is bound to a brief the user confirmed.

Two gaps would have shipped unsafe behavior:

1. **The acceptance link was keyed by search id alone.** It ignored the index, and it did not require the accepting search to come after the showing one. A `dym` value that is stale or crafted, or that points at a search on another index, could credit a search that never offered that suggestion.
2. **"Block suggestion" in the new view had no stated permission gate.** A marketer allowed to read reports but not to manage the blocklist would see an action they cannot use. Worse, the action could be wired to bypass the check.

## 2. What Is Solid

- **The link design.** Linking by search id, rather than continuing the typed search, avoids the `CountedText` misattribution, and the reason is logged in decisions.md.
- **Privacy.** No new identifying data is collected. `DidYouMeanOf` is a random id the site itself issued, and the suggestion text goes through `QueryScrubber`. This holds even though index-term suggestions contain the visitor's own words.
- **Schema.** The installer change is add-only with nullable columns, and the rollup job keeps its version gate. Rows written before version 13 count as 0.
- **Rollup inputs.** The rollup's raw window (±AttributionWindow) already loads the rows that accepting searches need across midnight, so the store needs no new query shape.
- **Positional sums.** `SummedColumns` and `ToTotals` read sums by position, and the plan names that hazard explicitly.

## 3. Enterprise Gaps Identified

1. Acceptance was keyed by search id only: no index check, and no requirement that the accepting row come after the showing row.
2. No stated behavior for an accepting row whose `DidYouMeanOf` matches nothing.
3. No authorization rule for Block suggestion, the new view or the new props.
4. The link's id source was unclear. "Passes the current search's SearchId" did not say it must be the id the capture service records (`response.SearchId`). An untracked or filtered search could still have a minted id.
5. `MergeCollationDuplicates` had no rule for picking the text when collation duplicates are merged.
6. `SearchInsightService` keeps its own column list, and nothing guarded it against the new columns.
7. The 18-01 widget tests assert the exact `?q=…` link. They will change, and the plan did not say so.
8. The off-state link to Index settings needs a page path prop, which was not listed.
9. An output-cached results page would give every visitor the same search id.
10. Bots following the `rel="nofollow"` link are already excluded by `AnalyticsRequestFilter` at capture.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Acceptance attribution integrity | AC-3, Task 2 tests | The accepting row must be on the same index and after the showing row, within the window. Unmatched ids count nowhere. New tests: another index, an unknown id, an earlier row, a double click. Mutation of the same-index check. |
| 2 | Authorization for Block suggestion and the new view | AC-5, AC-6, Task 4, verification | Block suggestion follows the existing blocklist permission gate. The view and props go through the existing page and its permission. A page test checks the gate. |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Link id source and tracking | Task 3 | The link uses `response.SearchId`, and carries `dym` only when the search is tracked. |
| 2 | 18-01 link tests change | Task 3 | The exact-link tests are updated explicitly; the golden stays as it is. |
| 3 | Collation merge text rule | AC-3 | The higher shown count wins, then the ordinal-first text. |
| 4 | Insights unaffected | AC-5, Task 2 | A test pins an existing insight case. |
| 5 | Off-state link path | Task 4 | Index settings path prop added. |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | Output-cached results pages share one search id | The Suite's analytics already assume one search id per request. Recorded in KNOWN-LIMITATIONS. |
| 2 | "+n more" counts one text per query and day | A documented approximation. Exact counts would need a per-text table. |
| 3 | Bot clicks on the suggestion link | Bots are already excluded by `AnalyticsRequestFilter` at capture, for both the showing and the accepting search. |

## 5. Audit & Compliance Readiness

- **Evidence:**
  - rollup tests covering every attribution edge, each proven by a deliberate break;
  - installer tests from version 12 and from a fresh install;
  - host counts checked against the searches made;
  - screenshots and APPROVAL-CHECKS #32.
- **Silent failures:** a malformed `dym` value is ignored and never fails the search. Unmatched acceptances are simply not counted, which is the intended behavior.
- **Reconstruction:** raw rows keep `DidYouMeanOf`, `DidYouMeanText` and `DidYouMeanSource` for 48 hours, and the daily rows are reproducible from them.
- **Privacy:** contract §4 still holds; the new fields are a random id and scrubbed text.

## 6. Final Release Bar

- **Before shipping:** attribution limited to the same index, the showing row first, and the window; the permission gate on Block suggestion; positional sums verified; installer 12 → 13 verified; the UI matching the brief.
- **Risks that remain:** cached pages; the "+n" approximation; acceptances outside the window are not counted.
- **Sign-off:** I would sign it with the applied fixes.

---

**Summary:** Applied 2 must-have and 5 strongly recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY.

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
