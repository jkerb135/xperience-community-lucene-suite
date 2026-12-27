import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  NO_FILTERS,
  addDays,
  appliedFilters,
  blockSuggestionReason,
  bucketLabels,
  countDelta,
  dayLabel,
  defaultRange,
  didYouMeanShare,
  isAllowed,
  itemActionReason,
  itemSortOf,
  languageFromValue,
  languageValue,
  lengthOf,
  offeredLanguage,
  offeredSegment,
  offeredSource,
  offersLanguages,
  percentileLabel,
  positionDelta,
  presetOf,
  presetRange,
  previousRange,
  rangeProblem,
  rateDelta,
  segmentGapNote,
  segmentSince,
  sourceFromValue,
  sourceValue,
  suggestedLabel,
  toDay,
  toPickerDate,
} from "./report.ts";

// Run under several time zones (TZ=America/New_York, TZ=Asia/Tokyo): the results must not change.
const TODAY = "2030-03-01";
const BOUNDS = [10, 25, 50, 100, 250, 500, 1000, 2500, 5000];

test("presets end yesterday and are capped at the retention", () => {
  assert.deepEqual(presetRange(7, TODAY, 762), { from: "2030-02-22", to: "2030-02-28" });
  assert.deepEqual(presetRange(365, TODAY, 762), { from: "2029-03-01", to: "2030-02-28" });
  assert.deepEqual(presetRange(90, TODAY, 30), { from: "2030-01-30", to: "2030-02-28" });
  assert.deepEqual(defaultRange(TODAY, 762), { from: "2030-01-30", to: "2030-02-28" });
});

test("day arithmetic crosses months, leap days and years", () => {
  assert.equal(addDays("2028-02-28", 1), "2028-02-29");
  assert.equal(addDays("2030-01-01", -1), "2029-12-31");
  assert.equal(lengthOf({ from: "2029-12-31", to: "2030-01-01" }), 2);
  assert.deepEqual(previousRange({ from: "2030-03-01", to: "2030-03-31" }), { from: "2030-01-29", to: "2030-02-28" });
  assert.deepEqual(previousRange({ from: "2030-01-01", to: "2030-01-10" }), { from: "2029-12-22", to: "2029-12-31" });
});

test("only ranges the server accepts are allowed", () => {
  assert.equal(isAllowed({ from: "2030-02-01", to: "2030-02-10" }, TODAY, 762), true);
  assert.equal(isAllowed({ from: "2030-03-01", to: "2030-03-01" }, TODAY, 762), true);
  for (const [from, to] of [["2030-02-10", "2030-02-01"], ["2030-02-01", "2030-03-02"], ["2030-02-30", "2030-03-01"], ["1/2/2030", "2030-02-01"], ["2027-01-01", "2030-02-01"]]) {
    assert.equal(isAllowed({ from, to }, TODAY, 762), false, `${from}..${to}`);
  }
});

test("a range is recognized as its preset, otherwise custom", () => {
  assert.equal(presetOf(presetRange(90, TODAY, 762), TODAY, 762), "90");
  assert.equal(presetOf({ from: "2030-02-01", to: "2030-02-10" }, TODAY, 762), "custom");
});

test("picked dates keep their calendar day in any time zone", () => {
  assert.equal(toDay(new Date(2030, 9, 1)), "2030-10-01");
  assert.equal(toDay(new Date(2030, 9, 1, 23, 59)), "2030-10-01");
  assert.equal(toDay(new Date(2030, 9, 1, 0, 1)), "2030-10-01");
  assert.equal(toDay(toPickerDate("2030-10-01")), "2030-10-01");
  assert.equal(dayLabel("2030-10-01", "en-US"), "Oct 1, 2030");
  assert.equal(dayLabel("2030-01-01", "en-US", true), "Jan 1");
});

test("count deltas are relative, rate deltas are percentage points, positions are absolute", () => {
  assert.equal(countDelta(0.15, false, "en-US"), "+15.0 % vs previous period");
  assert.equal(countDelta(-0.5, false, "en-US"), "−50.0 % vs previous period");
  assert.equal(countDelta(0, false, "en-US"), "±0.0 % vs previous period");
  assert.equal(countDelta(null, false, "en-US"), "No previous data");
  assert.equal(countDelta(0.15, true, "en-US"), "No comparison");
  assert.equal(rateDelta(0.33, 0.3, false, "en-US"), "+3.0 pp vs previous period");
  assert.equal(rateDelta(0.3, null, false, "en-US"), "No previous data");
  assert.equal(rateDelta(0.33, 0.3, true, "en-US"), "No comparison");
  assert.equal(positionDelta(2.1, 2.5, false, "en-US"), "−0.4 vs previous period");
});

