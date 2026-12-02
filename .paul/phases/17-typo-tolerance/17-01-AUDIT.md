# Enterprise Plan Audit Report

**Plan:** .paul/phases/17-typo-tolerance/17-01-PLAN.md
**Audited:** 2026-11-29
**Verdict:** Conditionally acceptable. It is ready for APPLY now that the upgrades below are applied.

---

## 1. Executive Verdict

The architecture is right: corrections come from the index's own terms and are added as a weighted variant, after synonyms and stopwords, off by default and fail-open. As written, the plan left three things undefined, each of which would have caused a build failure or a production defect:

1. **No edit distance helper in Lucene core.** The tie-break needs an edit distance. In 4.8.0-beta00017, Lucene core has no public one: `Lucene.Net.Search.Spell` is in the Suggest package, which the Suite does not reference (checked against the core XML docs). A worker would likely have added the package, which breaks the "no new package" boundary.
2. **Analysis edge cases undefined.** An analyzer can turn one typed word into zero tokens (a stopword) or several ("e-mail"), and the plan didn't say what happens then.
3. **No upper limit on word length.** The search box and suggestion paths are public. A 2-edit automaton for an arbitrarily long word is an avoidable cost, and the request has no query-length cap of its own.

I would approve the plan for production with these fixed.

## 2. What Is Solid

- **The variant model.** It reuses the synonym DisjunctionMax path, so exact matches outrank typo matches by construction, and host `ISearchQueryFactory` implementations keep working.
- **Off by default, per index.** An upgrade changes no existing rankings; marketers opt in.
- **Fail-open with its own flag.** A dictionary failure never fails a search, and the failure is visible on the response.
- **Cost is proven by counting.** Using a term-examined count instead of wall-clock time avoids the timing-test noise already seen on this machine.
- **Typed text everywhere else.** Rules, analytics and suggestions keep the typed text, which matches every earlier rewrite stage.
- **Storage reuses 16-01's pattern.** Per-setting fallback, the installer guard and the change log are all inherited.

## 3. Enterprise Gaps Identified

1. **Edit distance:** no core API for it (see the verdict).
2. **Zero-token and multi-token words:** unspecified.
3. **Word length:** no upper bound.
4. **Total cost per query:** unbounded. 50 candidates × up to 50 fields × 10 words gives a worst case of 25,000 terms.
5. **The candidate cap is not best-first.** `FuzzyTermsEnum` yields matches in term order, so the cap can stop before the best candidate. The plan implied "the closest term".
6. **2-edit lookups always run** for long words, even when a 1-edit candidate exists. That costs more, and a 1-edit candidate is usually the better correction.
7. **ID-like terms can be chosen as corrections.** Since 16-02 the editor offers every indexed field, so a GUID or SKU field in the field list could supply terms with digits as corrections.
8. **Analytics side effect not documented.** Typo matches raise hit counts, so fewer searches count as "no results" in reports and insights. That is intended, but marketers comparing periods need to know.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | No core edit-distance API (gap 1) | Task 1 audit additions; AC-7 | Private optimal-string-alignment distance; the Suggest package is explicitly forbidden |
| 2 | Zero-token and multi-token words (gap 2) | Task 1; AC-7 | Only a word that analyzes to exactly one token is a candidate; anything else stays as typed |
| 3 | Unbounded word length (gap 3) | Task 1; AC-6 | Words over 40 characters are skipped |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | No total budget per query (gap 4) | Task 1; AC-6; verify | Budget of 2,000 terms per query; remaining words stay as typed; falsification added |
| 2 | The cap is not best-first (gap 5) | Task 1 | "Best among the terms examined", stated in the doc comment |
| 3 | 2-edit lookups always run (gap 6) | Task 1; AC-6 | 1-edit pass first; the 2-edit pass only when the word has no 1-edit candidate |
| 4 | ID-like corrections (gap 7) | Task 1; AC-7; verify | Candidate terms containing a digit are discarded; falsification added |
| 5 | Analytics side effect (gap 8) | Task 2 docs | rules-and-synonyms.md explains the effect on hit counts and "no results", and that a correction may be a stored stem |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | Candidates are not limited to tokenized text fields | Lucene 4.8 FieldInfos don't record "tokenized". The digit filter catches the common ID cases; record in KNOWN-LIMITATIONS |
| 2 | Corrections on stemmed fields show the stem | Search still matches. The tester display in 17-02 may reword it; record in KNOWN-LIMITATIONS |
| 3 | Typo settings per field | Out of scope by design (one setting per index), like the other settings |

## 5. Audit & Compliance Readiness

- **Evidence:** the corrections made are on the response, and the query tester shows them in 17-02. Setting changes go to the existing INDEX_SETTINGS event-log entry.
- **Silent failures:** none. The failure flag and a throttled warning cover dictionary errors; invalid saved values fall back with one log per name.
- **Reconstruction:** search behaviour depends only on the index terms and the effective settings, both inspectable. The engine is deterministic: the tie-break ends in ordinal order.
- **Privacy:** nothing new is stored; corrections are computed for each request.

## 6. Final Release Bar

- **Before it ships:** AC-1 to AC-7 pass with the listed falsifications, the installer goes v10 → v11 cleanly, and the public API is recorded.
- **Remaining risk:** on very large dictionaries the cap can miss a better candidate. Corrections on stemmed fields show stems.
- **Sign-off:** with the upgrades applied, yes.

---

**Summary:** Applied 3 must-have and 5 strongly-recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY.

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
