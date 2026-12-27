import { assumedLabel, groupLabel, type AssumedCondition, type ContactGroup, type SearchSteps, type SideSettings, type Sides, type ViewedVariant } from "./compare.ts";
import { accessError, accessLabel, cleanAccess, type AssumedAccess } from "./access.ts";
import { noDeveloperFilters, searchAfterFilterChange, type DeveloperFilters } from "./filters.ts";
import type { FacetSelection } from "./state";
import type { LanguageChoice } from "../reports/report";
import { CONTROL, keyLabel } from "../tests/variants.ts";
import { text } from "../text.ts";

/** Who and how both views search: set in the Search settings panel, shown as chips while not the default. */
export interface SearchSettings {
  /** Contact groups of the simulated visitor; empty for a visitor in none. */
  readonly contactGroups: readonly string[];
  /** Conditions the simulated visitor is assumed to meet; empty for none. */
  readonly assumed: readonly AssumedCondition[];
  /** Values assumed for the fields of the site's access filters; empty keeps the filters' own. */
  readonly assumedAccess: readonly AssumedAccess[];
  /** The content language searched; null for every language. */
  readonly language: string | null;
  /** The test variant searched as; null for the index as it is. */
  readonly variant: ViewedVariant | null;
  /** The Results view's search steps; Compare's columns have their own. */
  readonly steps: SearchSteps;
}

/** What the Search settings panel edits: the shared settings and both Compare columns' settings. */
export interface SettingsDraft {
  readonly settings: SearchSettings;
  readonly sides: Sides;
}

/** The names a settings chip shows instead of code names. */
export interface ChipNames {
  /** The index's languages with their display names. */
  readonly languages: readonly LanguageChoice[];
  /** The variants of the offered test; empty when none is offered. */
  readonly variants: readonly { readonly key: string; readonly name: string }[];
  /** The site's contact groups, as far as loaded. */
  readonly groups: readonly ContactGroup[];
  /** The condition types, as far as loaded. */
  readonly types: readonly { readonly identifier: string; readonly displayName: string }[];
}

/** One applied setting as a chip: its label and the settings with it reset to its default. */
export interface SettingsChip {
  /** Unique among the chips. */
  readonly key: string;
  readonly label: string;
  /** The settings with this one back at its default. */
  readonly without: SearchSettings;
}

/**
 * The steps a visitor's search runs: rules, synonyms and stopwords, with typo tolerance as the index has saved it.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const visitorSteps = (typoTolerance: boolean): SearchSteps => ({ applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoTolerance });

/**
 * The settings a page starts with and Clear all returns to: an anonymous visitor in no contact group, every language, no variant, the visitor's steps.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const defaultSettings = (typoTolerance: boolean): SearchSettings => ({
  contactGroups: [],
  assumed: [],
  assumedAccess: [],
  language: null,
  variant: null,
  steps: visitorSteps(typoTolerance),
});

/**
 * The language a Search reports handoff names, if the index lists it (compared ignoring case).
 * @param handed The handed language code name; null or undefined when none was handed.
 * @param languages The index's languages.
 * @returns The listed code name, or null to search every language.
 */
export const handedLanguage = (handed: string | null | undefined, languages: readonly LanguageChoice[]): string | null =>
  languages.find((choice) => choice.name.toLowerCase() === handed?.toLowerCase())?.name ?? null;

/**
 * Each step that differs from how a visitor searches, with its chip label: "Rules off", or "Typo tolerance on" when the index has it off.
 * @param steps The steps searched with.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const changedSteps = (steps: SearchSteps, typoTolerance: boolean): { readonly step: keyof SearchSteps; readonly label: string }[] => {
  const changed: { step: keyof SearchSteps; label: string }[] = [];
  if (!steps.applyRules) {
    changed.push({ step: "applyRules", label: text("lucenesuite.client.querytester.step.rules.off") });
  }
  if (!steps.applySynonyms) {
    changed.push({ step: "applySynonyms", label: text("lucenesuite.client.querytester.step.synonyms.off") });
  }
  if (!steps.applyStopwords) {
    changed.push({ step: "applyStopwords", label: text("lucenesuite.client.querytester.step.stopwords.off") });
  }
  if (steps.applyTypoTolerance !== typoTolerance) {
    changed.push({
      step: "applyTypoTolerance",
      label: steps.applyTypoTolerance ? text("lucenesuite.client.querytester.step.typotolerance.on") : text("lucenesuite.client.querytester.step.typotolerance.off"),
    });
  }
  return changed;
};

/**
 * One chip per setting that is not the default, in panel order: language, variant, each contact group, each assumed condition, each field with assumed access values, then each changed step.
 * @param settings The applied settings.
 * @param defaults The default settings, which removing a chip returns that setting to.
 * @param names The display names the labels use.
 * @param withSteps False in Compare, whose columns search with their own steps.
 */
