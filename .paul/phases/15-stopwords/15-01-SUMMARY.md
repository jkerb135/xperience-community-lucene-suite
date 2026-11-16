---
phase: 15-stopwords
plan: 01
subsystem: search
tags: [stopwords, lucene, module-class, query-tester, installer-v9]

requires:
  - phase: 04-synonyms
    provides: synonym module class, provider, engine and match keys copied for stopwords
  - phase: 13-05
    provides: SuiteChangeLog event-log hook
provides:
  - LuceneSuite.StopwordSet module class (installer v9) with change-log entries naming the words
  - StopwordEngine/StopwordProvider and removal after synonym expansion, fail-open
  - SuiteSearchRequest.ApplyStopwords, SuiteSearchResponse.RemovedStopwords / StopwordsFailed
  - Query tester "Apply stopwords" switch and "Stopwords removed (n)" block (single and Compare)
affects: [15-02 stopword editor and presets, 16 index settings]

tech-stack:
  added: []
  patterns:
    - "Query rewrite order: synonyms (typed text) → stopwords (text and each variant) → Lucene query; rules and analytics keep request.Query"
    - "A rewrite that would leave nothing meaningful (only stopwords or symbols) searches the original text"

key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordSetInfo.cs
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordSerializer.cs
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordEngine.cs
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordProvider.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/StopwordSearchTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite/Search/SuiteSearchService.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SearchExecutor.cs
    - src/XperienceCommunity.Lucene.Suite/Analytics/AnalyticsModuleInstaller.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/QueryTesterTemplate.tsx

key-decisions:
  - "StopwordSet is the union of every enabled, valid set of the index; no per-set identity kept"
  - "StopwordsFailed after a run failure only when a searched text actually changed"
  - "Compare shows the removed-words block only when non-empty; single view always shows it when the switch is on"

duration: ~25min worker + review
completed: 2026-11-16T00:00:00Z
description: "Per-index stopword sets (schema v9) removed from the query and synonym variants after expansion, with full-text fallback, fail-open, and a query tester switch showing removed words"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 15 Plan 01: Stopword engine, storage and query tester Summary

**Per-index stopword sets (schema v9) are removed from the typed text and each synonym variant after expansion. A text left with only stopwords or symbols is searched unchanged, failures fall back to the full text, and the query tester can switch stopwords off and shows the removed words.**

## Performance

| Metric | Value |
|--------|-------|
| Duration | ~19 min Opus worker (worktree) + rebase and review |
| Completed | 2026-11-16 |
| Tasks | 3 completed |
| Files modified | 36 (+1,423 / −29) |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Stopword sets stored per index (installer v9) | Pass | Installer upgrade v8→v9 test (v8 objects untouched); v10 database left alone; change-log entries per create/update/delete with words, clipped at 1,000 |
| AC-2: Removed after synonyms | Pass | Synonym fires on "buy the matrix", query built from "matrix" + "matrix film", RemovedStopwords ["buy","the"]; case/punctuation-insensitive, query order, de-duplicated; disabled/other-index/invalid sets ignored, change reloads |
| AC-3: Original text kept where it matters | Pass | "the buy", "the - buy", "the & ?" searched unchanged; rules see the typed text (test); stopword in a synonym replacement removed but not listed; stopword-only variant searched unchanged; duplicate variant dropped with its substitution. Analytics/activities: code inspection only (`SearchCaptureService.Capture` reads `request.Query`). "the & ?" same-hits assertion compares two empty result sets |
| AC-4: Fail-open, switchable, fast | Pass | Provider throw → full text + StopwordsFailed; throw on stripped run → re-run with full text; switch off / blank query never loads stopwords; RulesOverhead p95 passes in the full suite (stopword arm uses an empty set) |
| AC-5: Query tester shows the effect | Pass (visual pending) | DB test: stored set removed when on, full text when off; Compare defaults Baseline off / Tuned on; visual check is APPROVAL-CHECKS #24 |

## Accomplishments

- Stopword storage copies the synonym pattern: module class, serializer with errors by JSON path, cached provider with a `lucenesuite.stopwordset|all` dependency, event-log audit trail.
- The search pipeline removes stopwords without touching `ISearchQueryFactory` (public): only the Lucene text query uses the stripped text; rules, pins, hides, analytics and activities keep the typed text.
- The punctuation-only fallback from the audit is in the engine and covered by engine and end-to-end tests.

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: storage, engine, provider (installer v9) | `42261ce` | feat | StopwordSetInfo, serializer, engine, provider, options, installer v9, change log, PublicAPI |
| Task 2: removal after synonyms, fail-open | `37a601b` | feat | SuiteSearchService/SearchExecutor, request/response members, docs, StopwordSearchTests |
| Task 3: query tester switch and removed words | `60cab9f` | feat | QueryTesterPage, template, CompareView, StopwordTags, APPROVAL-CHECKS #24 |

## Files Created/Modified

