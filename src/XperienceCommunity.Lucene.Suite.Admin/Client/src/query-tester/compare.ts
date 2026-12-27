import { hasDeveloperFilters, noDeveloperFilters, toArguments, type DeveloperFilters } from "./filters.ts";
import type { AppliedSynonym, Correction, DidYouMean, Facet, FacetSelection, FiredRule, RemovedStopword, SkippedRule } from "./state";
import type { AccessFilter, AssumedAccess } from "./access";
import { PRESET } from "../rules/conditions.ts";
import { text } from "../text.ts";

/**
 * Why contact groups cannot be picked: Kentico's customer data platform, which replaces contact groups with segments, is on, or the user lacks
 * Contact groups access; undefined when they can be (or are still loading or failed to load, which the caller reports).
 * @param groups The ContactGroups command's answer; undefined while loading, null when loading failed.
 */
export const unavailableGroups = (groups: { readonly allowed: boolean; readonly customerDataPlatform?: boolean } | null | undefined): string | undefined =>
  groups?.customerDataPlatform
    ? text("lucenesuite.client.contactgroups.customerdataplatform")
    : groups && !groups.allowed
      ? text("lucenesuite.client.contactgroups.noaccess")
      : undefined;

export interface Hit {
  readonly itemGuid: string | null;
  readonly score: number;
  readonly fields: Record<string, string[]>;
  readonly pinnedByRuleId?: number | null;
}

export interface SearchResult {
  readonly hits: Hit[];
  readonly totalHits: number;
  readonly facets: Facet[];
  readonly elapsedMilliseconds: number;
  readonly error: string | null;
  readonly rulesFailed: boolean;
  readonly firedRules: FiredRule[];
  /** Rules the search skipped because a custom condition or action could not be evaluated, in evaluation order. */
  readonly skippedRules: SkippedRule[];
  readonly synonymsFailed: boolean;
  readonly appliedSynonyms: AppliedSynonym[];
  readonly stopwordsFailed: boolean;
  readonly removedStopwords: RemovedStopword[];
  readonly typoToleranceFailed: boolean;
  readonly appliedCorrections: Correction[];
  /** True when the search forced typo tolerance on while the index's saved setting has it off. */
  readonly typoTolerancePreview: boolean;
  /** The "Did you mean" correction of this search; null when none was proposed. */
  readonly didYouMean: DidYouMean | null;
  /** True when the "Did you mean" correction could not be computed. */
  readonly didYouMeanFailed: boolean;
  /** True when the viewed test variant's ranking method failed, so the search used the standard ranking. */
  readonly variantRankingFailed?: boolean;
  /** The site's access filters as the search applied them; empty when the index has none. */
  readonly accessFilters?: readonly AccessFilter[];
}

/** A variant of an A/B test the tester searches as, through its stored changes, never assigned or counted. */
export interface ViewedVariant {
  readonly testId: number;
  /** control, b, c or d. */
  readonly key: string;
}

/** The switches that turn each step of a search on or off. */
export interface SearchSteps {
  readonly applyRules: boolean;
  readonly applySynonyms: boolean;
  readonly applyStopwords: boolean;
  /** Search with typo tolerance forced on (true) or off (false), whatever the index has saved. */
  readonly applyTypoTolerance: boolean;
}

/** A condition the simulated visitor is assumed to meet: a rule condition of the same type with equal settings counts as met. */
export interface AssumedCondition {
  /** The condition type's identifier. */
  readonly type: string;
  /** The condition's settings as rules store them; null for a type without settings. */
  readonly properties: Readonly<Record<string, unknown>> | null;
}

/** One column's search settings. */
export interface SideSettings extends SearchSteps {
  /** Contact groups of this column's simulated visitor only; null searches as the visitor both views share. */
  readonly contactGroups: readonly string[] | null;
  /** Conditions this column's simulated visitor is assumed to meet; null assumes what both views share. */
  readonly assumed: readonly AssumedCondition[] | null;
  /** Search with the draft field weights handed over from Index settings instead of the saved ones (Tuned only). */
  readonly draftWeights: boolean;
}

export interface ComparableHit {
  readonly itemGuid: string | null;
}

export type RankChange =
  | { readonly kind: "same" }
  | { readonly kind: "new" }
  | { readonly kind: "up" | "down"; readonly by: number };

