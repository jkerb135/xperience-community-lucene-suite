---
phase: 17-typo-tolerance
plan: 01
subsystem: search
tags: [typo-tolerance, fuzzy, relevance, index-settings, installer]

requires:
  - phase: 15-stopwords
    provides: stopword-free original text (typo variant is built from it)
  - phase: 16-index-settings
    provides: per-index settings row, saved ?? appsettings merge, INDEX_SETTINGS change log
provides:
  - TypoEngine (corrections from the index's own terms via Lucene core FuzzyTermsEnum)
  - Installer v11 typo columns (TypoEnabled, TypoMinWordLength, TypoTwoEditMinLength, TypoWeight)
  - LuceneSuite:Typos appsettings defaults (off) and validation
  - SuiteSearchRequest.ApplyTypoTolerance; SuiteSearchResponse.AppliedCorrections and TypoToleranceFailed
affects: [17-02 editor fields + query tester display, 18 "Did you mean" (shares edit distance)]

tech-stack:
  added: []
  patterns:
    - "Typo variant joins the synonym DisjunctionMax at TypoWeight, so exact matches outrank it by construction"
    - "Cost proven by a counted terms-examined figure, not wall-clock"

key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite/Typos/TypoEngine.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/TypoEngineTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/TypoSearchTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/* (info, limits, serializer, provider, effective settings)
    - src/XperienceCommunity.Lucene.Suite/Analytics/AnalyticsModuleInstaller.cs (v11)
    - src/XperienceCommunity.Lucene.Suite/Search/* (options, validator, service, executor, request, response)
    - src/XperienceCommunity.Lucene.Suite/PublicAPI.Unshipped.txt
    - docs/configuration.md, docs/public-api.md, docs/rules-and-synonyms.md

key-decisions:
  - "Corrections only from the index's terms; no Lucene.Net.Suggest (private OSA distance)"
  - "Off by default, opt-in per index; request flag defaults to true"
  - "If the search with the typo variant fails, rerun without it (fail-open)"

duration: 1 Opus worker (both tasks, worktree) + main-session review
completed: 2026-11-29T00:00:00Z
description: "Typo tolerance: corrected-word variant from the index's own terms, weighted below exact matches, off by default per index, bounded and fail-open"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 17 Plan 01: Typo tolerance engine and search integration Summary

**Searches can now forgive typos. When an index has typo tolerance on, misspelled words are corrected from that index's own terms and the corrected text is searched as one extra variant at a lower weight, so exact matches always rank first. It is off by default, capped in cost, and a failure never fails the search.**

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Corrections from the index's terms | Pass | One test per rule: exact-match skip, min length, digits, 1 vs 2 edits by length, tie-break (doc freq, distance, ordinal), no-change → no variant, case-insensitive via the analyzer |
| AC-2: Ranking, exact first | Pass | Fixture changed (see deviations). With typos off, A is absent; on, B ranks above A; DisjunctionMax not summed |
| AC-3: Rewrite order | Pass | Synonym + stopword on the same query; variant built from the stopword-free original only; rules, analytics and suggestions see the typed text; all-stopword text still corrected |
| AC-4: Settings | Pass | Defaults off; per-index row turns one index on; out-of-range row values fall back alone and log once; appsettings validator stops startup by key; installer v10 → v11 adds four nullable columns; change log covers them. Upgrade tested against a simulated v10 database only |
| AC-5: Request flag, response, fail-open | Pass | `ApplyTypoTolerance = false` adds no variant; `AppliedCorrections` empty when none; dictionary failure → search succeeds, `TypoToleranceFailed`, throttled warning; blank text does no work |
| AC-6: Bounded cost | Pass | Counted caps: per word per field, 10 words, 2,000 terms per query, words over 40 characters skipped, 2-edit pass only without a 1-edit candidate, one dictionary read per search |
| AC-7: Edge cases | Pass | Zero- and multi-token words stay as typed; digit candidates discarded; private OSA distance, no Suggest package |

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: engine, settings columns (v11), appsettings defaults and validation | `ec8258d` | feat | TypoEngine, IndexSettings columns, installer v11, options + validator, PublicAPI |
| Task 2: search integration, request flag, response fields, fail-open, docs | `0ced349` | feat | Search service/executor, request/response, TypoSearchTests, three docs pages |

## Verification

- Review run (main session, after fast-forward): 1124 passed / 1 failed / 6 skipped (1131). The failure is `RulesOverhead_StaysUnderTenMillisecondsAtP95`, which fails every solo run on this machine, base included; no rules code touched.
- Falsifications: all 8 failed their named test with the code broken. The TypoWeight falsification first passed (fixture word frequencies kept the exact match on top even at weight 1.0); the fixture was fixed so the weight decides.
- Build: 0 warnings (warnings are errors); no RS0016/RS0017.

## Deviations from Plan

| Deviation | Why | Impact |
|-----------|-----|--------|
| AC-2 fixture: B = "runnig socks", A = "running shoes" instead of the plan's example | The plan's example contradicted AC-1: a misspelling that is itself indexed counts as exact and is never corrected | Test proves the intended ranking; AC text unchanged in meaning |
| Fail-open also covers a failure of the search with the variant (rerun without it) | Extends AC-5 beyond dictionary failures | Safer; flag set the same way |
| Index settings editor doesn't show typo fields yet | 17-02 scope | Saving the editor keeps stored typo values; docs say so |

## Known Gaps (for 17-02 and later)

- The query tester's Baseline column applies typos when the index has them on: the tester doesn't pass `ApplyTypoTolerance` yet. Compare can't show off vs on until 17-02 adds the switch.
- A host `ISearchQueryFactory` searching other fields still gets corrections from the field-weights list (none if it's empty).
- Deferred to KNOWN-LIMITATIONS: candidates from untokenized fields, stems shown as corrections, cap not best-first, one fixed per-query budget, edit-distance tie-break practically unreachable.

## Next

`/paul:plan` 17-02: typo fields in the Index settings editor; query tester corrections display and ApplyTypoTolerance switch (single and Compare). design-screen at PLAN. `/update-docs` at Phase 17 close.
