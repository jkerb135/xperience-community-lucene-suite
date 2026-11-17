# Enterprise Plan Audit Report

**Plan:** .paul/phases/15-stopwords/15-02-PLAN.md
**Audited:** 2026-11-16
**Verdict:** Conditionally acceptable → acceptable after the upgrades below

---

## 1. Executive Verdict

Conditionally acceptable. The plan mirrors native admin pages and permission gates that are already proven. It adds no dependency and doesn't touch the search path.

One defect can lose marketer data silently. Since 15-01, sets could only be written by SQL or the API, and nothing validated their JSON. As written, the editor would open such a set with an empty chip list. A marketer who adds a word and saves would replace the original words with no warning.

There is also a maintenance risk: the preset list depends on a third-party library whose contents can change on upgrade.

I would approve the plan with these fixes.

## 2. What Is Solid

- **Authorization:**
  - every page carries its own `UIEvaluatePermission`;
  - every command is re-gated on `MANAGE_SYNONYMS` server-side;
  - set ownership comes from the page parameter, never from the client;
  - a cross-index delete or edit is refused.

  This copies `SynonymListingPage` and `SynonymEditPageBase`, which already passed audit and host checks.
- **Concurrency:** the LastModified version token and a re-read inside `ProcessFormData` prevent lost updates between two editors.
- **Audit trail:** the 15-01 `SuiteChangeLog` hook already logs create, update and delete with the words. A preset create logs as a normal create, so no new trail code is needed.
- **Presets are copied, not referenced.** A library upgrade never changes a stored set behind a marketer's back, and the schema stays at v9.
- **No new package:** Analysis.Common is already resolved at the host's exact beta, which respects the "Lucene.Net.* must match the host" constraint.
- **Links in the query tester:** tags point at the set's Edit page, which is View-gated. That avoids the admin-router URL-state race recorded in enterprise.md §9.

## 3. Enterprise Gaps Identified

1. **Silent data loss on unreadable stored words.** `parseTerms` (client) returns [] for invalid JSON, and the plan had no load-time handling. Rows written by SQL or the API are realistic: APPROVAL-CHECKS #24 itself tells the tester to insert a set by SQL.
2. **Preset list drift on a Lucene upgrade.** "Drop presets that fail validation" means an upgrade could silently remove a language from the dropdown, or change codes that marketers relied on. Nothing would fail.
3. **Regression risk to the synonym editor.** The shared-editor extraction touches a shipped, host-approved component (APPROVAL-CHECKS #19/#20 era). Pure state tests don't cover markup, focus or handoff wiring.
4. **Rendering of untrusted text.** Set names and words are marketer input shown in the listing and the tester. Native components escape text, but the plan didn't say that formatters must return text, not markup.
5. **Duplicate set names per index** are allowed. They are harmless to search, but tag links resolve by name order, so two "German" sets are ambiguous to a reader.
6. **Preset provenance isn't logged.** The event log shows the words, not which preset they came from.
7. **No bulk enable or disable** in the listing. Marketers must open each set.

## 4. Upgrades Applied to Plan

### Must-Have (Release-Blocking)

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Unreadable stored words silently replaced on save | New AC-2b; Task 1 action + tests; Task 3 #25; verification | The listing shows "Invalid words: fix or delete this set". The edit page loads, shows a server error with the clipped raw text, and never drops words on load. An array with invalid entries loads as flagged chips. A DB test checks the row stays unchanged until a valid save. |

### Strongly Recommended

| # | Finding | Plan Section Modified | Change Applied |
|---|---------|----------------------|----------------|
| 1 | Preset list drift on a Lucene upgrade | Task 1 action (presets) + verification | A test pins the exact code list. Codes are stable ISO-style identifiers, never display names. |
| 2 | Synonym editor regression from the shared extraction | Task 3 APPROVAL-CHECKS #25 | The host check covers synonym add, remove and paste, error timing, and the report handoff prefill. |
| 3 | Untrusted text rendering | Task 1 action + test | Name and word summaries are text only. A test stores `<b>` in a name. |

### Deferred (Can Safely Defer)

| # | Finding | Rationale for Deferral |
|---|---------|----------------------|
| 1 | Duplicate set names per index | Search behaviour is unaffected because sets are unioned. The tag link is deterministic (name, then ID) and names the set it opens. Revisit if marketers report confusion. |
| 2 | Preset provenance not in the event log | The words are logged, which reconstructs the effect. The set name usually carries the language. |
| 3 | No bulk enable/disable | Set counts per index are expected to be small. The rules listing has bulk actions if a need appears. |

## 5. Audit & Compliance Readiness

- **Evidence:** every change through the new pages writes one event-log entry with the user, index, name and words (existing hook). Deletes go through the same hook.
- **Silent failures:** the unreadable-words path is closed. A preset that fails validation is no longer silent, because the pinned code list fails the build.
- **Reconstruction:** the event log, the stored sets and the tester's set links explain any removed word.
- **Ownership:** writes need Manage synonyms, and View is read-only. No new permission means no new role setup for site admins.
- **Privacy:** no visitor data is involved.

## 6. Final Release Bar

- **Must be true:**
  - AC-2b is implemented and DB-tested;
  - the preset code list is pinned;
  - synonym editor state tests are unchanged and green;
  - PublicAPI is complete;
  - APPROVAL-CHECKS #25 is recorded, including the synonym regression items.
- **Remaining risks if shipped as is:**
  - duplicate names (deferred 1);
  - no preset provenance in the log (deferred 2);
  - the visual and focus behaviour of the extracted editor is proven only by #25.
- I would sign off with the upgrades applied.

---

**Summary:** Applied 1 must-have + 3 strongly-recommended upgrades. Deferred 3 items.
**Plan status:** Updated and ready for APPLY

---
*Audit performed by PAUL Enterprise Audit Workflow*
*Audit template version: 1.0*