export interface ContactGroup {
  readonly name: string;
  readonly displayName: string;
}

/** The settings of both compare columns. */
export interface Sides {
  readonly baseline: SideSettings;
  readonly tuned: SideSettings;
}

/**
 * The starting settings of both columns, each searching as the shared visitor. Tuned searches as a visitor does. Without a draft, Baseline is untuned; with one,
 * Baseline searches as a visitor does too, so the field weights are the only difference.
 * @param draft Whether draft field weights were handed over.
 * @param draftSupported Whether the host's search can use a draft; when not, a draft leaves both columns equal.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const defaultSides = (draft: boolean, draftSupported: boolean, typoTolerance: boolean): Sides => {
  const visitor: SideSettings = { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoTolerance, contactGroups: null, assumed: null, draftWeights: false };
  return {
    baseline: draft ? visitor : { ...visitor, applyRules: false, applySynonyms: false, applyStopwords: false, applyTypoTolerance: false },
    tuned: { ...visitor, draftWeights: draft && draftSupported },
  };
};

/**
 * The Search command arguments of either view. Every switch is sent explicitly, so typo tolerance is forced on or off rather than left to the saved state.
 * @param search The query text, 1-based page, hits per page and facet selection.
 * @param steps Which search steps run.
 * @param contactGroups The code names of the simulated visitor's contact groups; empty for a visitor in none.
 * @param developer The shared developer filters and sort.
 * @param language The code name of the content language searched, as a visitor's page in it searches; null for every language.
 * @param variant The test variant searched as; null searches the index as it is.
 * @param assumed The conditions the simulated visitor is assumed to meet; empty for none.
 * @param assumedAccess The values assumed for the site's access filters; empty keeps the filters' own.
 * @returns The arguments object sent to the server.
 */
export const searchArguments = (
  search: { readonly query: string; readonly page: number; readonly pageSize: number; readonly facets: FacetSelection },
  steps: SearchSteps,
  contactGroups: readonly string[],
  developer: DeveloperFilters = noDeveloperFilters,
  language: string | null = null,
  variant: ViewedVariant | null = null,
  assumed: readonly AssumedCondition[] = [],
  assumedAccess: readonly AssumedAccess[] = [],
) => ({
  query: search.query,
  page: search.page,
  pageSize: search.pageSize,
  facets: search.facets,
  // Sent only when used, so a search without developer filters sends exactly what it did before they existed.
  ...(hasDeveloperFilters(developer) ? toArguments(developer) : {}),
  applyRules: steps.applyRules,
  applySynonyms: steps.applySynonyms,
  applyStopwords: steps.applyStopwords,
  applyTypoTolerance: steps.applyTypoTolerance,
  contactGroups,
  // Sent only when chosen, like the developer filters; absent searches every language.
  ...(language !== null ? { languageName: language } : {}),
  ...(variant !== null ? { testId: variant.testId, variantKey: variant.key } : {}),
  // Sent only when chosen, so a search without them sends exactly what it did before.
  ...(assumed.length > 0 ? { assumedConditions: assumed } : {}),
  ...(assumedAccess.length > 0 ? { assumedAccess } : {}),
});

/**
 * A column's Search command arguments: the first page with the column's own switches.
 * @param query The shared query text.
 * @param selection The shared facet selection.
 * @param pageSize Hits per column.
 * @param settings The column's settings.
 * @param sharedGroups The shared visitor's contact groups, sent unless the column has its own.
 * @param draft The handed-over draft field weights JSON, or null when there is none.
 * @param developer The shared developer filters and sort; both columns send them.
 * @param language The shared content language; both columns search it, null for every language.
 * @param variant The test variant this column searches as; null for the index as it is.
 * @param sharedAssumed The shared visitor's assumed conditions, sent unless the column has its own.
 * @param assumedAccess The values assumed for the site's access filters; both columns send them.
 * @returns The arguments object sent to the server.
 */
export const columnArguments = (
  query: string,
  selection: FacetSelection,
  pageSize: number,
  settings: SideSettings,
  sharedGroups: readonly string[],
  draft: string | null,
  developer: DeveloperFilters = noDeveloperFilters,
  language: string | null = null,
  variant: ViewedVariant | null = null,
  sharedAssumed: readonly AssumedCondition[] = [],
  assumedAccess: readonly AssumedAccess[] = [],
) => ({
  ...searchArguments(
    { query, page: 1, pageSize, facets: selection },
    settings,
    settings.contactGroups ?? sharedGroups,
    developer,
    language,
    variant,
    settings.assumed ?? sharedAssumed,
    assumedAccess,
  ),
  ...draftArgument(settings, draft),
});

