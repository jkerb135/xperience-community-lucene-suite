---
phase: 15-stopwords
plan: 02
subsystem: admin-ui
tags: [stopwords, presets, admin, chip-editor, query-tester, lucene]

requires:
  - phase: 15-01
    provides: StopwordSetInfo, StopwordSerializer, StopwordLimits, engine and provider
  - phase: 04-synonyms
    provides: synonym admin pages, terms form component and SynonymEngine.TrimWord match keys
provides:
  - Native stopword listing, create, preset and edit pages under Search tuning (Manage synonyms)
  - 29 language presets copied from Lucene.Net.Analysis.Common default stop sets into an editable set
  - Shared ChipEditor (synonyms and stopwords) with paste splitting
  - Query tester removed-word tags linking to the first enabled set by name
  - AC-2b: unreadable stored words are never silently dropped
affects: [16 index settings]

tech-stack:
  added: []
  patterns:
    - "Presets are cleaned on load (skip # lines and blanks, DistinctBy match key) and validated once per process"
    - "Sets of another index cannot be opened, saved or deleted (ownership compared on the index)"
    - "Paste splitting: stopwords split on spaces, synonyms on comma/newline only"

key-files:
  created:
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordPresets.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Stopwords/StopwordSetEditModel.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Stopwords/StopwordFormComponents.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/StopwordSetListingPage.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/StopwordSetEditPages.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/synonyms/ChipEditor.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/stopwords/StopwordWordsFormComponent.tsx
    - tests/XperienceCommunity.Lucene.Suite.Tests/StopwordPresetTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/StopwordSetEditModelTests.cs
    - tests/XperienceCommunity.Lucene.Suite.Tests/StopwordAdminDatabaseTests.cs
  modified:
    - src/XperienceCommunity.Lucene.Suite/Stopwords/StopwordSerializer.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/UIPages/QueryTesterPage.cs
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/synonyms/SynonymTermsFormComponent.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/synonyms/state.ts
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/ResultParts.tsx
    - src/XperienceCommunity.Lucene.Suite.Admin/Client/src/query-tester/state.ts
    - docs/rules-and-synonyms.md
    - .paul/APPROVAL-CHECKS.md

key-decisions:
  - "Presets ship cleaned on load: # comment lines and blanks skipped, de-duplicated by match key"
  - "Hindi excluded from presets until TrimWord treats combining marks as word characters"
  - "Tester tags link to the first enabled set (by name) that holds the word"

duration: ~1 session worker + review + preset cleanup
completed: 2026-11-16T00:00:00Z
description: "Native stopword admin (listing, create, language preset, edit) with a shared chip editor, 29 language presets and query tester tags that link to their set"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 15 Plan 02: Stopword admin, chip editor and presets Summary

**Marketers manage per-index stopword sets in native admin pages, start from one of 29 language presets, edit words in a chip editor shared with synonyms (with paste splitting), and follow a removed-word tag in the query tester to the set that holds it. Unreadable stored words show an error instead of being dropped.**

## Performance

| Metric | Value |
|--------|-------|
| Duration | Opus worker (worktree) + review + preset cleanup at the user's request |
| Completed | 2026-11-16 |
| Tasks | 3 completed + 1 fix commit |
| Commits | 87c3af6, 0b7e182, f9b034e, e720ac3 (+ 3751768 plan/audit docs) |

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Native listing and create/edit/delete pages | Pass (visual pending) | Admin registration tests (StopwordPages_*, StopwordChanges_*); DB tests incl. Delete_* writing one event-log entry and ASetOfAnotherIndex_CannotBeOpenedSavedOrDeleted; column config, action-bar search and gating in ConfigurePage are APPROVAL-CHECKS #25 |
| AC-2: Chip editor with paste splitting | Pass (visual pending) | 7 new client cases in synonyms/state.test.ts (existing cases untouched); StopwordSetEditModelTests; DOM paste wiring and read-only rendering are #25 |
| AC-2b: Unreadable stored words never silently dropped | Pass (visual pending) | UnreadableStoredWords_* with a SQL-inserted row; error shown on load is #25 |
| AC-3: Language presets | Pass | StopwordPresetTests, Preset_* DB tests; 29 presets after cleanup (see Deviations) |
| AC-4: Query tester tags link to their set | Pass (visual pending) | QueryTesterDatabaseTests.RemovedStopwords_LinkTheFirstEnabledSetByName_*; unlinked words stay plain Tags |
| AC-5: Nothing else regresses | Pass | Search path and schema (v9) untouched; no new packages; synonym editor existing client cases untouched; SiteSearchAccessTests one extra ctor argument |

