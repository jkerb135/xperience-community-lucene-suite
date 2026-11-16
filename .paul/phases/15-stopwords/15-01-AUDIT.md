# Enterprise Plan Audit Report

**Plan:** .paul/phases/15-stopwords/15-01-PLAN.md
**Audited:** 2026-11-15
**Verdict:** Conditionally acceptable → acceptable after the upgrades below

---

## 1. Executive Verdict

Conditionally acceptable. The layering is right: storage copies the synonym pattern, removal sits after synonym expansion, and rules, analytics and activities keep the typed text. Search fails open on errors.

One defect would silently return zero results for real visitors: a query whose only non-stopword parts are punctuation. The plan also left two behaviours ambiguous:
- which removed words the response reports;
- what the audit trail records.

With those fixed, I would approve it.

## 2. What Is Solid

- **Copies existing patterns instead of adding new ones:**
  - storage follows the synonym module class;
  - caching uses a Kentico cache dependency;
  - the provider throttles invalid-row warnings.

  These patterns are already proven on web farms, including cache invalidation through `TouchCacheDependencies`.
- **The visitor's original text is kept where it is used:**
  - rules evaluate `request.Query`;
  - analytics capture and activities read the request, not the stripped text.

  This preserves the reporting and surfacing guarantees.
- **The query text override is local to `SearchExecutor`:** the stripped text replaces `request.Query` only in `CreateQuery`/`TextQuery`, so `ISearchQueryFactory` (public) does not change.
- **Fail-open with a visible signal:** a failure sets `StopwordsFailed` and writes one throttled warning, and the existing catch-and-rerun path is reused.
- **The installer change is add-only:** it bumps to v9 behind the existing lock and downgrade guard, and leaves v1–v8 objects untouched.

## 3. Enterprise Gaps Identified

1. **Punctuation-only remainder gives zero results (silent).**
   - "the - buy" strips to "-". The analyzer produces no terms from it, `DefaultSearchQueryFactory` builds an empty `BooleanQuery`, and the visitor sees no results.
   - Neither the response nor the log shows why.
2. **`RemovedStopwords` was ambiguous.** It was not stated whether words stripped from synonym variants are listed. The query tester and API consumers would read it differently.
3. **The audit trail lacked substance.** The change-log entry recorded only a word count. "Who made 'shoes' a stopword and broke search for shoes" could not be reconstructed from the event log, whereas synonym entries already log their terms.
4. **The public API baseline was incomplete.** `StopwordSetInfo` is public, but the plan assigned PublicAPI.Unshipped.txt to Task 2 only. The build would catch it, but late.
5. **No total cap per index.** The number of sets per index is unbounded. A huge set count costs memory in the cached `HashSet`, but lookups stay O(1).
6. **Insights can't explain stopword effects.** A stopword that removes a meaningful word can turn a query into a no-result query. Insights show the typed text with no hint that a stopword caused it.
7. **Mixed-version web farm.** During a rolling upgrade, a v8 node sees schema v9 and stops rolling up, logging a warning. This is existing behaviour of the version gate and isn't new here.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Punctuation-only remainder gives silent zero results | AC-3, Task 1 action, Task 2 verify | Words with an empty match key never count as kept words. With no meaningful kept word, the full text is searched. Engine and end-to-end tests added. |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | `RemovedStopwords` ambiguous | AC-3, Task 2 verify | Defined as words removed from the visitor's text only. A test checks that a stopword inside a synonym replacement is removed but not listed. |
| 2 | Change log lacks the words | Task 1 action + verify, files_modified | The entry lists the words, clipped to 1,000 characters like the other entries. A test is added in `ChangeLogDatabaseTests`. |
| 3 | `StopwordSetInfo` missing from the public API baseline step | Task 1 action | Its members go into PublicAPI.Unshipped.txt in Task 1. |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | No total word cap per index | Lookups stay O(1). Memory is bounded by what marketers can enter, and the 15-02 editor will enforce limits per set. Revisit if the editor allows bulk import. |
| 2 | Insights don't attribute no-results to stopwords | Insights are out of scope for this plan. The query tester shows the removed words, which is the diagnostic path. |
| 3 | Mixed-version farm rollup pause | Existing, logged behaviour of the version gate. Not introduced by this plan. |

## 5. Audit & Compliance Readiness

- **Evidence:** every create, update or delete of a set writes an event-log entry with the user, index, name and words. The schema version is recorded.
- **Silent failures:** a load or apply failure shows as `StopwordsFailed`, a throttled warning, and the query tester's failure message. Invalid rows are logged. The zero-result path from finding 1 is closed.
- **Reconstruction:** the event log, combined with the stored sets and `RemovedStopwords` in the query tester, can explain why a query matched what it did.
- **Ownership:** stopwords follow the synonym data model. Editing rights arrive with 15-02, behind Manage synonyms. Until then, only code or SQL can write sets, which is acceptable because no UI exposes writes.
- **Privacy:** no visitor data is added, and analytics still store the typed, scrubbed text.

## 6. Final Release Bar

- **Must be true before this ships:**
  - the punctuation fallback is implemented and tested;
  - rules, analytics and activities provably see the typed text;
  - the rules-overhead p95 test passes;
  - PublicAPI.Unshipped.txt is complete;
  - APPROVAL-CHECKS #24 is recorded.
- **Risks if shipped as is:**
  - marketers can't edit sets until 15-02;
  - a large per-index set count is unbounded (deferred 1);
  - insights don't attribute effects to stopwords (deferred 2).
- I would sign off on it with the upgrades applied.

---

**Summary:** Applied 1 must-have + 3 strongly-recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
