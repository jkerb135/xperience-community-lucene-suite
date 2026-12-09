# Roadmap: XperienceCommunity.Lucene.Suite

## Overview
Marketer-facing search tuning, measurement and testing for Kentico.Xperience.Lucene. Milestones: tune and start capturing data (v0.1), measure (v0.2), relevance (v0.3), test (v0.4), instant search (v0.5). Event capture starts in v0.1 because reports need accumulated history.

## Current Milestone
**v0.3 Relevance** (v0.3.0)
Status: In progress — Phase 18 planning
Phases: 4 of 6 complete (plus inserted 16.1, 17.1; 17.2 inserted)

**Focus:** Marketers control how queries are read and ranked, beyond rules and synonyms: words that don't matter, which fields count most, forgiving typos, guiding visitors to better queries, and lifting what visitors actually click.
**Depends on:** v0.2 (insights, suggestions, analytics pipeline, public API baseline)
**Decisions (2026-10-12, user):**
- Stopwords are removed at query time from a per-index, admin-managed list (language presets). No reindex; the Kentico analyzer is untouched (it is created by reflection).
- Field weights become an admin editor per index, stored in the DB. appsettings `LuceneSuite:SearchFields` remain the defaults.
- (2026-11-15) Phase 16 widened to per-index Index settings: one DB row per index holding field weights and the marketer tuning settings; effective value = DB value ?? appsettings default; no IOptionsMonitor/IOptionsSnapshot layer. Later phases add their settings as columns.
- Typo tolerance: fuzzy variants (1 edit, 2 for long words, minimum word length) weighted below exact matches, like synonyms. Configurable per index.
- Suggestions gain both "Did you mean" (spelling corrections for zero- or low-result searches) and curated suggestions (marketers add, pin, reorder).
- Popularity boost is split: per-item click data starts collecting in the first phase so history exists when the boost ships last.
**Cross-cutting constraints:**
- One query-rewrite order, documented and tested: synonyms → stopwords → typo variants → field weights → rules/pins (changed 2026-11-14: synonyms match the visitor's text, so a synonym containing a stopword still fires).
- Rules and analytics keep seeing the visitor's original text.
- Search overhead stays within p95 < 10 ms, with fuzzy expansions capped.
- Item popularity is identity-free: counts per item, no visitor data.
- Every new public type goes through PublicAPI.Unshipped.txt.
- Every admin screen follows the design-screen flow and Conventions 1–10.

| Phase | Name | Scope | Depends on |
|-------|------|-------|------------|
| 14 ✓ | Item Popularity Data | Per-item click rollup (installer v8: daily clicks per index + ItemGuid from the existing interaction events, same job, lock and retention), so history accrues early; report shows top clicked items | v0.2 rollup job |
| 15 ✓ | Stopwords | Per-index stopword list (module class, language presets, admin listing/editor under Search tuning, Manage synonyms); removed at query time before synonyms; query tester shows removed words; queries made only of stopwords fall back to the original text | 14 (none functionally) |
| 16 ✓ | Index Settings | Per-index settings module class (one row per index, nullable typed columns: field weights, synonym weight and max expansions, rule max boost factor, facet values per dimension, suggestion max results and min input length), cached and web-farm invalidated like synonyms; effective value = DB ?? appsettings default; one admin editor per index validated on save with the same ranges as SuiteSearchOptionsValidator; field weights validated against the index's fields; query tester compares before/after weights. Analytics, retention, surfacing, merge, attribution, job, insights and cache settings stay in appsettings | — |
| 16.1 ✓ | Kentico Floor 31.11.0 | Raise Core/WebApp/Admin (and admin npm packages) from 31.9.1 to 31.11.0 so the dependency audit is clean (P14-08 Pkcs advisory); upgrade the CommunityProjects host and comm_projects_test to 31.11.0 after backups | 16 |
| 17 ✓ | Typo Tolerance | Fuzzy variants per query word (min length, max edits, max expansions, weight below exact) through the query factory, fail-open; per-index settings as Index settings columns (Phase 16); query tester shows matched corrections; analytics unchanged | 15, 16 (rewrite order) |
| 17.1 ✓ | Customer Data Platform Guard | When Kentico's customer data platform (preview) is enabled (IOptions<CustomerDataPlatformOptions>.Enabled), skip installing and logging the Suite's custom search activities, which CDP does not support; usage guide lists what is off under CDP | 10 (custom activities) |
| 17.2 | Kentico Lifecycle + Read-only Mode | SearchEventWriter and AnalyticsRollupJob move from BackgroundService to Kentico's ApplicationLifecycleBackgroundService (runs after app init, restarts on failure, stopped in read-only mode; StartDelay removed; RollupLock kept for the web farm); IReadOnlyModeProvider guards the analytics installer (ApplicationEvents.Initialized) and search capture (AnalyticsRequestFilter) so SaaS zero-downtime and private-cloud read-only deployments raise no ReadOnlyModeException or write-failure logs; the 17.1 CDP guard also empties contact-group contexts (SuiteContactGroupContexts, admin ContactGroupAccess), since CDP replaces contact groups with segments; test proves read-only skips install and capture | 17.1 |
| 18 | Suggestions: Did You Mean + Curated | "Did you mean" corrections for zero/low-result searches (surfaced queries + index vocabulary), shown by the results widget and in ISuiteSuggestions/endpoint; curated per-index suggestions (add, pin, reorder) merged with analytics-derived ones; blocklist still wins | 17 (shares edit-distance logic) |
| 19 | Popularity Boost | Per-index opt-in boost from the Phase 14 click data (window, weight, decay, minimum clicks; Index settings columns), applied like a rule boost below pins; query tester shows the effect; insights flag items boosted without recent clicks | 14 (≥ several weeks of data) |

**Phase 14 plans:**
- [x] 14-01 (complete 2026-10-13): ItemDaily (installer v8) from the rollup's attribution pass — clicked searches, click-position sum, conversions per day/index/item; same transaction and retention; seeded demo history
- [x] 14-02 (complete 2026-10-13): Search reports "Top clicked items" card

**Phase 15 plans:**
- [x] 15-01: stopword sets per index (installer v9), removed after synonyms with all-stopwords fallback, fail-open; query tester switch + removed words
- [x] 15-02 (complete 2026-11-16): stopword listing/editor under Search tuning (word sets, Manage synonyms) + 29 language presets, shared chip editor, query tester tags link to their set

Phase 15 complete 2026-11-16.

**Phase 16 plans:**
- [x] 16-01 (complete 2026-11-27): index settings row (installer v10), effective settings (saved ?? appsettings, per setting; saved field list replaces SearchFields) read by search, suggestions, search box, insights and tester key fields; fail-open
- [x] 16-02 (complete 2026-11-29): Index settings editor (native, new Manage index settings permission, field names checked against the index) + query tester draft-vs-saved weights comparison

Phase 16 complete 2026-11-29.

**Phase 16.1 plans:**
- [x] 16.1-01 (complete 2026-11-29): Kentico floor 31.9.1 → 31.11.0 (NuGet + npm, locks, docs), then host and test DB backed up and upgraded

Phase 16.1 complete 2026-11-29.

**Phase 17 plans:**
- [x] 17-01 (complete 2026-11-29): typo engine (FuzzyTermsEnum corrections from index terms), Index settings columns (installer v11) + LuceneSuite:Typos defaults (off), search integration below exact, ApplyTypoTolerance + AppliedCorrections, fail-open
- [x] 17-02 (complete 2026-12-08): Index settings typo fields (Site default / On / Off drop-down, pair-validated lengths, weight) + query tester typo switch that previews on/off (request-scoped override), corrections list, Compare per column

Phase 17 complete 2026-12-08.

**Phase 18 plans:**
- [x] 18-01 (complete 2026-12-08): Did you mean (popular past searches, then index terms; below-N-hits per index, installer v12; link in the results widget, query tester line, response + ISuiteSuggestions + endpoint)
- [x] 18-02 (complete 2026-12-08): Did you mean refinements: result check (a count-only query; shown only when the suggestion finds more results than the typed text) + word splits and joins (one per suggestion, two parts max) against past searches and index words
- [ ] 18-03: Did you mean measurement: dym link parameter + SuiteSearchRequest.DidYouMeanOf, SearchEvent/SearchDaily columns (installer v13), shown/accepted/helped per typed query and per source, 'Did you mean helped' tile + 'Did you mean' view in Search reports
- [ ] 18-04: curated suggestions data + merge into ISuiteSuggestions/endpoint (blocklist still wins)
- [ ] 18-05: curated suggestions admin (listing/editor, pin, reorder)

**Planned after v0.3 (decided 2026-12-08, see PROJECT.md Key Decisions):**
- Extensibility shell phase (first): public search event recorder (searches run by any engine feed reports, insights, activities and suggestions), typed filters + raw Lucene filter/sort on SuiteSearchRequest (pins always respect permission filters), public unsealed default search service with protected virtual hooks at chosen steps, read-only metrics API mirroring the reports page
- Rule builder phase: rules on Kentico's condition-type pattern (presets + developer-registered conditions/actions, Any/All groups, fail-open), proof of concept for rendering developer properties classes first
- AI search and recommendations milestone: provider-agnostic semantic/hybrid search, recommendations, separate MCP package, CI evaluation set gating the semantic phase

**Plans:** created by `/paul:plan` when each phase starts.

## Completed Milestones

<details>
<summary>v0.2 Measure - 2026-10-13 (8 phases, 21 plans)</summary>

| Phase | Name | Plans | Completed |
|-------|------|-------|-----------|
| 7 | Report Data | 2/2 | 2026-10-12 |
| 8 | Reports Admin | 2/2 | 2026-10-12 |
| 8.1 | Admin UI Consistency Audit | 4/4 (08.1-04 merged into 03) | 2026-10-12 |
| 9 | Suggestions | 3/3 | 2026-10-12 |
| 10 | Custom Activities | 1/1 | 2026-10-12 |
| 11 | Search Insights | 2/2 | 2026-10-12 |
| 12 | Public API Audit | 1/1 | 2026-10-12 |
| 13 | Enterprise Screens | 6/6 (incl. 13-02.1, 13-05) | 2026-10-13 |

Full detail: `.paul/milestones/v0.2.0-ROADMAP.md` · Summary: `.paul/MILESTONES.md`

</details>

<details>
<summary>v0.1 Tune & Capture - 2026-10-12 (6 phases, 21 plans)</summary>

| Phase | Name | Plans | Completed |
|-------|------|-------|-----------|
| 1 | Foundation | 3/3 | 2026-10-09 |
| 2 | Event Capture | 4/4 | 2026-10-09 |
| 3 | Rules Engine | 7/7 | 2026-10-11 |
| 4 | Synonyms | 2/2 | 2026-10-11 |
| 5 | Preview Sandbox | 1/1 | 2026-10-11 |
| 6 | Widgets Package | 4/4 | 2026-10-12 |

Full detail: `.paul/milestones/v0.1.0-ROADMAP.md` · Summary: `.paul/MILESTONES.md`

</details>

## Later Milestones

### Further milestones

| Milestone | Contents |
|-----------|----------|
| v0.4 Test | A/B testing of rule sets on one index + comparison reports (can compare v0.3 relevance settings too) |
| v0.5 Instant Search | Public opt-in search endpoint (index + field allow-list, rate limit, searchId analytics via the JS client contract) + Algolia-InstantSearch-style JS widget library (search box, hits, refinements, pagination, stats) building on Phase 9 suggestions |

---
*Roadmap created: 2026-10-08 · Updated: 2026-10-13 (v0.2 Measure complete; v0.3 Relevance current)*
