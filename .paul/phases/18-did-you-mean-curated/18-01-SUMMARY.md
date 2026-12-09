---
phase: 18-did-you-mean-curated
plan: 01
subsystem: search, suggestions, admin, widgets
tags: [did-you-mean, lucene, typo, suggestions, query-tester, page-builder]
requires:
  - phase: 17-typo-tolerance
    provides: TypoEngine.Correct and Distance, per-index typo lengths
  - phase: 09-suggestions
    provides: suggestion candidates, blocklist, suggest endpoint opt-in and rate limit
  - phase: 16-index-settings
    provides: per-index settings column pattern and editor
provides:
  - Did you mean on SuiteSearchResponse, ISuiteSuggestions.DidYouMeanAsync and GET {suggest}/did-you-mean
  - Per-index "Did you mean below" threshold (installer v12) and appsettings default
  - Results widget link and query tester line (single and Compare)
affects: [18-02 Did you mean refinements, 18-03 curated suggestions, extensibility shell (sync search service)]
key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite/Suggestions/DidYouMeanEngine.cs
    - src/XperienceCommunity.Lucene.Suite/Suggestions/SuiteDidYouMean.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/DidYouMeanEngineTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/DidYouMeanSearchTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite/Search/SearchExecutor.cs
    - src/XperienceCommunity.Lucene.Suite/Suggestions/SuggestionSource.cs
    - src/XperienceCommunity.Lucene.Suite/Analytics/AnalyticsModuleInstaller.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/IndexSettings/IndexSettingsEditModel.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/ResultParts.tsx
    - src/XperienceCommunity.Lucene.Suite.Widgets/Views/Shared/Components/LuceneSuiteResults/Default.cshtml
    - src/XperienceCommunity.Lucene.Suite.Widgets/Suggestions/SuiteSuggestEndpoints.cs
key-decisions:
  - "Link only, never auto-search; popular past searches first, then index words; trigger below N hits per index (default 1, 0 = off)"
  - "Index words only from fields whose analyzer keeps words as typed (probe, cached per analyzer)"
  - "Corrections run on the stopword-stripped search text and are applied to the visitor's typed text"
patterns-established:
  - "Admin custom text always sets its own color (the admin paints unstyled text red)"
  - "Golden markup comparisons normalize line endings (.gitattributes eol=lf)"
duration: ~5h (including two rebases over concurrent work)
completed: 2026-12-08
description: "Did you mean: one spelling suggestion for low-result searches, from popular past searches then index words, shown as a link by the results widget and in the query tester, with a per-index threshold"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 18 Plan 01: Did you mean Summary

**Searches with fewer results than an index's "Did you mean below" value (default 1) now get one suggestion. It comes from a close, popular past search first, then from the index's own words, and keeps the visitor's wording. The results widget shows it as a link, the query tester shows it with its source, and custom UIs read it from the response, `ISuiteSuggestions.DidYouMeanAsync` or the did-you-mean endpoint.**

## Performance

| Metric | Value |
|--------|-------|
| Completed | 2026-12-08 |
| Tasks | 4 of 4 (3 auto by the paul-apply worker; checkpoint in the main session) |
| Files | 78 files in src/ and tests/, +1738 / −117 |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Popular past searches first | Pass | `DidYouMeanEngineTests` cover the word-by-word rule, edit limits, ties, equal key and blocks. On the host, "bleachd" gives "bleached" from popular searches. |
| AC-2: Fallback to index words | Pass | The stemming test proves no stem is shown ("happi"). Stopwords, punctuation and spacing are kept. On the host, "espreso" gives "espresso" from index terms. |
| AC-3: Trigger, blocklist, fail-open | Pass | Tested: threshold 0 and 5, typo-lifted hits, failure (throttled warning), canceled request (no flag) |
| AC-4: Settings and editor | Pass | Installer v12 is tested and ran on the host (11 to 12). The "Did you mean below" field has Order 23 and the 0–1000 check. |
| AC-5: Public API and endpoint | Pass | PublicAPI.Unshipped is updated. The endpoint shares the opt-in, input limit, rate limit and caching. |
| AC-6: Results widget link | Pass | The link carries q only and is encoded. Without a suggestion the markup is byte-identical (golden). |
| AC-7: Query tester | Pass | Single mode and Compare both show the line. Two host findings were fixed (see Deviations). |
| AC-8: Built, tested, documented | Pass | 0 warnings; .NET 1229 passed / 6 opt-in skipped; admin client 131 passed with tsc clean; widget JS 45 passed. Docs have the scenario table and 6 screenshots. |

