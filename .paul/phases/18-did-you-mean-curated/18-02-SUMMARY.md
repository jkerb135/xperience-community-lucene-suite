---
phase: 18-did-you-mean-curated
plan: 02
subsystem: search, suggestions
tags: [did-you-mean, lucene, result-check, word-split, word-join]
requires:
  - phase: 18-did-you-mean-curated (18-01)
    provides: DidYouMeanEngine, the response fields, DidYouMeanAsync and the endpoint
provides:
  - A result check: a suggestion is shown only when its plain count is greater than the typed text's
  - One split or join per suggestion, from past searches and from index words
affects: [18-03 acceptance measurement, a possible quality floor for spelling corrections]
key-files:
  modified:
    - src/XperienceCommunity.Lucene.Suite/Suggestions/DidYouMeanEngine.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SearchExecutor.cs (FindsMore)
    - src/XperienceCommunity.Lucene.Suite/Suggestions/SuggestionSource.cs
    - src/XperienceCommunity.Lucene.Suite/Search/SuiteSearchService.cs
key-decisions:
  - "Both sides of the result check are plain counts (query factory, stopwords removed, no variants, rules or facets); the typed count is computed lazily, once; at most 3 count queries per search"
  - "Joins need the words adjacent as typed and parts of at least MinWordLength; the leftmost join wins, otherwise the leftmost split"
  - "DidYouMeanAsync borrows the searcher once and loads stopwords up front, so stopword failures propagate like database failures"
duration: ~1.5h
completed: 2026-12-08
description: "Did you mean is shown only when the suggestion finds more results than the typed text, and fixes one missing or extra space (coldbrew → cold brew, Ethi opia → ethiopia) from past searches and index words"
type: Summary
about: "XperienceCommunity.Lucene.Suite"
---

# Phase 18 Plan 02: Did you mean refinements Summary

**A suggestion is shown only when it finds more results than what the visitor typed. Suggestions can now fix one missing or extra space ("coldbrew" → "cold brew", "Ethi opia" → "ethiopia"), from past searches and from index words.**

## Acceptance Criteria Results

| Criterion | Status | Notes |
|-----------|--------|-------|
| AC-1: Result check | Pass | `SearchExecutor.FindsMore` compares plain counts. A rejected popular search falls through to index words. At most 3 counts, none at or above the threshold. Failures fail open, and a canceled request is not flagged. `DidYouMeanAsync` gives the same answers and borrows the searcher once. Proven by mutation: `>=` broke 3 tests, and comparing against `TotalHits` broke 3 tests. |
| AC-2: Splits and joins against past searches | Pass | 13 cases, including refusals: "web site", "note, book" and two splits in one query. Ranking is unchanged, and the 18-01 tests are unchanged. Mutation: removing the part-length check broke 2 tests. |
| AC-3: Splits and joins against index words | Pass | The leftmost join is tried before spelling corrections. A split is tried only after correction fails. Ties go to document frequency summed over fields. Stopwords are never changed. Lookups are exact seeks, with the MaxWordsPerQuery bound. |
| AC-4: The typed text keeps its shape | Pass | A split inserts one space; a join removes the whitespace between the two words. No join across punctuation or a stopword. A popular suggestion stays the candidate's text ("NOTE BOOK" gives "Notebook"). |
| AC-5: Built, tested, documented | Pass | Build: 0 warnings. .NET: 1285 passed, 6 opt-in skipped, on the first run. Admin client: 131 passed, tsc clean. Widget JS: 45 passed. Host: 3.9–5.7 ms per results page. Docs: scenario rows and 3 screenshots. |

## Task Commits

| Task | Commit | Description |
|------|--------|-------------|
| 1 Splits and joins | `fa0e98b` | Engine: both sources, plus the generalized `Apply` (`WordChange`) |
| 2 Result check | `b080a31` | `FindsMore` on the search path and in `DidYouMeanAsync` |
| 3 Host, docs | not committed | `docs/suggestions.md`, 2 lines in `docs/widgets.md`, 3 screenshots, KNOWN-LIMITATIONS (2 entries), APPROVAL-CHECKS #31 |

## Deviations from Plan

| Type | Count | Impact |
|------|-------|--------|
| Files beyond the plan's list | 3 | `SuiteSearchService` passes the request's stopwords along. `SuggestionSource` takes `ISearchQueryFactory`, which DI already provides. Two database tests had their constructors updated. |
| Test expectation changes | 3 | The factory-spy lists now include the count queries. One stemming test needed a searchable field. The database test that asserted the index is never read when a popular search qualifies now lends an index; the plan made that change on purpose. |
| Behavior change | 1 | `DidYouMeanAsync` now loads stopwords before checking popular searches, so a stopword provider failure fails the call even when a popular search would have won. This matches the 18-01 rule that the method passes failures to the caller. |
| Skill audit | 1 | `/dotnet:csharp-refactoring` was not loaded. The change is new behavior, and that skill excludes features. Recorded in STATE. |
| Process | 1 | The worker's worktree started at an older commit (669a2f4). It fast-forwarded to 0756f71 before starting, and no work was lost. |

## Host Record

- No backup was needed; nothing was written and there was no schema change.
- Splits: coldbrew, frenchpress, coffeegrinder, darkroast.
- Joins: espr esso, Ethi opia, Hond uras, bari stas.
- Latency, as the warm median of 10 full-page requests:

  | Search | Median |
  |---|---|
  | split ("coldbrew") | 5.7 ms |
  | join ("Ethi opia") | 3.9 ms |
  | "tanzanya" | 5.2 ms |
  | no suggestion | 4.6 ms |
  | "coffee" (normal search) | 3.6 ms |

## Issues Encountered

| Issue | Resolution |
|-------|------------|
| Odd spelling corrections still pass the check ("Colom bia" → "color bia", "Tanz ania" → "tank ania"). This is 18-01 spelling behavior on short fragments. | Recorded in KNOWN-LIMITATIONS, with a possible quality floor as the upgrade path. A candidate for 18-03 or a follow-up. |

## Next Phase Readiness

**Ready:** 18-03, acceptance measurement: a link marker, a public request flag, new columns and reports. Its click data can calibrate the join part minimum and a quality floor.

**Concerns:** quality of spelling corrections on short words, as above.

**Blockers:** None.

*Phase: 18-did-you-mean-curated, Plan: 02 · Completed: 2026-12-08*
