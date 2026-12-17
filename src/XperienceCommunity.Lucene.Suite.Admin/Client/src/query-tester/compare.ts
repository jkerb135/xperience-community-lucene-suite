import { hasDeveloperFilters, noDeveloperFilters, toArguments, type DeveloperFilters } from "./filters.ts";
import type { AppliedSynonym, Correction, DidYouMean, Facet, FacetSelection, FiredRule, RemovedStopword } from "./state";

/** Shown where contact groups would be picked while Kentico's customer data platform, which replaces contact groups with segments, is on. */
export const CUSTOMER_DATA_PLATFORM_GROUPS = "Contact groups aren't available while Kentico's customer data platform is on.";

/**
 * Help for typing a context by hand: why contact groups cannot be picked, then `help`.
 * @param groups The ContactGroups command's answer; undefined while loading, null when loading failed.
 * @param help The context format help that always follows.
 */
export const typedContextHelp = (groups: { readonly allowed: boolean; readonly customerDataPlatform?: boolean } | null | undefined, help: string) =>
  groups?.customerDataPlatform
    ? `${CUSTOMER_DATA_PLATFORM_GROUPS} ${help}`
    : groups && !groups.allowed
      ? `You need Contact groups access to pick groups. ${help}`
      : help;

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
}

/** One column's search settings. */
export interface SideSettings {
  readonly applyRules: boolean;
  readonly applySynonyms: boolean;
  readonly applyStopwords: boolean;
  /** Search with typo tolerance forced on (true) or off (false) for this column only. */
  readonly applyTypoTolerance: boolean;
  readonly contexts: readonly string[];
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

/**
 * The starting settings of both columns. Tuned searches as a visitor does. Without a draft, Baseline is untuned; with one,
 * Baseline searches as a visitor does too, so the field weights are the only difference.
 * @param draft Whether draft field weights were handed over.
 * @param draftSupported Whether the host's search can use a draft; when not, a draft leaves both columns equal.
 * @param typoTolerance Whether typo tolerance is on for the index as saved.
 */
export const defaultSides = (draft: boolean, draftSupported: boolean, typoTolerance: boolean): { baseline: SideSettings; tuned: SideSettings } => {
  const visitor: SideSettings = { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoTolerance, contexts: [], draftWeights: false };
  return {
    baseline: draft ? visitor : { ...visitor, applyRules: false, applySynonyms: false, applyStopwords: false, applyTypoTolerance: false },
    tuned: { ...visitor, draftWeights: draft && draftSupported },
  };
};

/**
 * A column's Search command arguments. Every switch is sent explicitly, so typo tolerance is forced on or off rather than left to the saved state.
 * @param query The shared query text.
 * @param selection The shared facet selection.
 * @param pageSize Hits per column.
 * @param settings The column's settings.
 * @param draft The handed-over draft field weights JSON, or null when there is none.
 * @param developer The shared developer filters and sort; both columns send them.
 * @returns The arguments object sent to the server.
 */
export const columnArguments = (
  query: string,
  selection: FacetSelection,
  pageSize: number,
  settings: SideSettings,
  draft: string | null,
  developer: DeveloperFilters = noDeveloperFilters,
) => ({
  query,
  page: 1,
  pageSize,
  facets: selection,
  // Sent only when used, so a search without developer filters sends exactly what it did before they existed.
  ...(hasDeveloperFilters(developer) ? toArguments(developer) : {}),
  applyRules: settings.applyRules,
  applySynonyms: settings.applySynonyms,
  applyStopwords: settings.applyStopwords,
  applyTypoTolerance: settings.applyTypoTolerance,
  contexts: settings.contexts,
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

/** Adds a free-text context; contexts match exactly on the server, so duplicates are compared as typed. */
export const addContext = (contexts: readonly string[], text: string, max: number, maxLength: number): { contexts: string[] } | { error: string } => {
  const context = text.trim();
  if (!context) {
    return { error: "Type a context to add." };
  }
  if (context.length > maxLength) {
    return { error: `At most ${maxLength} characters.` };
  }
  if (contexts.includes(context)) {
    return { error: `"${context}" is already a context.` };
  }
  if (contexts.length >= max) {
    return { error: `At most ${max} contexts.` };
  }
  return { contexts: [...contexts, context] };
};

/** Free-text contexts plus the chosen contact groups (by code name), without duplicates, in a stable order. */
export const withGroups = (contexts: readonly string[], groups: readonly ContactGroup[], chosen: readonly string[]): string[] => {
  const groupNames = new Set(groups.map((group) => group.name));
  return [...contexts.filter((context) => !groupNames.has(context)), ...chosen];
};

/** The chip label: a contact group's display name, else the context as typed. */
export const contextLabel = (context: string, groups: readonly ContactGroup[]) =>
  groups.find((group) => group.name === context)?.displayName ?? context;

/** The Moved cell: visible text plus the hidden text a screen reader gets instead of the arrow or dash. */
export const markerLabel = (change: RankChange): { text: string; hidden: string } => {
  switch (change.kind) {
    case "up":
    case "down":
      return { text: String(change.by), hidden: `${change.by} ${change.by === 1 ? "place" : "places"} ${change.kind}` };
    case "new":
      return { text: "New", hidden: "Not in Baseline" };
    default:
      return { text: "—", hidden: "Unchanged" };
  }
};