/**
 * The draft part of a column's Search arguments.
 * @param settings The column's settings.
 * @param draft The handed-over draft field weights JSON, or null when there is none.
 * @returns `{ draftFieldWeights }` when the column uses the draft, otherwise nothing.
 */
export const draftArgument = (settings: SideSettings, draft: string | null): { draftFieldWeights?: string } =>
  settings.draftWeights && draft !== null ? { draftFieldWeights: draft } : {};

/**
 * Rank of each ItemGuid: the position of its first hit, counting distinct ItemGuids only,
 * so a multilingual index's extra language documents never shift ranks.
 */
const ranks = (hits: readonly ComparableHit[]) => {
  const rank = new Map<string, number>();
  for (const hit of hits) {
    const key = hit.itemGuid?.toLowerCase();
    if (key && !rank.has(key)) {
      rank.set(key, rank.size);
    }
  }
  return rank;
};

/** How each Tuned hit moved against Baseline; later duplicates and hits without an ItemGuid get "same" (no marker). */
export const rankChanges = (baseline: readonly ComparableHit[], tuned: readonly ComparableHit[]): RankChange[] => {
  const before = ranks(baseline);
  const after = ranks(tuned);
  const seen = new Set<string>();
  return tuned.map((hit) => {
    const key = hit.itemGuid?.toLowerCase();
    if (!key || seen.has(key)) {
      return { kind: "same" };
    }
    seen.add(key);
    const was = before.get(key);
    if (was === undefined) {
      return { kind: "new" };
    }
    const delta = was - after.get(key)!;
    return delta === 0 ? { kind: "same" } : { kind: delta > 0 ? "up" : "down", by: Math.abs(delta) };
  });
};

/** Baseline hits whose ItemGuid Tuned did not return (first hit per ItemGuid). */
export const missingFrom = <T extends ComparableHit>(baseline: readonly T[], tuned: readonly ComparableHit[]): T[] => {
  const present = new Set(tuned.map((hit) => hit.itemGuid?.toLowerCase()).filter(Boolean));
  const listed = new Set<string>();
  return baseline.filter((hit) => {
    const key = hit.itemGuid?.toLowerCase();
    if (!key || present.has(key) || listed.has(key)) {
      return false;
    }
    listed.add(key);
    return true;
  });
};

/** How many of the first distinct items the summary checks for an unchanged order. */
const SUMMARY_TOP = 3;

/**
 * One line on how Tuned differs from Baseline, counted per item (ItemGuid), so a multilingual index's language documents
 * count once and hits without an ItemGuid are left out: how many items changed position or are new, how many are new,
 * how many Baseline items Tuned dropped, and whether the first three are unchanged.
 * @param rows How many results each column shows, named in the text ("the top 20").
 * @param column The name of the right column, which made the changes: "Tuned", or a test variant's name.
 * @returns E.g. "Tuned changed 7 of the top 20 · 2 new · 1 dropped · top 3 unchanged"; zero new or dropped counts are left out.
 */
export const compareSummary = (
  baseline: readonly ComparableHit[],
  tuned: readonly ComparableHit[],
  rows: number,
  column: string = text("lucenesuite.client.compare.tuned"),
): string => {
  const before = ranks(baseline);
  const after = ranks(tuned);
  const added = [...after.keys()].filter((key) => !before.has(key)).length;
  const changed = [...after].filter(([key, rank]) => before.get(key) !== rank).length;
  const dropped = [...before.keys()].filter((key) => !after.has(key)).length;
  if (changed === 0 && dropped === 0) {
    return text("lucenesuite.client.compare.summary.none", { rows });
  }
  const top = (rank: Map<string, number>) => [...rank.keys()].slice(0, SUMMARY_TOP).join("\n");
  return [
    text("lucenesuite.client.compare.summary.changed", { column, changed, rows }),
    ...(added > 0 ? [text("lucenesuite.client.compare.summary.new", { added })] : []),
    ...(dropped > 0 ? [text("lucenesuite.client.compare.summary.dropped", { dropped })] : []),
    top(before) === top(after)
      ? text("lucenesuite.client.compare.summary.topunchanged", { top: SUMMARY_TOP })
      : text("lucenesuite.client.compare.summary.topchanged", { top: SUMMARY_TOP }),
  ].join(" · ");
};