test("percentiles read as bucket bounds or overflow", () => {
  assert.equal(percentileLabel({ ms: 100, isOverflow: false }, BOUNDS, "en-US"), "≤ 100 ms");
  assert.equal(percentileLabel({ ms: 2500, isOverflow: false }, BOUNDS, "en-US"), "≤ 2.5 s");
  assert.equal(percentileLabel({ ms: null, isOverflow: true }, BOUNDS, "en-US"), "over 5 s");
  assert.equal(percentileLabel(null, BOUNDS, "en-US"), "—");
  const labels = bucketLabels(BOUNDS, "en-US");
  assert.equal(labels.length, 10);
  assert.deepEqual([labels[0], labels[8], labels[9]], ["≤ 10 ms", "≤ 5 s", "> 5 s"]);
});

test("block suggestion is unavailable for the browse row, placeholder rows and without Manage synonyms", () => {
  const row = { isBrowse: false, hasPlaceholder: false };
  assert.equal(blockSuggestionReason(row, true), null);
  assert.equal(blockSuggestionReason(row, false), "Requires Site search → Manage synonyms, stopwords and suggestions");
  assert.equal(blockSuggestionReason({ ...row, isBrowse: true }, true), "The browse row has no query text");
  assert.equal(blockSuggestionReason({ ...row, hasPlaceholder: true }, true), "Contains a removed value; it is never suggested");
  // The row's own reason wins over the permission.
  assert.equal(blockSuggestionReason({ ...row, hasPlaceholder: true }, false), "Contains a removed value; it is never suggested");
});

test("clicked-item headers map to the server sorts", () => {
  assert.equal(itemSortOf("clicked"), "ClickedSearches");
  assert.equal(itemSortOf("conversions"), "Conversions");
  assert.equal(itemSortOf("position"), "AvgPosition");
  assert.equal(itemSortOf("title"), null);
  assert.equal(itemSortOf("actions"), null);
});

test("pin and hide are unavailable for an item no longer indexed or without Manage rules", () => {
  assert.equal(itemActionReason("Coffee", true), null);
  assert.equal(itemActionReason("Coffee", false), "Requires Site search → Manage rules");
  // The item's own reason wins over the permission.
  assert.equal(itemActionReason(null, false), "The item is no longer in this index");
  assert.equal(itemActionReason(null, true), "The item is no longer in this index");
});

test("Did you mean view rows show rates over bars from 10 shown searches, counts below", () => {
  assert.deepEqual(didYouMeanShare(2, 3, "en-US"), { text: "2 of 3", ratio: null });
  assert.deepEqual(didYouMeanShare(0, 9, "en-US"), { text: "0 of 9", ratio: null });
  assert.deepEqual(didYouMeanShare(4, 10, "en-US"), { text: "40.0%", ratio: 0.4 });
  assert.deepEqual(didYouMeanShare(1200, 2000, "en-US"), { text: "60.0%", ratio: 0.6 });
});

test("the Suggested cell names the top text and lists the others in its tooltip", () => {
  assert.deepEqual(suggestedLabel("columbia", []), { label: "columbia", tooltip: null });
  assert.deepEqual(suggestedLabel("columbia", ["colombo", "colombian"]), { label: "columbia +2 more", tooltip: "Also suggested: colombo, colombian" });
  assert.deepEqual(suggestedLabel(null, []), { label: "—", tooltip: null });
});

test("a source survives the Select's value round trip, an endpoint named pages staying an endpoint", () => {
  for (const source of [{ kind: "all" }, { kind: "pages" }, { kind: "endpoint", endpoint: "pages" }, { kind: "endpoint", endpoint: "/api/search:v2" }] as const) {
    assert.deepEqual(sourceFromValue(sourceValue(source)), source);
  }
});

