---
phase: 17-typo-tolerance
plan: 02
subsystem: admin
tags: [typo-tolerance, index-settings, query-tester, admin-ui, react]

requires:
  - phase: 17-typo-tolerance
    provides: 17-01 TypoEngine, installer v11 typo columns, LuceneSuite:Typos defaults, ApplyTypoTolerance + AppliedCorrections + TypoToleranceFailed
  - phase: 16-index-settings
    provides: native Index settings editor, request-scoped draft field weights, StoredIndexSettings validation
provides:
  - Index settings "Typo tolerance" category (Site default / On / Off drop-down with a runtime default label, minimum word length, two-edit minimum length, correction weight)
  - One request-scoped draft per index (UseDraft) carrying draft field weights and a forced typo switch, applied on the cached and the fail-open defaults paths
  - Query tester typo switch, Corrections section, failure warning and per-search preview hint; Compare switch and corrections line per column
affects: [18 Did you mean (tester and editor patterns), 19 popularity boost (next Index settings columns)]

tech-stack:
  added: []
  patterns:
    - "Tri-state stored bool as a drop-down (default/on/off) whose default label is computed from appsettings at runtime"
    - "Editor pair validation mirrors the provider's read-back rule, so nothing saved is silently discarded"
    - "Tester switch: null = saved state, true = forced on through the request scope, false = request flag off"

key-files:
  created: []
  modified:
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsProvider.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/IndexSettings/IndexSettingsEditModel.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/IndexSettingsEditPage.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/QueryTesterPage.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/PublicAPI.Unshipped.txt
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/* (state, compare, ResultParts, QueryTesterTemplate, CompareView + tests)
    - docs/configuration.md, docs/getting-started.md

key-decisions:
  - "Preview is forced on/off per search; the tester never writes settings"
  - "Enabled is a 3-option drop-down (Site default (X) / On / Off), Site default stores NULL"
  - "An absent ApplyTypoTolerance from an old client means the saved state, never forced on"

patterns-established:
  - "One AsyncLocal draft per index for every tester preview override; later previews add fields to it, not new scopes"

duration: ~1 session
started: 2026-12-08T00:00:00Z
completed: 2026-12-08T00:00:00Z
description: "Typo tolerance in the Index settings editor (tri-state drop-down + lengths + weight, pair-validated) and in the query tester (forced on/off preview, corrections, Compare per column)"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 17 Plan 02: Typo tolerance editor and query tester Summary

**Marketers can set typo tolerance per index in Index settings and preview it on or off in the query tester, with the corrections shown, without saving anything.**

## Performance

| Metric | Value |
|--------|-------|
| Tasks | 2 completed (Opus worker in a worktree, reviewed, main fast-forwarded) |
| Files modified | 22 across 2 commits (+1039 / −88) |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Editor shows and saves the typo settings | Pass | IndexSettingsEditDatabaseTests round-trip (On, 5, 9, NULL weight; back to Site default stores four NULLs); default label from appsettings. Visual check is APPROVAL-CHECKS #28 |
| AC-2: Editor validation | Pass | Ranges, two-way pair check against the effective other value, refused save writes nothing. The reset-to-default event-log text omits typo tolerance because the change log lists saved values only — consistent with every other setting; left for confirmation in #28 |
| AC-3: Request-scoped typo override | Pass | UseDraft(index, weights?, typoEnabled?) applied in WithDraft on Get and the GetOrDefaults fallback; nested scopes, other indexes and the cache untouched (TypoSearchTests, IndexSettingsSearchTests) |
| AC-4: Query tester, single mode | Pass | Switch starts at the saved state; Corrections section, failure warning, server-decided preview hint (TypoTolerancePreview); QueryTesterDatabaseTests + client state tests. Visual in #28 |
| AC-5: Query tester, Compare mode | Pass | Per-column switch (Baseline off, Tuned saved), corrections line, works together with draft field weights (compare.test.ts columnArguments) |
| AC-6: Public API and server contract | Pass | Admin PublicAPI.Unshipped.txt only, no Core public API change; absent ApplyTypoTolerance = saved state; Search keeps View permission |

## Accomplishments

- Index settings gained a Typo tolerance category whose validation refuses any pair the provider would later discard (the audit's must-have).
- The tester's draft scope is now one value per index carrying both field weights and the typo switch, so the two previews combine in one column.
- The preview hint is decided by the server for each search, so it disappears as soon as the index is turned on elsewhere.

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: Typo override scope and Index settings editor fields | `e11ab17` | feat | UseDraft scope, editor category, validation, DB and unit tests, configuration docs |
| Task 2: Query tester switch, corrections and Compare per column | `d3f3db9` | feat | ApplyTypoTolerance argument, corrections/preview results, client switch/section/warning/hint, Compare per column, docs, APPROVAL-CHECKS #28 |

## Verification Results

Run at UNIFY on main `d3f3db9`:
- `dotnet test tests/XperienceCommunity.Lucene.Suite.Tests` (DB tests against localhost comm_projects_test): 1161 passed, 0 failed, 6 skipped (was 1124 after 17-01).
- Client: `npm test` 130/130; `npx tsc --noEmit` clean.

**Docs (phase close, /update-docs):** already current — configuration.md, rules-and-synonyms.md, public-api.md (ec8258d, 0ced349) and configuration.md, getting-started.md (e11ab17, d3f3db9); front matter checked; no further doc commit needed. Publishing waits on pushing main.

## Deviations from Plan

| Type | Count | Impact |
|------|-------|--------|
| Auto-fixed | 1 | Test-only |
| Scope additions | 0 | — |
| Deferred | 0 | — |

**1. Test binding for the drop-down** — the DB test binds TypoEnabled through a TextInputComponent because DropDownComponent's constructor needs IHttpContextAccessor. The options provider and the drop-down values are covered by unit tests; the rendered drop-down is in #28.

## Issues Encountered

| Issue | Resolution |
|-------|------------|
| AnalyticsInstallerDatabaseTests.Version9Database_UpgradesToVersion10 failed once in 3 worker runs | Passed on rerun; intermittent, not caused by this plan |
| Known machine-bound timing tests (RulesOverhead p95, FiveHundredRules median) | Pre-existing; pass solo |

## Next Phase Readiness

**Ready:**
- Phase 17 complete: typo tolerance runs in search, is configurable per index, and is testable in the tester.
- Phase 18 can reuse TypoEngine's edit-distance logic and the tester's corrections UI for "Did you mean".

**Concerns:**
- Host checks #24–#28 pending; the host needs a comm_projects backup before its first start on schema v11.
- The Suite's custom search activities are unsupported when a site enables Kentico's Customer data platform (preview); a guard and usage-guide note were agreed for the next plan.

**Blockers:** None

---
*Phase: 17-typo-tolerance, Plan: 02*
*Completed: 2026-12-08*