/**
 * The chosen contact groups after a group's checkbox changed: added at the end when checked (once), removed when not, the others kept in order.
 * @param chosen The chosen code names.
 * @param name The toggled group's code name.
 * @param checked Whether its checkbox is now checked.
 */
export const toggleGroup = (chosen: readonly string[], name: string, checked: boolean): string[] =>
  checked ? (chosen.includes(name) ? [...chosen] : [...chosen, name]) : chosen.filter((group) => group !== name);

/**
 * The assumed conditions with one more at the end, unless `max` are assumed already.
 * @param assumed The assumed conditions.
 * @param condition The condition to add.
 * @param max The most the server accepts.
 * @returns The new list, or the same list when it is full.
 */
export const addAssumed = (assumed: readonly AssumedCondition[], condition: AssumedCondition, max: number): readonly AssumedCondition[] =>
  assumed.length >= max ? assumed : [...assumed, condition];

/**
 * The tag label of an assumed condition: its type's name, followed by the member roles of a Member is in role condition.
 * @param condition The assumed condition.
 * @param types The condition types with their names; a type no longer listed shows its identifier.
 */
export const assumedLabel = (condition: AssumedCondition, types: readonly { readonly identifier: string; readonly displayName: string }[]) => {
  const name = types.find((type) => type.identifier.toLowerCase() === condition.type.toLowerCase())?.displayName ?? condition.type;
  const roles = condition.properties?.memberRoles;
  return Array.isArray(roles) && roles.length > 0 ? `${name}: ${roles.join(", ")}` : name;
};

/**
 * Who the query tester's visitor is to Kentico's page check, from the assumed member conditions, as the server simulates it: a member in every
 * role an assumed Member is in role condition names, a signed-in member without roles when only Signed-in member is assumed, else anonymous.
 * Searches then show the documents that visitor may see.
 * @param assumed The assumed conditions.
 * @returns The visitor's description, e.g. "Anonymous" or "Member in roles: HR, Billing".
 */
export const simulatedMember = (assumed: readonly AssumedCondition[]): string => {
  const member = [PRESET.signedInMember, PRESET.memberRole].map((type) => type.toLowerCase());
  const conditions = assumed.filter((condition) => member.includes(condition.type.toLowerCase()));
  if (conditions.length === 0) {
    return text("lucenesuite.client.querytester.member.anonymous");
  }

  const roles = [
    ...new Set(
      conditions.flatMap((condition) => {
        const names = condition.properties?.memberRoles;
        return Array.isArray(names) ? names.filter((name): name is string => typeof name === "string" && name.trim() !== "") : [];
      }),
    ),
  ];
  return roles.length === 0
    ? text("lucenesuite.client.querytester.member.signedin")
    : text("lucenesuite.client.querytester.member.roles", { roles: roles.join(", ") });
};

/** The chip label: a contact group's display name, else its code name (a group that is no longer listed). */
export const groupLabel = (name: string, groups: readonly ContactGroup[]) => groups.find((group) => group.name === name)?.displayName ?? name;

/**
 * The Moved cell: visible text plus the hidden text a screen reader gets instead of the arrow or dash.
 * @param change How the document moved.
 * @param againstControl True when the left column is a test's control, so a new document is "Not in the control" rather than "Not in Baseline".
 */
export const markerLabel = (change: RankChange, againstControl = false): { text: string; hidden: string } => {
  switch (change.kind) {
    case "up":
      return { text: String(change.by), hidden: text("lucenesuite.client.compare.moved.up", { count: change.by }) };
    case "down":
      return { text: String(change.by), hidden: text("lucenesuite.client.compare.moved.down", { count: change.by }) };
    case "new":
      return {
        text: text("lucenesuite.client.compare.moved.new"),
        hidden: againstControl ? text("lucenesuite.client.compare.moved.new.control") : text("lucenesuite.client.compare.moved.new.hidden"),
      };
    default:
      return { text: "—", hidden: text("lucenesuite.client.compare.moved.same") };
  }
};
