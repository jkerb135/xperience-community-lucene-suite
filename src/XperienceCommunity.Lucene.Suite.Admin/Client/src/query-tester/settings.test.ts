import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { defaultSides } from "./compare.ts";
import { hasDeveloperFilters } from "./filters.ts";
import {
  canApply,
  clearAll,
  closeSettings,
  columnSummary,
  defaultSettings,
  handedLanguage,
  seedTuned,
  settingsChips,
  withSide,
  type ChipNames,
  type SearchSettings,
} from "./settings.ts";

const names: ChipNames = {
  languages: [
    { name: "en", displayName: "English" },
    { name: "de", displayName: "Deutsch" },
  ],
  variants: [
    { key: "control", name: "" },
    { key: "b", name: "Titles first" },
  ],
  groups: [{ name: "Woodturners", displayName: "Wood turners" }],
  types: [{ identifier: "Lucene.MemberRole", displayName: "Member is in role" }],
};

const defaults = defaultSettings(true);

/** Settings with every kind of chip: a language, a variant, two contact groups, one assumed condition and two changed steps. */
const everything: SearchSettings = {
  language: "de",
  variant: { testId: 4, key: "b" },
  contactGroups: ["Woodturners", "Carvers"],
  assumed: [{ type: "Lucene.MemberRole", properties: { memberRoles: ["Staff"] } }],
  assumedAccess: [{ field: "Audience", values: ["public", "trade"], from: "", to: "" }],
  steps: { applyRules: false, applySynonyms: true, applyStopwords: true, applyTypoTolerance: false },
};

test("a range that ends before it starts keeps the panel from applying", () => {
  const access = { field: "Published", values: [], from: "2026-02-01", to: "2026-01-31" };

  assert.equal(canApply({ ...defaults, assumedAccess: [access] }), false);
  assert.equal(canApply(everything), true);
});

test("applying staged settings searches them from page 1; cancelling changes nothing", () => {
  const staged = { settings: everything, sides: defaultSides(false, true, true) };
  const last = { query: "oak", page: 3, facets: { Kind: ["tools"] }, size: 20 };

  assert.deepEqual(closeSettings(staged, true, last), { ...staged, search: { ...last, page: 1 } });
  assert.equal(closeSettings(staged, false, last), null);
  assert.equal(closeSettings(undefined, true, last), null);
});

test("each non-default setting is one chip, and removing it restores only that setting", () => {
  const chips = settingsChips(everything, defaults, names, true);

  assert.deepEqual(
    chips.map((chip) => chip.label),
    [
      "Language: Deutsch",
      "Variant: B (Titles first)",
      "Contact group: Wood turners",
      "Contact group: Carvers",
      "Member is in role: Staff",
      "Assumed access: Audience = public, trade",
      "Rules off",
      "Typo tolerance off",
    ],
  );
  assert.equal(new Set(chips.map((chip) => chip.key)).size, chips.length);
  assert.deepEqual(chips[0].without, { ...everything, language: null });
  assert.deepEqual(chips[1].without, { ...everything, variant: null });
  assert.deepEqual(chips[2].without, { ...everything, contactGroups: ["Carvers"] });
  assert.deepEqual(chips[4].without, { ...everything, assumed: [] });
  assert.deepEqual(chips[5].without, { ...everything, assumedAccess: [] });
  assert.deepEqual(chips[6].without, { ...everything, steps: { ...everything.steps, applyRules: true } });
  assert.deepEqual(chips[7].without, { ...everything, steps: { ...everything.steps, applyTypoTolerance: true } });
  assert.deepEqual(settingsChips(defaults, defaults, names, true), []);
});

test("typo tolerance on is a chip only when the index has it off, and steps are not chips in Compare", () => {
  const off = defaultSettings(false);
  const forcedOn = { ...off, steps: { ...off.steps, applyTypoTolerance: true } };

  assert.deepEqual(settingsChips(forcedOn, off, names, true).map((chip) => chip.label), ["Typo tolerance on"]);
  assert.deepEqual(settingsChips(everything, defaults, names, false).map((chip) => chip.label).filter((label) => label.endsWith(" off")), []);
});

test("Clear all leaves no filter, sort or setting applied", () => {
  const cleared = clearAll(defaults);

  assert.deepEqual(cleared.selection, {});
  assert.equal(hasDeveloperFilters(cleared.developer), false);
  assert.deepEqual(settingsChips(cleared.settings, defaults, names, true), []);
});

test("a language handed over from Search reports is matched ignoring case and shows as a chip; one the index does not list is dropped", () => {
  const language = handedLanguage("DE", names.languages);

  assert.equal(language, "de");
  assert.deepEqual(settingsChips({ ...defaults, language }, defaults, names, true).map((chip) => chip.label), ["Language: Deutsch"]);
  assert.equal(handedLanguage("fr", names.languages), null);
  assert.equal(handedLanguage(null, names.languages), null);
});

test("a variant handed over from View as variant shows as a chip, the control without a name", () => {
  const label = (key: string) => settingsChips({ ...defaults, variant: { testId: 9, key } }, defaults, names, true)[0].label;

  assert.equal(label("b"), "Variant: B (Titles first)");
  assert.equal(label("control"), "Variant: Control");
});

test("opening Compare gives the right column the Results steps and leaves the left column untuned", () => {
  const sides = defaultSides(false, true, true);
  const steps = { applyRules: false, applySynonyms: true, applyStopwords: false, applyTypoTolerance: true };
  const seeded = seedTuned(sides, steps);

  assert.deepEqual(seeded.baseline, sides.baseline);
  assert.deepEqual(seeded.tuned, { ...sides.tuned, ...steps });
});

test("a column section's change reaches only its column", () => {
  const sides = defaultSides(false, true, true);
  const changed = withSide(sides, "baseline", { applyRules: true, contactGroups: ["Woodturners"] });

  assert.equal(changed.tuned, sides.tuned);
  assert.deepEqual(changed.baseline, { ...sides.baseline, applyRules: true, contactGroups: ["Woodturners"] });
});

test("each column's summary line states what it searches with", () => {
  const { baseline, tuned } = defaultSides(false, true, true);

  assert.equal(columnSummary(baseline, true), "Rules off · Synonyms off · Stopwords off · Typo tolerance off");
  assert.equal(columnSummary(baseline, false), "Rules off · Synonyms off · Stopwords off");
  assert.equal(columnSummary(tuned, true), "As a visitor searches");
  assert.equal(
    columnSummary({ ...tuned, applySynonyms: false, draftWeights: true, contactGroups: [], assumed: [] }, true),
    "Synonyms off · Draft field weights · Own visitor · Own assumed conditions",
  );
});
