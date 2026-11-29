# Enterprise Plan Audit Report

**Plan:** .paul/phases/16-index-settings/16-02-PLAN.md
**Audited:** 2026-11-27
**Verdict:** Conditionally acceptable. It is ready for APPLY now that the upgrades below are applied.

---

## 1. Executive Verdict

I would approve this plan for production only with the must-have upgrades applied. As written, the plan had three defects that would have shipped:

- **Wrong data shape.** The client and the handoff were specified to use a JSON array. The 16-01 serializer stores a JSON object, so every save and every draft would have been rejected.
- **Crash on a concurrent first save.** Two people saving a new index at the same moment would hit the unique index on IndexName. The plan didn't catch that error, so the second save would have failed unhandled.
- **Page crash on unreadable fields.** The editor reads the index's fields every time it loads. On a never-built index, or when the index files can't be read, that read throws, so the editor itself would fail.

Authorization, the request-scoped draft and the validation reuse are sound.

## 2. What Is Solid

- **Authorization.** Two layers protect the save: the page class requires View, and the Save command requires Manage index settings. Kentico enforces the command permission on the server, so a View-only user who posts a Save directly is refused. Drafts are reachable with View, but a draft changes nothing stored and runs inside the tester's existing VIEW-gated command. That is the same exposure as any query tester search today.
- **Draft isolation.** A request-scoped override, applied below the public API, keeps SuiteSearchRequest, ISearchQueryFactory and the search service signatures unchanged. That protects the frozen public boundary.
- **Validation reuse.** Saves use the 16-01 serializer checks, so the editor and the runtime merge cannot disagree about which values are valid.
- **Existing safeguards reused:** the TYPEINFO audit trail, the cache dependency, and the one-time sessionStorage handoff. The handoff is bound to the target page, expires, and its payload is checked when it is read.
- **Tester analytics are already off.** The tester's request already sets `TrackAnalytics = false`, so draft searches write no analytics.

## 3. Enterprise Gaps Identified

1. The value shape was specified as an array; the stored format is an object `{field: weight}` with case-insensitive duplicates.
2. Two concurrent first saves would hit the unique index on IndexName with an unhandled SQL error.
3. Reading the index's fields throws on a never-built index or an IO failure. The plan only covered an index with no fields.
4. The plan said the draft "never touches the cache" but didn't say how. If the draft were applied inside `cache.Load`, the cached value would hold draft settings for every visitor until it expired.
5. The plan didn't define "unchanged list". Comparing raw JSON text would treat a re-serialized but identical list as changed, which blocks saves while the index is rebuilding.
6. Kentico shows one validation message per form field, so the plan's "message under the offending row" can't come from the server. How server errors are presented was undefined.
7. The draft argument had no size cap before parsing, and users with only View rights can send it.
8. There was no test evidence for the permission wiring or for the event-log entry count, so the audit-trail claim was unverified.
9. The docs didn't state that draft comparison needs the built-in query factory.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Value shape mismatch (gap 1) | Task 1 audit additions; Task 2 handoff.ts / weights.ts | Object shape everywhere; client mirrors the server rules; serializes in row order |
| 2 | Unhandled concurrent first insert (gap 2) | AC-4; Task 1 audit additions + verify | Catch the unique violation and return the concurrency message; DB test; falsification |
| 3 | Unreadable index fields crash the editor (gap 3) | New AC-7; Task 1 audit additions | Catalog returns a Readable flag, logs once, never throws; saves and drafts treat it like an empty index; test |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Draft might be cached (gap 4) | Task 1 audit additions + verify | Draft applied after `cache.Load`, also on the fallback path; falsification added |
| 2 | "Unchanged list" undefined (gap 5) | Task 1 audit additions | Compare parsed lists (names, order, float weights) |
| 3 | Server error display undefined (gap 6) | Task 1 audit additions | Field-weight errors joined into the component message with row and field; other settings mapped by path |
| 4 | No draft size cap (gap 7) | Task 1 audit additions | Refused above 16 384 characters before parsing |
| 5 | No evidence for permissions or audit entries (gap 8) | New AC-8; Task 1 tests; verification | Registration tests updated to four permissions plus Save/page/exclusivity checks; event-log entry count per save and per refused save; writes through `IInfoProvider.Set` |
| 6 | Docs omit the factory restriction (gap 9) | Task 2 handoff paragraph | Docs state it |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | A millisecond window between the concurrency check and the update | Same model as the rule, synonym and stopword editors. The consequence is last-writer-wins on two near-simultaneous saves, and both are in the event log. Record in KNOWN-LIMITATIONS |
| 2 | Settings row left behind when an index is deleted | The same pattern exists for rules, synonyms and stopword sets. Harmless, because nothing reads a row for an index that doesn't exist |
| 3 | Browser JSON parsing reorders integer-like field names | Lucene field names that are pure digits are not realistic for Kentico indexes, and the server keeps the saved order. Record in KNOWN-LIMITATIONS |
| 4 | Draft covers field weights only | User decision ("try unsaved weights"). The other settings take effect on save and can be compared afterwards |

## 5. Audit & Compliance Readiness

- **Evidence:** every successful save writes one Kentico event-log entry with the user (TYPEINFO, existing). AC-8 now requires tests for this, and for no entry on refused saves.
- **Silent failures:** catalog failures are logged once and shown to the user as the callout. Provider failures fall back with a throttled warning (16-01). Draft rejections are shown in the Tuned column.
- **Reconstruction:** the event log plus LastModified identify who changed an index's settings and when. Values in the log are clipped for field weights (16-01), which is acceptable for an audit of who and when.
- **Ownership:** a dedicated permission separates settings ownership from rules and synonyms. Existing roles must be granted it explicitly, and the docs say so.

## 6. Final Release Bar

- **Before it ships:** AC-1 to AC-8 pass with the listed falsifications, PublicAPI.Unshipped is updated, the client tests pass, and APPROVAL-CHECKS #26 is recorded for the host visual, permission and web-farm checks.
- **Remaining risk if shipped:** last-writer-wins inside a millisecond window, and the host-only web-farm invalidation is still unverified (carried over from 16-01).
- **Sign-off:** with the upgrades applied, I would sign this plan.

---

**Summary:** Applied 3 must-have and 6 strongly-recommended upgrades. Deferred 4 items.
**Plan status:** Updated and ready for APPLY.

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
