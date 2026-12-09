# Enterprise Plan Audit Report

**Plan:** .paul/phases/18-did-you-mean-curated/18-02-PLAN.md
**Audited:** 2026-12-08
**Verdict:** Conditionally acceptable. It was acceptable once the findings below were applied.

---

## 1. Executive Verdict

**Conditionally acceptable.** The scope is tight: engine only, with no schema, settings, public API or UI changes. Fail-open behavior is inherited from 18-01. Three defects in the plan as written would have shipped wrong behavior:

1. **The result check compared unlike numbers.** It compared the suggestion's plain count against `response.TotalHits`. That total includes facet filters, synonym and typo variants, and rule hides and pins. On a faceted search, a suggestion that finds fewer results than the visitor's own text would still be shown.
2. **The join example could never work.** The plan's own example ("run ning") can never join under the user's rule that each part is at least MinWordLength (default 4; "run" has 3 letters). It also has no rule for words that are next to each other in the search text only because a stopword between them was removed.
3. **AC-4 contradicted 18-01.** It required popular-search suggestions to keep the typed shape. In 18-01, a popular suggestion is the candidate's own text.

After the fixes, I would approve it.

## 2. What Is Solid

- **Plan boundaries.** `TypoEngine` stays read-only, and the 18-01 equal-count rule stays as it is. This keeps the regression surface to the new paths.
- **Search cost.** All lookups are exact term seeks, and the split points per word are bounded. A search costs no more than O(words × length × fields).
- **Count queries.** Counts use a total-hit count without loading documents, and they run only below the threshold. Searches above it are unaffected.
- **Failures.** A failure or a cancellation is handled exactly like 18-01: `DidYouMeanFailed` is set, the warning is throttled, and a canceled request sets no flag.
- **Tests.** Mutation proof is required for both new rules.

## 3. Enterprise Gaps Identified

1. The result check compared the suggestion's plain count with the typed search's full `TotalHits` (with facets, variants and rules), which is not a like-for-like comparison.
2. The join example contradicted the part-length rule. Joins also had no requirement that the two words be adjacent in the typed text, so "note the book" could have become "notebook" with the stopword dropped.
3. AC-4 extended the "typed shape" rule to the popular-search source, which 18-01 does not do.
4. The index-words source had no rule for which split or join wins when several qualify, so the "one per suggestion" limit was not deterministic.
5. `DidYouMeanAsync` borrows the searcher only when no candidate qualifies. The result check needs it for popular suggestions too, so the "borrow at most once" requirement means a restructure, and the plan did not say so.
6. Changing the `Pick` signature affects the 18-01 tests. The plan said not to change those tests without saying how.
7. The latency check had no pass bar.
8. KNOWN-LIMITATIONS was listed under verification, but no task wrote to it.
9. When the result check rejects a suggestion, nothing records it. A marketer asking "why no suggestion?" has no trace.
10. The plain count still includes documents that rules hide.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Unlike comparison in the result check | AC-1, Task 2 | Both sides use the plain count. The typed count is computed once, lazily. At most 3 count queries per search. New test: a faceted search where the typed text wins. |
| 2 | Joins across a removed stopword; the join example was impossible | Objective, AC-2, AC-3, AC-4, AC-5 docs rows | The two words must be adjacent in the typed text, with only whitespace between. The example is now "note book". A docs row covers a join refused because a part is short. |
| 3 | AC-4 contradicted 18-01 for popular suggestions | AC-4 | The rule applies to index-words changes only. A popular suggestion stays the candidate's text. |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Which split or join wins was not decided | AC-3 | The leftmost join wins, otherwise the leftmost split. Other words still get spelling corrections. Document frequency is summed over the eligible fields. |
| 2 | `DidYouMeanAsync` restructure not stated | Task 2 | The whole pick runs inside one `UseSearcher` call, and the old comment is updated. |
| 3 | 18-01 tests and the new `Pick` signature | Task 2 | Those tests pass an always-true check, and their expectations do not change. |
| 4 | No latency bar | AC-5 | The 18-01 bar of 50 ms applies. Going over it needs a KNOWN-LIMITATIONS entry. |
| 5 | KNOWN-LIMITATIONS had no owning task | Task 3 | Three entries: the plain-count approximation (including rule-hidden documents), one change per suggestion, and short parts never joined or split. |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | No trace when the result check rejects a suggestion | Showing it would need query tester UI changes, which this plan's boundaries exclude. The measurement plan (18-03) adds reporting on suggestions that are shown, which is where this belongs. |
| 2 | The count includes documents hidden by rules | Exact counting would run the full rules pipeline twice per search. Recorded in KNOWN-LIMITATIONS. |
| 3 | Short parts are not joined ("web site") | This is the user's chosen rule (parts at least MinWordLength). Recorded in KNOWN-LIMITATIONS, and can be revisited with data from 18-03. |

## 5. Audit & Compliance Readiness

- **Evidence:** tests that are proven by breaking the code, the full suite counts, host latency and screenshots, and APPROVAL-CHECKS #31.
- **Silent failures:** count failures set `DidYouMeanFailed` and log a throttled warning. A rejection by the result check is intended behavior, and is not logged (deferred item 1).
- **Reconstruction:** the behavior can be worked out from the index, the candidates and the plain counts, all of which are reproducible in the query tester.
- **Privacy:** no new data is stored and nothing identifies a visitor.

## 6. Final Release Bar

- **Before this ships:** both counts measured the same way; joins only between words that are adjacent in the typed text; the 18-01 behavior unchanged for popular suggestions and for equal word counts; all suites green; latency under 50 ms.
- **Risks that remain:** the plain count ignores rules, synonyms and typo variants. Joins miss short fragments.
- **Sign-off:** I would sign it with the applied fixes.

---

**Summary:** Applied 3 must-have and 5 strongly recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY.

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