## Task Commits

| Task | Commit | Description |
|------|--------|-------------|
| 1 Core | `7d3c32e` | Engine, threshold setting, search path, public API |
| 2 Admin | `d5651dc` | Index settings field, query tester line |
| 3 Widgets | `18ce6bb` | Results link, did-you-mean route |
| Review fix | `316445c` | Never correct words removed as stopwords |
| Rebase fix | `9dd2c9a` | Golden comparison independent of line endings |
| Rename follow-up | `938a9c9` | Warning message says Lucene Suite |
| Host fix | `e2cea66` | Query tester line text color and focus after clicking |
| 4 Docs | `4e55009` (swept into your docs restructure commit) + `b551b30` (screenshots) | suggestions, widgets, configuration, samples, public-api, getting-started (schema 12), rules-and-synonyms |

## Decisions Made

| Decision | Rationale | Impact |
|----------|-----------|--------|
| Index-word suggestions only from analyzer-literal fields (cached probe per analyzer instance) | Stems must never reach visitors (audit must-have) | Indexes with a stemming analyzer get popular-search suggestions only |
| Correct the stopword-stripped search text, then apply the corrections to the typed text | A word the search never used must not be "corrected" (review finding: "sale" → "sole") | `SuggestionSource` takes `StopwordProvider` |
| One endpoint `MapGet(path + "/{mode?}")` | Host conventions on the returned builder cover both routes | Any other segment returns 404 |
| Query tester suggestion is a button styled as a link | It runs a search and does not navigate | Focus moves to the query box after running |
| `DidYouMeanAsync` lets database and stopword failures propagate | Consistent with `SuggestAsync`; search itself stays fail-open | The endpoint answers 500 when the database fails, as suggest does |

## Deviations from Plan

| Type | Count | Impact |
|------|-------|--------|
| Auto-fixed | 4 | Essential fixes: the stopword correction, golden line endings, admin text color, focus loss |
| Scope additions | 1 | The docs agent also touched `samples.md` and `rules-and-synonyms.md`, the single homes for response fields and query tester parts |
| Deferred | 0 new | Result check, acceptance measurement, and word splits and joins were already moved to 18-02 |

- **Process:** main moved twice during APPLY (77b7c7c, then the user's open-source setup, docs redesign and Lucene Suite rename). At the user's request those were committed as `e40420e`, `9edb66c`, `abcee06`, `1de91cd` and `923eede`, and 18-01 was rebased onto them.
- **Docs commit:** `4e55009` ("docs: move developer material off the Marketers pages") came from a concurrent process and includes the Did you mean pages.

## Host Record

- Backup `comm_projects-pre-18-01-2026-12-08.bak` (COPY_ONLY) was taken before the first start. The installer then upgraded comm_projects from 11 to 12.
- No settings were changed.
- Latency: the first zero-result search after start took 33 ms (cold candidate cache), then about 5 ms. The first index-word suggestion took 32 ms, then about 6 ms. That is under the 50 ms bar, so there is no latency limitation entry.

## Issues Encountered

| Issue | Resolution |
|-------|------------|
| Database tests fail the first run after switching between schema v11 and v12 code (main without 18-01 does it too) | The shared comm_projects_test keeps the last run's schema version. Follow-up: reset the test database schema at test start. |
| `RulesOverhead` p95 flaky on this machine (10–12 ms on main too) | Pre-existing; passes when run alone |

## Next Phase Readiness

**Ready:** 18-02 (Did you mean refinements: result check, acceptance measurement, word splits and joins) builds on `DidYouMeanEngine` and the response fields.

**Concerns:**
- Index-word corrections come out lowercase ("Espreso!" becomes "espresso!").
- KNOWN-LIMITATIONS has 3 new entries: stemming analyzers, the sync candidate load on a cold cache, and the link CSS shipping in the suggest stylesheet.

**Blockers:** None.

*Phase: 18-did-you-mean-curated, Plan: 01 · Completed: 2026-12-08*
