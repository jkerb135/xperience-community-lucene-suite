# Enterprise Plan Audit Report

**Plan:** .paul/phases/18-did-you-mean-curated/18-01-PLAN.md
**Audited:** 2026-12-08
**Verdict:** Conditionally acceptable. It is acceptable once the upgrades below are applied, and they have been.

---

## 1. Executive Verdict

As first written, the plan would have shown visitors the index's analyzed terms. On any index with a stemming analyzer, that means stems such as "runn shoe". The plan also built the suggestion from the internal search variant, which has the stopwords stripped out. Both mistakes would show up on the live site, in front of visitors.

The two fixes are small and fit inside the plan's existing design. With them applied, I would approve the plan.

## 2. What Is Solid

- **Link only.** The suggestion never auto-searches or replaces results, and the click starts an ordinary new search. Analytics, rules and activities therefore keep seeing exactly what the visitor typed, so the reports stay honest.
- **Reuse.** The plan reuses the cached, filtered suggestion candidates and the blocklist. A mostly-zero-result query can never be proposed, and the blocklist covers both sources.
- **Fail-open.** Errors are fail-open and flagged (`DidYouMeanFailed`), matching every other rewrite step.
- **No extra search.** The suggestion is computed only below the threshold and costs nothing for normal searches.
- **Widget markup.** Without a suggestion, the widget's markup is byte-identical, so existing sites see no change.
- **Public API change is acceptable.** `ISuiteSuggestions` is not in `PublicAPI.Shipped.txt`; nothing has been released to NuGet. Adding an interface member is therefore not a breaking change for anyone.

## 3. Enterprise Gaps Identified

1. **Stems shown to visitors.** `TypoEngine.Correct` replaces each word with the index term, which is the analyzed form. A stemming analyzer shows stems, and the query tester already shows them to marketers.
2. **Wrong display text.** The engine's input is the text with stopwords removed. Showing its variant would drop the visitor's stopwords.
3. **Database load on the search path.** A cache miss means the first zero-result search after expiry runs the SearchDaily candidate query inside the request. Autocomplete has the same cost, but search did not have it before. Cancellation was not specified.
4. **Content exposure.** Index-terms suggestions expose any word in the searched fields of any indexed item. The Suite's search already returns those items, so nothing new is exposed through search. Site owners should still be told about it.
5. **Input limits on the new method.** `DidYouMeanAsync` input normalization and limits were left implicit.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Stems shown to visitors | AC-2, Task 1 action and tests | The index-terms source uses only fields whose analyzer keeps words as typed apart from lowercasing. This is checked with a fixed probe, cached per index. A stemming-analyzer test proves no stem is shown. |
| 2 | Display text built from the stopword-stripped variant | AC-2, Task 1 | The suggestion is the visitor's typed text with only the corrected words replaced; `Correct` runs on the typed text. Test: stopword plus trailing comma. |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Cancellation on the search path | AC-3, AC-5 | The request token reaches the candidate load and the index read. A canceled request is not a failure and logs nothing. |
| 2 | Cold-cache latency unknown | Task 4 verify, verification | Cold and warm latency are measured on the host. More than 50 ms gives a KNOWN-LIMITATIONS entry. |
| 3 | Content exposure not documented | Task 4 verify | The docs warn that suggestions draw on every indexed term and that the blocklist removes unwanted words. |
| 4 | `DidYouMeanAsync` limits | AC-5 | Same normalization and `MaxInputLength` as `SuggestAsync`. |
| 5 | Scope creep into TypoEngine | Boundaries | No new TypoEngine parameters; Did you mean passes its own field list. |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | The suggestion is not checked to return results (would need an extra count query) | Moved to plan 18-02 (user, 2026-12-08). |
| 2 | Did-you-mean acceptance is not measured in reports | Needs an analytics contract change. Moved to plan 18-02 (user, 2026-12-08). |
| 3 | Word splits and joins ("run ning", "runningshoes") | Moved to plan 18-02 (user, 2026-12-08). |
| 4 | Curated suggestions as a Did-you-mean source | Belongs to 18-03 once curated data exists. |

## 5. Audit & Compliance Readiness

- **Personal data.** No new personal data is stored. The suggestion text is not recorded, and analytics stay identity-free.
- **Failures are visible.** They show as `DidYouMeanFailed` and a throttled warning; no failure is silent.
- **Settings changes are audited.** Index settings changes flow through the existing INDEX_SETTINGS event-log entry.
- **Public endpoint.** It sits behind the existing per-index opt-in and rate limiter, and returns strings only.

## 6. Final Release Bar

Before this ships:
- No stem or internal variant ever reaches a visitor (both proven by tests).
- The full suites pass.
- Cold-cache latency is recorded.
- The docs carry every scenario plus the exposure note.

**Remaining risks:**
- Suggestions can lead to a search that still finds nothing (deferred 1).
- Sites with stemming analyzers get popular-search suggestions only.

I would sign off with these in place.

---

**Summary:** Applied 2 must-have + 5 strongly-recommended upgrades. Deferred 4 items.
**Plan status:** Updated and ready for APPLY

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