export const settingsChips = (settings: SearchSettings, defaults: SearchSettings, names: ChipNames, withSteps: boolean): SettingsChip[] => {
  const chips: SettingsChip[] = [];
  if (settings.language !== null) {
    const language = names.languages.find((choice) => choice.name === settings.language)?.displayName ?? settings.language;
    chips.push({ key: "language", label: text("lucenesuite.client.querytester.chip.language", { language }), without: { ...settings, language: defaults.language } });
  }
  if (settings.variant !== null) {
    const { key } = settings.variant;
    const name = names.variants.find((choice) => choice.key === key)?.name ?? "";
    chips.push({
      key: "variant",
      label:
        key === CONTROL || name === ""
          ? text("lucenesuite.client.querytester.chip.variant.key", { key: keyLabel(key) })
          : text("lucenesuite.client.querytester.chip.variant", { key: keyLabel(key), name }),
      without: { ...settings, variant: defaults.variant },
    });
  }
  for (const group of settings.contactGroups) {
    chips.push({
      key: `group\u0000${group}`,
      label: text("lucenesuite.client.querytester.chip.group", { group: groupLabel(group, names.groups) }),
      without: { ...settings, contactGroups: settings.contactGroups.filter((name) => name !== group) },
    });
  }
  settings.assumed.forEach((condition, index) =>
    chips.push({
      key: `assumed\u0000${index}`,
      label: assumedLabel(condition, names.types),
      without: { ...settings, assumed: settings.assumed.filter((_, i) => i !== index) },
    }),
  );
  for (const access of settings.assumedAccess) {
    chips.push({
      key: `access\u0000${access.field}`,
      label: accessLabel(access),
      without: { ...settings, assumedAccess: settings.assumedAccess.filter((other) => other !== access) },
    });
  }
  if (withSteps) {
    for (const { step, label } of changedSteps(settings.steps, defaults.steps.applyTypoTolerance)) {
      chips.push({ key: step, label, without: { ...settings, steps: { ...settings.steps, [step]: defaults.steps[step] } } });
    }
  }
  return chips;
};

/** Whether the staged settings can be applied: no assumed access value is one the server refuses. */
export const canApply = (settings: SearchSettings): boolean => settings.assumedAccess.every((access) => accessError(access) === undefined);

/**
 * What closing the Search settings panel does: Apply takes the staged settings and columns and searches again from page 1; Cancel, Escape and × change nothing.
 * @param draft The staged edits; undefined when the panel was not open.
 * @param apply True for Apply.
 * @param last The search on screen (query, page, facets, size).
 * @returns The new settings, columns and search, or null when nothing changes.
 */
export const closeSettings = <T extends { readonly page: number }>(draft: SettingsDraft | undefined, apply: boolean, last: T): (SettingsDraft & { readonly search: T }) | null =>
  apply && draft ? { ...draft, settings: { ...draft.settings, assumedAccess: cleanAccess(draft.settings.assumedAccess) }, search: searchAfterFilterChange(last) } : null;

/**
 * What Clear all leaves: no facet value, developer filter or sort, and the default settings.
 * @param defaults The default settings.
 */
export const clearAll = (defaults: SearchSettings): { readonly selection: FacetSelection; readonly developer: DeveloperFilters; readonly settings: SearchSettings } => ({
  selection: {},
  developer: noDeveloperFilters,
  settings: defaults,
});

/**
 * The Compare columns after Compare opens: the right column takes the Results view's steps, so it searches as the Results view was tuned; the left column stays as it was.
 * @param sides Both columns' settings.
 * @param steps The Results view's steps.
 */
export const seedTuned = (sides: Sides, steps: SearchSteps): Sides => ({
  ...sides,
  tuned: {
    ...sides.tuned,
    applyRules: steps.applyRules,
    applySynonyms: steps.applySynonyms,
    applyStopwords: steps.applyStopwords,
    applyTypoTolerance: steps.applyTypoTolerance,
  },
});

/**
 * Both columns with one column's settings changed; the other column keeps its settings object, so it is not searched again.
 * @param sides Both columns' settings.
 * @param side The column to change.
 * @param change The settings to change.
 */
export const withSide = (sides: Sides, side: keyof Sides, change: Partial<SideSettings>): Sides => ({ ...sides, [side]: { ...sides[side], ...change } });

/**
 * The line under a Compare column's heading stating what it searches with, e.g. "Rules off · Synonyms off · Own visitor", or "As a visitor searches" when nothing differs.
 * @param settings The column's settings.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const columnSummary = (settings: SideSettings, typoTolerance: boolean): string => {
  const parts = [
    ...changedSteps(settings, typoTolerance).map((change) => change.label),
    ...(settings.draftWeights ? [text("lucenesuite.client.compare.draft")] : []),
    ...(settings.contactGroups !== null ? [text("lucenesuite.client.compare.column.ownvisitor")] : []),
    ...(settings.assumed !== null ? [text("lucenesuite.client.compare.column.ownassumed")] : []),
  ];
  return parts.length === 0 ? text("lucenesuite.client.compare.column.visitor") : parts.join(" · ");
};