test("the shown source falls back to All searches unless the index offers it, matching an endpoint ignoring case", () => {
  const endpoints = ["/api/store", "TypeAhead"];
  assert.deepEqual(offeredSource({ kind: "endpoint", endpoint: "typeahead" }, endpoints), { kind: "endpoint", endpoint: "TypeAhead" });
  assert.deepEqual(offeredSource({ kind: "pages" }, endpoints), { kind: "pages" });
  // A saved endpoint with no searches left in retention, a hidden choice, and malformed saved state.
  assert.deepEqual(offeredSource({ kind: "endpoint", endpoint: "/api/gone" }, endpoints), { kind: "all" });
  assert.deepEqual(offeredSource({ kind: "pages" }, []), { kind: "all" });
  assert.deepEqual(offeredSource("pages", endpoints), { kind: "all" });
  assert.deepEqual(offeredSource({ kind: "endpoint", endpoint: 7 }, endpoints), { kind: "all" });
});

const ENGLISH = { name: "en", displayName: "English" };
const GERMAN = { name: "de-DE", displayName: "German" };

test("the language choice shows only when the recorded searches split into more than one choice", () => {
  assert.equal(offersLanguages([], false), false);
  assert.equal(offersLanguages([], true), false);
  assert.equal(offersLanguages([ENGLISH], false), false);
  assert.equal(offersLanguages([ENGLISH, GERMAN], false), true);
  // One language plus searches recorded without one: two choices, so they can be told apart.
  assert.equal(offersLanguages([ENGLISH], true), true);
});

test("a language choice survives the Select round trip, and a language named none is not No language recorded", () => {
  for (const language of [{ kind: "all" as const }, { kind: "none" as const }, { kind: "language" as const, name: "none" }, { kind: "language" as const, name: "de-DE" }]) {
    assert.deepEqual(languageFromValue(languageValue(language)), language);
  }
});

test("the shown language falls back to All languages unless it is still a choice, matching a language ignoring case", () => {
  assert.deepEqual(offeredLanguage({ kind: "language", name: "DE-de" }, [ENGLISH, GERMAN], false), { kind: "language", name: "de-DE" });
  assert.deepEqual(offeredLanguage({ kind: "none" }, [ENGLISH], true), { kind: "none" });
  // No longer recorded, no rows without a language left, the choice hidden, and malformed saved state.
  assert.deepEqual(offeredLanguage({ kind: "language", name: "fr" }, [ENGLISH, GERMAN], false), { kind: "all" });
  assert.deepEqual(offeredLanguage({ kind: "none" }, [ENGLISH, GERMAN], false), { kind: "all" });
  assert.deepEqual(offeredLanguage({ kind: "language", name: "en" }, [ENGLISH], false), { kind: "all" });
  assert.deepEqual(offeredLanguage("en", [ENGLISH, GERMAN], false), { kind: "all" });
});

// Bug: a deleted segment's saved ID is still sent (every command then fails), or a malformed saved value is sent as the segment.
test("the shown segment falls back to All searches unless its ID is still a segment", () => {
  const segments = [{ id: 4, name: "Members", enabled: false, recordedSince: "2030-01-10" }];
  assert.equal(offeredSegment("4", segments), "4");
  assert.equal(offeredSegment("5", segments), "0");
  assert.equal(offeredSegment(4, segments), "0");
  assert.equal(offeredSegment(undefined, segments), "0");
});

// Bug: the gap note shows for a range that starts on or after the day the segment started counting, or is missing for one that starts before it;
// a never-enabled segment claims a start day.
test("the segment note appears only when the range starts before the segment started counting", () => {
  const members = { id: 4, name: "Members", enabled: true, recordedSince: "2030-01-10" };
  assert.match(segmentGapNote(members, { from: "2030-01-09", to: "2030-01-20" }, "en-US") ?? "", /Jan.*10/);
  assert.equal(segmentGapNote(members, { from: "2030-01-10", to: "2030-01-20" }, "en-US"), null);
  assert.equal(segmentGapNote({ ...members, recordedSince: null }, { from: "2030-01-01", to: "2030-01-20" }, "en-US"), null);
  assert.equal(segmentGapNote(undefined, { from: "2030-01-01", to: "2030-01-20" }, "en-US"), null);
  assert.match(segmentSince(members, "en-US") ?? "", /Recorded since .*2030.*\(UTC\)/);
  assert.match(segmentSince({ ...members, recordedSince: null }, "en-US") ?? "", /never been enabled/);
  assert.equal(segmentSince(undefined, "en-US"), null);
});