## Accomplishments

- Native pages: listing (order 350), create, preset create and edit, behind Manage synonyms, with a server-side name check and an index-ownership check on every open, save and delete.
- `ChipEditor.tsx` extracted from the synonym terms editor and reused by the stopword words editor; paste splitting differs per use (spaces for stopwords, comma/newline for synonyms).
- Presets reuse the Lucene.Net.Analysis.Common default stop sets (already transitive), cleaned and validated through the existing serializer.
- Query tester removed-word tags link to the set's edit page.

## Task Commits

| Task | Commit | Type | Description |
|------|--------|------|-------------|
| Task 1: presets + native admin pages | `87c3af6` | feat | StopwordPresets, edit model, form components, listing + edit/preset pages, PublicAPI, tests |
| Task 2: shared chip editor | `0b7e182` | feat | ChipEditor, StopwordWordsFormComponent, synonym editor refactor, state.ts paste splitting + 7 tests |
| Task 3: tester links, docs, check | `f9b034e` | feat | ResultParts/state/compare, QueryTesterPage linking, docs, APPROVAL-CHECKS #25 |
| Fix: 29 presets | `e720ac3` | fix | Clean Lucene lists on load (skip # lines/blanks, DistinctBy match key); docs and check text |
| Plan + audit | `3751768` | docs | 15-02 plan and audit |

## Files Created/Modified

| File | Change | Purpose |
|------|--------|---------|
| `src/.../Stopwords/StopwordPresets.cs` | Created | Language presets cleaned and validated once per process |
| `src/.../Stopwords/StopwordSerializer.cs` | Modified | Small helper addition for the admin pages |
| `src/...Admin/Stopwords/StopwordSetEditModel.cs`, `StopwordFormComponents.cs` | Created | Edit model with name validation and unreadable-words carry; form components and preset options provider |
| `src/...Admin/UIPages/StopwordSetListingPage.cs`, `StopwordSetEditPages.cs` | Created | Native listing, create, preset and edit pages |
| `src/...Admin/UIPages/QueryTesterPage.cs` | Modified | RemovedStopwords carry the first enabled set per word |
| `src/...Admin/Client/src/synonyms/ChipEditor.tsx` | Created | Shared chip editor |
| `src/...Admin/Client/src/synonyms/state.ts`, `SynonymTermsFormComponent.tsx` | Modified | Paste splitting; editor now delegates to ChipEditor |
| `src/...Admin/Client/src/stopwords/StopwordWordsFormComponent.tsx` | Created | Stopword words form component |
| `src/...Admin/Client/src/query-tester/ResultParts.tsx`, `state.ts`, `compare.ts` | Modified | Linked tags |
| `PublicAPI.Unshipped.txt` (Admin) | Modified | New public pages, options provider, model |
| `tests/...` (StopwordPreset, StopwordSetEditModel, StopwordAdminDatabase, AdminRegistration, QueryTesterDatabase, SiteSearchAccess) | Created/Modified | Coverage listed under the ACs |
| `docs/rules-and-synonyms.md` | Modified | Stopword admin, presets, linked tags |
| `.paul/APPROVAL-CHECKS.md` | Modified | Entry #25 |

## Decisions Made

| Decision | Rationale | Impact |
|----------|-----------|--------|
| Clean Lucene lists on load instead of dropping languages | User asked for the most languages; # lines, blanks and duplicates are mechanical | 24 to 29 presets |
| Hindi excluded | `SynonymEngine.TrimWord` trims non-letter vowel signs, so Hindi words would match unrelated query words | Revisit when TrimWord treats combining marks as word characters |
| Thai not shipped | Not available in Lucene.Net.Analysis.Common 4.8.0-beta00017; no package added | None |
| Name validation via Kentico RequiredValidationRule + MaxLengthValidationRule(200) | Same as RuleEditModel; re-checked in ProcessFormData | Consistent errors |

## Deviations from Plan

### Summary

| Type | Count | Impact |
|------|-------|--------|
| Scope additions | 3 | Small, supportive |
| Plan change | 1 | Preset count 24 to 29 |
| Process | 1 | Stale worktree base |

- **Presets:** the worker first shipped 24. Dropped: gl, ga, lv, ckb (# comment lines or blank entries), hu ("ill" / "ill." duplicate), hi (vowel-sign trimming made duplicates). At the user's request e720ac3 cleans lists on load (skip # lines and blanks, DistinctBy match key), giving 29 presets. Hindi stays out (TrimWord); Thai is not available.
- **Scope additions:** public `StopwordPresetOptionsProvider` (IDropDownOptionsProvider) and a separate public `StopwordSetPresetPage` (ModelEditPage<StopwordPresetModel>), both in PublicAPI; `ChipEditor.tsx` new shared component in the synonyms folder; `SiteSearchAccessTests` got one `null!` ctor argument.
- **Linked tags:** an `<a href aria-label title>` chip like RuleChips (npm Tag has no aria-label); unlinked words stay Tag. QueryTesterTemplate and CompareView unchanged.
- **Process:** the worker worktree was again cut from stale `c6d0884`; the worker reset to `98ef1ce` before work; main was fast-forwarded.

### Deferred Items

To KNOWN-LIMITATIONS (recorded by Josh):
- `StopwordPresets.Load` validates once per process.
- `UnreadableWords` rides in a hidden form field.
- `QueryTesterPage.RemovedStopwords` reads all enabled sets per tester search (O(sets x words)).
- ChipEditor paste works through an inputRef DOM listener.
- Hindi excluded until `TrimWord` treats combining marks as word characters.

Audit-deferred: duplicate set names, preset provenance in the event log, bulk enable/disable.

## Verification Results

- Full suite on main after the fix: 968 passed / 1 failed / 6 skipped. The failure is `RulesOverhead_StaysUnderTenMillisecondsAtP95`, pre-existing and passing solo.
- Client: `npm test` 116/116, `tsc` clean, `npm run build` clean. Release build 0 errors (NU1902/NU1903 only).
- No new packages; search path and schema (v9) untouched.
- Falsification by the worker: removing the ownership index compare failed the cross-index test; FromSet dropping UnreadableWords failed 2 tests; synonym paste splitting on spaces failed a client test; removing the Enabled filter and reversing the name order failed the tester link test.
- Falsification by the reviewer: removing the # comment-line filter failed 5 preset tests.

## Skill Audit

| Expected | Invoked | Notes |
|----------|---------|-------|
| /kentico-web-development:content-retrieval | ✓ | Loaded at APPLY start |
| /dotnet:csharp-refactoring | ✓ | Loaded at APPLY start |
| /xbyk-admin-ui:design-screen | ✓ | Loaded at APPLY start, enterprise.md passed to the worker; browser validation deferred to APPROVAL-CHECKS #25 |
| /update-docs | ○ | Pending at phase close, not run yet |

## Next Phase Readiness

**Ready:**
- Phase 15 plans complete. Phase 16 (Index Settings) can plan; the preset and admin patterns are in place.

**Concerns:**
- The explanation text is hidden in read-only mode, so raw unreadable text shows only in the error.
- Two timing tests (RulesOverhead p95, FiveHundredRules median) are flaky under full-suite load (pre-existing).
- APPROVAL-CHECKS #24 and #25 pending; update-docs publish for Phase 15 pending.

**Blockers:** None

---
*Phase: 15-stopwords, Plan: 02*
*Completed: 2026-11-16*
