---
phase: 16-index-settings
plan: 01
subsystem: search
tags: [index-settings, effective-settings, module-class, installer-v10, fail-open]

requires:
  - phase: 15-stopwords
    provides: module class, serializer, cached provider and change-log patterns copied for index settings
  - phase: 13-05
    provides: SuiteChangeLog event-log hook
provides:
  - LuceneSuite.IndexSettings module class (installer v10), one row per index, nullable typed columns
  - IndexSettingsProvider: cached effective settings (valid saved value ?? appsettings, per setting), fail-open
  - Search, query factory, suggestions, search box, insights and item lookup read effective settings
affects: [16-02 index settings editor, 17 typo tolerance, 19 click boost]

tech-stack:
  added: []
  patterns:
    - "Effective setting = valid saved column ?? appsettings default, merged per column; invalid columns fall back alone and are logged once by name"
    - "Saved field weights replace the appsettings SearchFields list for that index (no per-field merge)"
    - "Settings read once per created query; provider failure falls back to appsettings with one warning"

key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/EffectiveIndexSettings.cs
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsInfo.cs
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsLimits.cs
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsProvider.cs
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsSerializer.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/IndexSettingsProviderDatabaseTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/IndexSettingsSerializerTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/IndexSettingsSearchTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite/Analytics/AnalyticsModuleInstaller.cs
    - src/XperienceCommunity.Lucene.Suite/SuiteChangeLog.cs
    - src/XperienceCommunity.Lucene.Suite/Search/DefaultSearchQueryFactory.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SearchExecutor.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SuiteSearchService.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SuiteItemLookup.cs
    - src/XperienceCommunity.Lucene.Suite/Suggestions/SuggestionSource.cs
    - src/XperienceCommunity.Lucene.Suite/Reports/Insights/SearchInsightService.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/QueryTesterPage.cs

key-decisions:
  - "Saved field weights replace the appsettings list in saved order; blank FieldWeights counts as unset"
  - "Provider throw falls back to appsettings defaults with one warning (search and suggestions)"
  - "Query tester resolves the provider from IServiceProvider (public ctor cannot take an internal type)"

duration: ~1 Opus worker (worktree) + review
completed: 2026-11-27T00:00:00Z
description: "Per-index settings row (schema v10) with cached effective settings (saved value ?? appsettings) read by search, suggestions, search box, insights and query tester key fields, fail-open"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 16 Plan 01: Index settings storage and effective settings Summary

**One settings row per index (schema v10) holds field weights and tuning knobs. A cached provider merges saved values over appsettings per setting, and search, suggestions, the search box, insights and the query tester now read the effective values. A provider failure falls back to appsettings.**

## Performance

| Metric | Value |
|--------|-------|
| Duration | Opus worker (worktree) + review |
| Completed | 2026-11-27 |
| Tasks | 2 completed |
| Files modified | 42 (+1,788 / -60) across the two commits |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Settings stored per index (installer v10) | Pass | Version9Database_UpgradesToVersion10_CreatingIndexSettings_LeavingVersion9ObjectsUntouched; IndexSettings_RejectsASecondRowForTheSameIndex; all 7 setting columns is_nullable=1; NULL round-trips (Row_RoundTripsEveryColumn_AndNullStaysNull); NewerInstalledVersion guard; ChangeLog EveryChange_WritesOneEntry_ExceptUnderLogEventsOff |
| AC-2: Effective settings per index | Pass (web farm unverified) | IndexWithoutARow_GetsExactlyTheAppsettingsValues; PartialRow_MergesPerColumn; InvalidColumns_FallBackAlone_AndAreLoggedOnceByName; SavedFieldWeights_ReplaceTheAppsettingsList_InSavedOrder; UpdateAndDelete_AreSeenOnTheNextRead. Web-farm invalidation relies on Kentico's `lucenesuite.indexsettings\|all` dependency: host-only, unverified |
| AC-3: Search reads effective settings | Pass | IndexSettingsSearchTests: ranking flips, appsettings-only term stops matching, variant boosts [1, 0.25] capped at 1, boost ratio ~10 to ~100, facets 3 to 2; index with saved weights and no SearchFields is searchable; neither set gives an error naming both; host ISearchQueryFactory kept |
| AC-4: Other consumers read them | Pass (tester partial) | Suggestions max 3 / min 4 with explicit maxResults winning; search box min-length="4"; insights max expansions 2 to 1; ItemLookupTitleField_IsTheFirstEffectiveField. QueryTesterPage key fields: code inspection only (page needs a concrete LuceneIndex; same gap as 15-01) |
| AC-5: Fail-open | Pass (budget test flaky) | Provider throw gives defaults for search and suggestions with one warning. RulesOverhead p95 is flaky: fails about half of solo runs on the unchanged base on this machine (worker A/B: base median ~11.8 ms, branch ~10.9 ms); the review full run failed it once (other 1033 passed) |

## Accomplishments

- Index settings storage copies the stopword pattern: module class, serializer with errors by path, cached provider with a `lucenesuite.indexsettings|all` dependency, event-log audit trail.
- Every consumer reads one effective-settings object per created query; saved values win per setting, invalid ones fall back alone and are logged once by name.
- Docs updated in the task commit: configuration.md, public-api.md, suggestions.md, and a stale error text in getting-started.md.

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: storage, validation, cached provider (installer v10) | `6428a7b` | feat | IndexSettings module class, serializer, limits, provider, installer v10, change log, options validator, PublicAPI, tests |
| Task 2: consumers read effective settings, fail-open, docs | `c20c3d1` | feat | Search, query factory, item lookup, suggestions, search box, insights, QueryTesterPage, docs, IndexSettingsSearchTests |

