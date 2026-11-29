---
phase: 16-index-settings
plan: 02
subsystem: admin-ui
tags: [index-settings, editor, permission, field-weights, query-tester-draft, handoff]

requires:
  - phase: 16-01
    provides: IndexSettingsInfo, IndexSettingsSerializer, IndexSettingsLimits, cached IndexSettingsProvider
provides:
  - Index settings edit page per index behind a new Manage index settings permission
  - Field weights form component (client) with field catalog of the index and "not a field of this index" flags
  - Index field catalog (IndexFieldCatalog) and draft field-weights override for one query (AsyncLocal)
  - Query tester Compare column that runs the unsaved draft weights against the saved ones
  - "Try in query tester" handoff from the editor
affects: [17 typo tolerance, 19 popularity boost (add columns to the editor)]

tech-stack:
  added: []
  patterns:
    - "Draft weights are applied through an AsyncLocal override outside the settings cache, so a draft never reaches cache.Load"
    - "Field errors from the server are returned as ServerFailedValidationRule messages in ProcessFormData"
    - "Edit validation reuses the serializer's per-setting checks and ParseFieldWeights directly"

key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite.Admin/IndexSettings/FieldWeightsFormComponent.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/IndexSettings/IndexSettingsEditModel.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/IndexSettingsEditPage.cs
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexFieldCatalog.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/index-settings/FieldWeightsFormComponent.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/index-settings/weights.ts
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/index-settings/weights.test.ts
    - tests/XperienceCommunity.Lucene.Suite.Tests/IndexSettingsEditDatabaseTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/IndexSettingsEditModelTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite.Admin/SiteSearchPermissions.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/QueryTesterPage.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/SiteSearchApplication.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/PublicAPI.Unshipped.txt
    - src/XperienceCommunity.Lucene.Suite/IndexSettings/IndexSettingsProvider.cs
    - src/XperienceCommunity.Lucene.Suite/Search/DefaultSearchQueryFactory.cs
    - src/XperienceCommunity.Lucene.Suite/LuceneSuiteServiceCollectionExtensions.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/CompareView.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/QueryTesterTemplate.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/compare.ts
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/reports/handoff.ts
    - docs/configuration.md
    - docs/getting-started.md
    - .paul/APPROVAL-CHECKS.md

duration: ~1 Opus worker (worktree) + review
completed: 2026-11-29T00:00:00Z
description: "Native per-index settings editor behind Manage index settings, field names checked against the index, and a query tester column comparing unsaved draft field weights with the saved ones"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 16 Plan 02: Index settings editor and draft comparison Summary

**Marketers can now edit each index's field weights and tuning settings in a native admin page behind a new Manage index settings permission. Field names are checked against the index. The query tester can run the unsaved draft weights beside the saved ones before anything is saved.**

## Performance

| Metric | Value |
|--------|-------|
| Duration | Opus worker (worktree) + review/test-fix |
| Completed | 2026-11-29 |
| Tasks | 2 completed + 1 test-fix commit |
| Commits | 4a280f3 (15 files, +1,770/-11), 9ace0d0 (13 files, +610/-28), a00068f (2 files, +47/-32) |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1..AC-8 | Pass (in tests) | Covered by IndexSettingsEditModelTests, IndexSettingsEditDatabaseTests, IndexSettingsSearchTests, weights.test.ts, compare.test.ts, handoff.test.ts, AdminRegistrationTests |
| Host-only parts | Unverified | Kentico refusing the Save command for a View-only user and Roles display; number inputs posting null when emptied; ServerFailedValidationRule messages under fields; focus after Add; layout at two widths; event-log "with the user"; web-farm invalidation (carried from 16-01). All in APPROVAL-CHECKS #26 |

## Accomplishments

- Native edit page per index with a Manage index settings permission (View-only users read, cannot save).
- Field weights editor: field list from the index, weight inputs, client flag "not a field of this index", server check on save.
- Save validation uses the same per-setting ranges as the settings provider; errors appear under their fields.
- Query tester gets a draft column (saved vs unsaved weights), with the draft applied through an AsyncLocal override outside the settings cache.
- "Try in query tester" hands the editor's current weights to the tester.

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: permission, field catalog, edit page, draft override, tester draft arg | `4a280f3` | feat | Admin model/page/permission, IndexFieldCatalog, provider draft override, QueryTesterPage draft argument, DB and model tests |
| Task 2: field weights component, handoff, tester draft column, docs | `9ace0d0` | feat | React component + weights.ts, handoff, Compare draft column, docs, APPROVAL-CHECKS #26 |
| Test fixes | `a00068f` | test | Localization service in DB tests, value comparison helper SettingsAssert.Same, event-log test on its own index; no product change |

