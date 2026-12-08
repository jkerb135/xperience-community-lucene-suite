# Enterprise Plan Audit Report

**Plan:** .paul/phases/17-typo-tolerance/17-02-PLAN.md
**Audited:** 2026-12-08
**Verdict:** Conditionally acceptable. It is ready for APPLY now that the upgrades below are applied.

---

## 1. Executive Verdict

The design is sound. Two things in the plan as written would have shipped production defects:

1. **The editor could save a typo pair that the server then discards.** `IndexSettingsProvider.MergeTypos` drops a saved minimum word length that is above the effective two-edit length. The effective two-edit length is the saved value, or the default when that is empty. The plan checked the pair only when a two-edit length was submitted. So a marketer could save minimum 10 with the two-edit field empty (default 8): the save succeeds, the effective minimum stays at 4, and the only trace is a throttled warning in the log. The marketer would see a setting stored that never applies.
2. **The "Site default" option had no defined form value.** The plan used `""` as a drop-down value. Kentico's `value;text` options parsing has not been shown to accept an empty value, and a Placeholder can't be selected again once a value is chosen. If either fails, a marketer can't put the index back on the site default. That tri-state is the reason the drop-down was chosen.

With these fixed, I would approve it for production.

## 2. What Is Solid

- **One request-scoped override, extended rather than duplicated.** `WithDraft` already runs on both `Get` and the `GetOrDefaults` fallback (checked in the code), so a preview works while the settings database is down, and the cache never holds a draft.
- **Least privilege holds.** The tester never writes. Forcing typos on with View permission costs only bounded CPU (17-01's word, term and length caps). The search service has no result cache that a preview could poison (checked).
- **Old clients stay safe.** `ApplyTypoTolerance` null means "saved state", so an old client never turns typos on.
- **Baseline off, Tuned saved** fixes the 17-01 gap where Baseline applied typos silently.
- **Audit trail.** `SuiteChangeLog` already records the four typo columns (checked: "typo tolerance" on/off, the lengths, the weight).

## 3. Enterprise Gaps Identified

1. A minimum word length above the default two-edit length is accepted at save and discarded at read (silent no-op setting).
2. The "Site default" option value is undefined or unparseable, so the tri-state might not round-trip.
3. The preview hint depended on a page-load property. An editor save in another tab leaves the hint wrong (a preview reported as live, or the other way round).
4. No test proved that resetting to Site default is audited (a null value in the change log could be omitted).
5. The docs didn't say that "Try in query tester" ignores unsaved typo values. A marketer who changes the drop-down to On, then clicks Try, would see Tuned at the saved state and conclude typos don't work.
6. A later appsettings change can make a saved pair inconsistent. The provider already falls back and logs, so this is existing behavior.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Silent discard of the min/two-edit pair (gap 1) | AC-2; Task 1 action + verify | Two-way pair check that mirrors `MergeTypos`, error on the field the marketer changed; falsification (h); property test that every accepted pair survives `MergeTypos` unchanged |
| 2 | Tri-state value undefined (gap 2) | AC-1; screen map; Task 1 action + verify | Explicit values "default" / "on" / "off" (no empty value, no Placeholder); `IDropDownOptionsProvider` following `StopwordPresetOptionsProvider` for the runtime default label; falsification (c) reworded |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Stale preview hint (gap 3) | AC-4; screen map; Task 2 action + verify | `TypoTolerancePreview` computed by the server for each search; the client hint uses it; tested for all four cases |
| 2 | Reset to default not proven audited (gap 4) | AC-2; Task 1 verify | Event-log test: On → Site default writes an INDEX_SETTINGS entry naming typo tolerance |
| 3 | "Try in query tester" scope not documented (gap 5) | Task 2 docs | configuration.md says the handoff carries field weights only and the switch previews the saved values |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | An appsettings change can invalidate a saved pair (gap 6) | Existing provider fallback plus a once-a-minute warning; same as every other setting since 16-01 |
| 2 | Draft typo values from the editor | The user chose against it at planning (forced on/off only) |
| 3 | No rate limit on tester searches | Applies to all tester searches since Phase 1; View-gated admin page; typo cost is capped per query |

## 5. Audit & Compliance Readiness

- **Evidence:** every editor change, including a reset to default, goes into the INDEX_SETTINGS event-log entry with the user. The tester writes nothing.
- **Silent failures:** the stored-but-ignored pair is now refused at save. Typo failures show a warning in the tester.
- **Reconstruction:** effective typo behavior depends only on the saved row, appsettings and the request flag. A preview is visible per search (`TypoTolerancePreview`).
- **Ownership:** Manage index settings for changes, View for previews. No new permission.

## 6. Final Release Bar

- **Before it ships:** AC-1 to AC-6 pass; falsifications (a) to (h) each fail a named test; the pair property test passes; the client builds; APPROVAL-CHECKS #28 is recorded. #28 includes backing up comm_projects before the host's first start on v11.
- **Remaining risk:** the drop-down's runtime default label must be confirmed in the host (#28). Unsaved typo values can't be previewed (documented).
- **Sign-off:** with the upgrades applied, yes.

---

**Summary:** Applied 2 must-have and 3 strongly-recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY.

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