## Files Created/Modified

| File | Change | Purpose |
|------|--------|---------|
| `src/.../IndexSettings/*` (5 files) | Created | Module class, limits, serializer, provider, effective-settings type |
| `src/.../Analytics/AnalyticsModuleInstaller.cs` | Modified | Version 10: class and unique index per index name |
| `src/.../SuiteChangeLog.cs` | Modified | INDEX_SETTINGS hook, field weights clipped |
| `src/.../Search/*` | Modified | Query factory, executor, service, item lookup read effective settings |
| `src/.../Suggestions/*`, `Reports/Insights/SearchInsightService.cs` | Modified | Effective suggestion and insight settings |
| `src/...Admin/UIPages/QueryTesterPage.cs` | Modified | Key fields from effective settings |
| `docs/configuration.md`, `getting-started.md`, `public-api.md`, `suggestions.md` | Modified | Index settings, API members, stale error text |
| `tests/...` (IndexSettings*, Installer, ChangeLog, Options, Suggestion, Insight, Widgets, others) | Created/Modified | Coverage listed under the ACs |

## Decisions Made

| Decision | Rationale | Impact |
|----------|-----------|--------|
| Saved field weights replace the appsettings list | No per-field merge keeps the editor model simple | 16-02 editor saves a complete list |
| Blank FieldWeights treated as unset | An empty list would make the index unsearchable | Clearing the editor reverts to appsettings |
| Provider failure uses appsettings defaults | Search must stay up through a DB outage | One warning, throttled |

## Deviations from Plan

### Summary

| Type | Count | Impact |
|------|-------|--------|
| Scope additions | 3 | Small, supportive |
| Signature changes | 3 | No public break |
| Process | 1 | Reset needed |

- **QueryTesterPage** resolves the provider from IServiceProvider (the public ctor cannot take an internal type); the unused public IOptions parameter was removed (Admin PublicAPI updated).
- **SuiteSearchService:** its IOptions parameter was replaced by IndexSettingsProvider. Tests switched to a FixedIndexSettings helper; no existing assertion changed.
- **DefaultSearchQueryFactory:** primary ctor became explicit ctors; public signature unchanged.
- `GetOrDefaults(indexName)` uses the provider's own options and logger.
- Tests were placed in existing classes to reuse seeds; installer tests updated for v10.
- Extra docs: getting-started.md (stale error text) and suggestions.md.
- **Audit:** none. The user skipped the optional enterprise audit for this plan.
- **Process:** the worker worktree was again cut from stale `c6d0884` and reset to `6bbbf39`; main was fast-forwarded to `c20c3d1`.

### Deferred Items

- Settings are read once per created query (1 + variants per search) -> KNOWN-LIMITATIONS.
- Field names are checked for shape only until the 16-02 editor -> KNOWN-LIMITATIONS.
- No negative caching during a DB outage -> KNOWN-LIMITATIONS.
- One failure throttle is shared by all indexes -> KNOWN-LIMITATIONS.
- Appsettings defaults are fixed at startup -> KNOWN-LIMITATIONS.
- RulesOverhead budget test is unreliable on this machine -> KNOWN-LIMITATIONS.
- QueryTesterPage key fields untested (needs a concrete LuceneIndex).

## Verification Results

- Baseline 969 passed / 0 failed / 6 skipped.
- Task 1 filter 134/0/0; Task 2 filter 238/0/2.
- Full runs 1034/0/6 and 1033/1/6 (RulesOverhead); review run 1033/1/6 (RulesOverhead).
- Debug and Release builds: 0 errors (NU1902/NU1903 only); no RS0016/RS0017. No client changes.
- Falsification: merge instead of replace gave 2 failing tests; fail-open catch disabled gave 2; appsettings synonym weight in SearchExecutor gave 1; Pick accepting invalid values gave 2.

## Review Findings

- Concern: the missing-fields error points at an admin screen that arrives in 16-02.
- Concern: field weights are logged as raw text in the change log (clipped).
- No code-review or security-review blockers.

## Skill Audit

| Expected | Invoked | Notes |
|----------|---------|-------|
| /kentico-web-development:content-retrieval | ✓ | Loaded earlier in the session before APPLY |
| /dotnet:csharp-refactoring | ✓ | Loaded earlier in the session before APPLY |
| Admin UI design validation | n/a | No admin UI in this plan |
| /update-docs | ○ | At Phase 16 close |

## Next Phase Readiness

**Ready:**
- 16-02 (Index settings editor behind a new Manage index settings permission, field names checked against the index, query tester draft-vs-saved comparison) builds on IndexSettingsInfo, IndexSettingsSerializer and IndexSettingsLimits.

**Concerns:**
- Host checks pending: web-farm invalidation via `lucenesuite.indexsettings|all`, and QueryTesterPage key fields.
- Missing-fields error text refers to an editor that does not exist until 16-02.

**Blockers:** None

---
*Phase: 16-index-settings, Plan: 01*
*Completed: 2026-11-27*