| File | Change | Purpose |
|------|--------|---------|
| `src/.../Stopwords/StopwordSetInfo.cs` | Created | Module class `LuceneSuite.StopwordSet` |
| `src/.../Stopwords/StopwordSerializer.cs` | Created | Words JSON validation (1,000 words, 50 chars, one word each, no duplicates) |
| `src/.../Stopwords/StopwordEngine.cs` | Created | Match-key set and pure removal with full-text fallback |
| `src/.../Stopwords/StopwordProvider.cs` | Created | Cached per-index set, invalid rows logged and throttled |
| `src/.../Search/SuiteSearchService.cs` | Modified | Removal after synonyms, variant de-dup, fail-open |
| `src/.../Search/SearchExecutor.cs` | Modified | Optional search text for the Lucene query only |
| `src/.../Analytics/AnalyticsModuleInstaller.cs` | Modified | Version 9: class + IndexName index |
| `src/.../SuiteChangeLog.cs` | Modified | STOPWORD_SET hook with words |
| `src/.../Search/SuiteSearchOptions*.cs` | Modified | `Stopwords:CacheMinutes` with range validation |
| `src/.../Synonyms/SynonymEngine.cs` | Modified | `TrimWord` private → internal |
| `src/...Admin/UIPages/QueryTesterPage.cs` | Modified | ApplyStopwords argument, RemovedStopwords/StopwordsFailed in the result |
| `src/...Admin/Client/src/query-tester/*` | Modified | Switch, removed-words tags, Compare defaults |
| `tests/...` (Stopword*, Installer, ChangeLog, QueryTester, Options) | Created/Modified | Coverage listed under the ACs |
| `docs/rules-and-synonyms.md`, `configuration.md`, `public-api.md` | Modified | Stopwords section, option, API members |

## Decisions Made

| Decision | Rationale | Impact |
|----------|-----------|--------|
| Union of all valid sets per index | No consumer needs per-set identity yet | 15-02 editor links tags to the index's listing, not a specific set |
| StopwordsFailed after a run failure only when a text changed | A failed run with nothing removed is not a stopword failure | Fewer false failure bars in the tester |
| Fail-open warning now names stopwords | One catch path covers rules, synonyms and stopwords | Log text changed |

## Deviations from Plan

### Summary

| Type | Count | Impact |
|------|-------|--------|
| Scope additions | 4 | Small, supportive |
| Ordering | 1 | None |
| Process | 1 | Rebase needed |

- **Ordering:** `SuiteStopwordsOptions` / `SuiteSearchOptions.Stopwords` PublicAPI lines added in Task 1 (the build fails without them).
- **Scope additions:**
  - `SynonymEngine.TrimWord` became internal, so removed words trim the same way as synonym terms.
  - `ResultParts.tsx` gained a shared `StopwordTags` component.
  - 3 `AnalyticsOptionsTests` cover `Stopwords:CacheMinutes`; the plan's test filter matched no class.
  - The "Testing in the admin" docs mention the switch.
- **Process:** the worker's worktree was cut from `c6d0884`, before the "Lucene Insights" rename. It was rebased onto `812b46e`, with conflicts in the fail-open warning line and the APPROVAL-CHECKS table resolved. The suite was re-run on the rebased branch: 920 passed / 6 skipped. Then fast-forwarded to main.

### Deferred Items

- No total word cap per index (audit deferred 1) → KNOWN-LIMITATIONS.
- Insights don't attribute no-results to stopwords (audit deferred 2) → KNOWN-LIMITATIONS.
- RulesOverhead stopword arm uses an empty set; test flaky near 10 ms → KNOWN-LIMITATIONS.
- `QueryTesterPage.Search` copies the stopword fields into the result (two assignments) with no test, because the page needs a concrete `LuceneIndex`.

## Verification Results

- `env -u ASPNETCORE_ENVIRONMENT dotnet test` (rebased main, DB string set): **920 passed / 0 failed / 6 skipped** (baseline 871/6; skips are opt-in volume/seed tests).
- `dotnet build` Debug and Release: 0 errors; only the known NU1902/NU1903 Pkcs warnings.
- Client: `npm test` 108/108, `tsc --noEmit` clean, `npm run build` clean.
- Falsification by the worker: removing the punctuation fallback, passing no search text and dropping the ApplyStopwords guard each made the targeted tests fail.
- `Switch` and `Tag` confirmed exported in `@kentico/xperience-admin-components` `dist/entry.d.ts`.

## Skill Audit

| Expected | Invoked | Notes |
|----------|---------|-------|
| /kentico-web-development:content-retrieval | ✓ | Loaded before APPLY; guidance passed to the worker (ObjectQuery/Info provider, not IContentRetriever) |
| /dotnet:csharp-refactoring | ✓ | Loaded before APPLY; public ISearchQueryFactory unchanged, PublicAPI complete |
| Admin UI design validation | ✓ partial | Exports and tokens checked; browser check at ~790/1440 px deferred to APPROVAL-CHECKS #24 |
| /update-docs | ○ | Phase-level: docs/ already updated in the task commits; the Pages publish runs at Phase 15 close (after 15-02) |

## Next Phase Readiness

**Ready:**
- 15-02 (stopword listing/editor + language presets) can build on `StopwordSetInfo`, `StopwordSerializer` and `StopwordLimits`; the query tester tags can link to the listing.

**Concerns:**
- APPROVAL-CHECKS #24 (host and visual) is pending.

**Blockers:** None

---
*Phase: 15-stopwords, Plan: 01*
*Completed: 2026-11-16*