## Decisions Made

| Decision | Rationale | Impact |
|----------|-----------|--------|
| Draft weights via AsyncLocal outside cache | A draft must never be cached or seen by other requests | Falsified: static instead failed tests |
| Edit validation calls serializer per-setting checks + ParseFieldWeights directly | Info construction needs Kentico | Same ranges as stored-value validation |

## Deviations from Plan

| Type | Detail |
|------|--------|
| Page order | 450 (400 is taken by Blocked suggestions) |
| Visibility | UseDraftFieldWeights is internal static |
| Validation | Edit validation calls the serializer's per-setting checks and ParseFieldWeights directly |
| Client | No ReadOnly client property: the component reads Kentico's editMode |
| Page/component | Page fills the component's internal AvailableFields/TesterPath in GetFormItems |
| Core | Added internal DefaultSearchQueryFactory.ReadsIndexSettings so an appsettings-only DefaultSearchQueryFactory counts as a host factory for drafts |
| Public API | Added public QueryTesterClientProperties.IndexSettingsPath (51 Admin PublicAPI.Unshipped symbols) |
| Errors | Field errors via ServerFailedValidationRule in ProcessFormData |
| Compare | Both Compare columns got top-of-column alerts and keep their last good results |
| Client input | Weight input uses type="number" |
| Tests | Removed the pure test Errors_GoUnderTheirFields (covered by the DB test) |
| Audit | Run: conditionally acceptable, 3 must-have + 6 strongly recommended applied, 4 deferred |
| Process | Worker worktree cut from stale c6d0884, reset to 4b7b5a3. First worker run reported SQL Server stopped (no rights to start it). The reviewer found it running and ran the suite: all 8 new DB tests failed on test bugs (missing ILocalizationService, record reference equality, event-log entries from earlier tests via Kentico's background queue). Fixed in a00068f |

### Deferred Items

To KNOWN-LIMITATIONS (recorded by the reviewer):
- Concurrency check-then-write window (last writer wins).
- Browser JSON.parse reorders integer-like field names.
- Field list offers every indexed field, including internal ones.
- Field catalog is read on every request, uncached.
- Orphan settings row after an index is deleted.
- Same-tab navigation drops unsaved edits.
- Draft compares field weights only.

Other:
- Stale saved field with a readable index: the client flags "not a field of this index" but the server accepts an unchanged list.
- Open decision for Josh: "Try in query tester" navigates in the same tab and loses unsaved editor changes (APPROVAL-CHECKS #26).

## Verification Results

- Reviewer run on a00068f: full suite 1072 passed / 2 failed / 6 skipped (1080). Failures were timing tests RulesOverhead_StaysUnderTenMillisecondsAtP95 and RuleEngineTests.FiveHundredRules_EvaluateUnderOneMillisecondMedian; both passed on solo rerun (RulesOverhead failed once, then passed). No rules code touched.
- Worker full run 1073 / 1 / 6. IndexSettings filter 103 / 0 twice.
- Client npm test 127 / 0 (baseline 116), tsc clean, build OK.
- Debug and Release: 0 errors, no RS0016/RS0017, 51 Admin PublicAPI.Unshipped symbols.
- Falsification (all failed as expected): field-name check removed; AsyncLocal changed to static; client weight >= 0 check; handoff payload check dropped; concurrency check skipped; draft inside cache.Load; duplicate-key catch removed.

## Review Findings

- Test bugs found and fixed in a00068f (no product change).
- Deferred limitations listed above. No code-review or security-review blockers carried to the UAT beyond host-only checks in #26.

## Skill Audit

| Expected | Invoked | Notes |
|----------|---------|-------|
| Admin UI design validation | see plan | Native edit page plus component; host checks in #26 |
| /update-docs | ○ | Pending publish for Phases 15 and 16 |

## Next Phase Readiness

**Ready:** Phase 16 plans complete. Phase 17 (Typo Tolerance) adds its settings as columns and editor fields.

**Concerns:**
- Host checks #24, #25, #26 pending; P14-08 Pkcs decision before v0.3.0.

**Blockers:** None

---
*Phase: 16-index-settings, Plan: 02*
*Completed: 2026-11-29*

## Docs

Docs updated in the task commits (no separate docs commit needed): `docs/configuration.md` (editing per-index settings, draft comparison), `docs/getting-started.md` (Index settings page, query tester draft, Manage index settings permission). 16-01 updated configuration, getting-started, public-api and suggestions. /update-docs check at phase close: front matter on every page, links and names verified against source. Pages redeploy once main is pushed.