const funnelTotals = (over: Partial<import("./report.ts").KpiTotals>): import("./report.ts").KpiTotals => ({
  searches: 1000,
  zeroResultSearches: 180,
  clickedSearches: 410,
  convertedSearches: 30,
  clicks: 500,
  clickPositionSum: 900,
  sessionDays: 700,
  didYouMeanShownSearches: 0,
  didYouMeanAcceptedSearches: 0,
  didYouMeanHelpedSearches: 0,
  ...over,
});

test("the Search funnel keeps shares between the first stages and states conversions as a share of all searches", async () => {
  const { funnelStages } = await import("./report.ts");
  const stages = funnelStages(funnelTotals({}), "en-US");
  assert.deepEqual(stages.map((s) => [s.id, s.count]), [["searches", 1000], ["withResults", 820], ["clicked", 410], ["converted", 30]]);
  assert.equal(stages[0].toNext?.label, "82.0% found results");
  assert.equal(stages[0].toNext?.tooltip, "180 of 1,000 searches found no results.");
  assert.equal(stages[1].toNext?.label, "50.0% clicked a result");
  assert.equal(stages[2].toNext?.label, "3.0% of searches converted");
  assert.equal(stages[3].toNext, undefined);
});

test("the Search funnel drops Converted without conversions and is empty without searches", async () => {
  const { funnelStages } = await import("./report.ts");
  const noConversions = funnelStages(funnelTotals({ convertedSearches: 0 }), "en-US");
  assert.deepEqual(noConversions.map((s) => s.id), ["searches", "withResults", "clicked"]);
  assert.equal(noConversions[2].toNext, undefined);
  assert.deepEqual(funnelStages(funnelTotals({ searches: 0, zeroResultSearches: 0, clickedSearches: 0, convertedSearches: 0 }), "en-US"), []);
});

test("the Search funnel computes no share from a stage of 0", async () => {
  const { funnelStages } = await import("./report.ts");
  const stages = funnelStages(funnelTotals({ zeroResultSearches: 1000, clickedSearches: 0, convertedSearches: 0 }), "en-US");
  assert.equal(stages[1].count, 0);
  assert.equal(stages[0].toNext?.label, "0.0% found results");
  assert.equal(stages[1].toNext?.label, "No results to click");
  assert.ok(!/NaN|Infinity/.test(stages.map((s) => s.toNext?.label ?? "").join(" ")));
});

test("tiles with a matching Search terms view name it; the others leave the table alone", async () => {
  const { METRICS } = await import("./report.ts");
  const views = Object.fromEntries(METRICS.map((m) => [m.id, m.view ?? null]));
  assert.deepEqual(views, {
    searches: "Searches",
    noResultRate: "NoResults",
    ctr: "LowestCtr",
    conversionRate: null,
    avgClickPosition: null,
    didYouMeanHelped: "DidYouMean",
    sessionDays: "Searches",
  });
});

test("the filters in use are named with their values, All is none, and one taken out leaves the others", () => {
  const choices = {
    endpoints: ["Burl"],
    segments: [{ id: 7, name: "Members", enabled: false, recordedSince: null }],
    languages: [{ name: "de", displayName: "Deutsch" }],
    hasSearchesWithoutLanguage: true,
  };
  const labels = (filters: Partial<typeof NO_FILTERS>) => appliedFilters({ ...NO_FILTERS, ...filters }, choices).map(({ name, value }) => `${name}: ${value}`);
  const inUse = { source: { kind: "endpoint", endpoint: "Burl" }, segment: "7", language: { kind: "language", name: "de" } } as const;

  assert.deepEqual(labels({}), []);
  assert.deepEqual(labels(inUse), ["Source: Burl", "Segment: Members (off)", "Language: Deutsch"]);
  assert.deepEqual(labels({ ...inUse, segment: NO_FILTERS.segment }), ["Source: Burl", "Language: Deutsch"]);
  assert.deepEqual(labels({ source: { kind: "pages" }, language: { kind: "none" } }), ["Source: Page searches", "Language: No language recorded"]);
});

test("a refused custom range says why, and one the server accepts has no problem", () => {
  assert.equal(rangeProblem({ from: "2030-02-20", to: TODAY }, TODAY, 10), null);
  assert.match(rangeProblem({ from: "2030-02-20", to: "2030-02-19" }, TODAY, 10) ?? "", /before its start/);
  assert.match(rangeProblem({ from: "2030-02-25", to: "2030-03-02" }, TODAY, 10) ?? "", /today at the latest/);
  assert.match(rangeProblem({ from: "2030-02-01", to: TODAY }, TODAY, 10) ?? "", /10 days at most/);
});
