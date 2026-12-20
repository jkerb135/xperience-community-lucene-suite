import { MAX_CONDITION_LENGTH, isConditionText } from "../reports/handoff.ts";
import { text } from "../text.ts";

export interface FacetValue {
  readonly label: string;
  readonly count: number;
}

export interface Facet {
  readonly dimension: string;
  readonly values: readonly FacetValue[];
}

export type FacetSelection = Readonly<Record<string, readonly string[]>>;

/** Returned facets plus every selected value the server left out (top-N cut, zero hits, error), with count 0. */
export const mergeSelectedIntoFacets = (returned: readonly Facet[], selected: FacetSelection): Facet[] => {
  const zero = (labels: readonly string[]) => labels.map((label) => ({ label, count: 0 }));
  const merged = returned.map((facet) => {
    const missing = (selected[facet.dimension] ?? []).filter((label) => !facet.values.some((v) => v.label === label));
    return missing.length > 0 ? { ...facet, values: [...facet.values, ...zero(missing)] } : facet;
  });
  for (const [dimension, labels] of Object.entries(selected)) {
    if (labels.length > 0 && !returned.some((facet) => facet.dimension === dimension)) {
      merged.push({ dimension, values: zero(labels) });
    }
  }
  return merged;
};

export const toggleSelection = (selection: FacetSelection, dimension: string, label: string, checked: boolean): FacetSelection => {
  const values = (selection[dimension] ?? []).filter((v) => v !== label);
  const next: Record<string, readonly string[]> = { ...selection, [dimension]: checked ? [...values, label] : values };
  if (next[dimension].length === 0) {
    delete next[dimension];
  }
  return next;
};

/** The first `limit` values, plus any selected value beyond them so a ticked box never hides behind "Show more". */
export const visibleValues = (values: readonly FacetValue[], selected: readonly string[], expanded: boolean, limit: number) =>
  expanded ? values : values.filter((value, i) => i < limit || selected.includes(value.label));

/** "CoffeeProcessing" → "Coffee processing"; all-caps words such as "SKU" keep their case. */
export const humanizeFieldName = (name: string) => {
  const words = name
    .replace(/[_-]+/g, " ")
    .replace(/([a-z\d])([A-Z])/g, "$1 $2")
    .replace(/([A-Z]+)([A-Z][a-z])/g, "$1 $2")
    .trim()
    .split(/\s+/)
    .map((word) => (word.length > 1 && word === word.toUpperCase() ? word : word.toLowerCase()))
    .join(" ");
  return words.charAt(0).toUpperCase() + words.slice(1);
};

/** Each call aborts the previous request; `latest` is false once a newer call has started. A throw resolves as `value: undefined`. */
export const latestRequest = () => {
  let current: AbortController | undefined;
  return async <T>(send: (abort: AbortController) => Promise<T | undefined>): Promise<{ readonly latest: boolean; readonly value: T | undefined }> => {
    current?.abort();
    const mine = new AbortController();
    current = mine;
    let value: T | undefined;
    try {
      value = await send(mine);
    } catch {
      value = undefined;
    }
    return { latest: mine === current, value };
  };
};

export type PrimaryAction = "pin" | "boost" | "hide" | "data";

export interface FiredRule {
  readonly ruleId: number;
  readonly name: string | null;
  readonly editUrl: string | null;
  readonly userData: unknown;
  /** Action summary, e.g. "2 pins, 1 boost"; null for a rule deleted since. */
  readonly actions?: string | null;
  readonly primaryAction?: PrimaryAction | null;
}

export interface PinnableHit {
  readonly pinnedByRuleId?: number | null;
}

const ruleName = (rule: Pick<FiredRule, "ruleId" | "name"> | undefined, ruleId: number) => rule?.name ?? text("lucenesuite.client.querytester.rule", { id: ruleId });

/**
 * The rule's edit link inside the admin: the server's path is relative to the admin root, so the root is taken
 * from the current page's path (everything before the link's first segment).
 */
export const adminHref = (editUrl: string, currentPath: string) => {
  const firstSegment = editUrl.split("/").slice(0, 2).join("/") + "/";
  const at = currentPath.indexOf(firstSegment);
  return (at > 0 ? currentPath.slice(0, at) : "") + editUrl;
};

const CHIP_ICON = { pin: "xp-pin", boost: "xp-arrow-up", hide: "xp-eye-slash", data: "xp-database" } as const;

/** Icon of a fired-rule chip: what the rule mainly does. */
export const chipIcon = (primaryAction: PrimaryAction | null | undefined) => CHIP_ICON[primaryAction ?? "data"];

/** Fired rules as the query tester lists them; a rule deleted since has no name, link or summary. */
export const firedRuleRows = (rules: readonly FiredRule[], currentPath: string) =>
  rules.map((rule) => ({
    ruleId: rule.ruleId,
    label: ruleName(rule, rule.ruleId),
    href: rule.name !== null && rule.editUrl ? adminHref(rule.editUrl, currentPath) : null,
    userData: rule.userData === null || rule.userData === undefined ? null : JSON.stringify(rule.userData, null, 2),
    summary: rule.actions ?? null,
    icon: chipIcon(rule.primaryAction),
  }));

/** Why a search skipped a rule: its custom type is missing, its settings are unreadable, its code failed or ran out of time. */
export type SkipReason = "unregistered" | "invalidproperties" | "failed" | "timeout";

export interface SkippedRule {
  readonly ruleId: number;
  readonly name: string | null;
  readonly editUrl: string | null;
  /** Identifier of the condition or action type that caused the skip. */
  readonly type: string;
  readonly reason: SkipReason;
}

/** Why a rule was skipped, as the query tester explains it. */
export const skipReason = (reason: SkipReason): string => {
  switch (reason) {
    case "unregistered":
      return text("lucenesuite.client.querytester.skipped.unregistered");
    case "invalidproperties":
      return text("lucenesuite.client.querytester.skipped.invalidproperties");
    case "failed":
      return text("lucenesuite.client.querytester.skipped.failed");
    case "timeout":
      return text("lucenesuite.client.querytester.skipped.timeout");
  }
};

/** Skipped rules as the query tester lists them, each with its reason and type; a rule deleted since has no name or link. */
export const skippedRuleRows = (rules: readonly SkippedRule[], currentPath: string) =>
  rules.map((rule) => ({
    ruleId: rule.ruleId,
    label: ruleName(rule, rule.ruleId),
    href: rule.name !== null && rule.editUrl ? adminHref(rule.editUrl, currentPath) : null,
    detail: text("lucenesuite.client.querytester.skipped.detail", { reason: skipReason(rule.reason), type: rule.type }),
  }));

export interface AppliedSynonym {
  readonly synonymId: number;
  readonly term: string;
  readonly replacement: string;
  readonly editUrl: string | null;
}

/** Applied synonyms as the query tester lists them; a synonym deleted since has no link. */
export const appliedSynonymRows = (synonyms: readonly AppliedSynonym[], currentPath: string) =>
  synonyms.map((synonym, index) => ({
    key: `${synonym.synonymId}-${index}`,
    label: `${synonym.term} → ${synonym.replacement}`,
    href: synonym.editUrl ? adminHref(synonym.editUrl, currentPath) : null,
  }));

/** A stopword removed from the search, with the enabled set that removed it (null when that set no longer exists). */
export interface RemovedStopword {
  readonly word: string;
  readonly setName: string | null;
  readonly editUrl: string | null;
}

/**
 * Removed stopwords as the query tester lists them: a link to the removing set's edit page, or a plain word when the set is gone.
 * @param words Removed words in query order.
 * @param currentPath The current admin path, which supplies the admin root of the links.
 * @returns One row per word, with its link (or null) and the link's accessible name.
 */
export const removedStopwordRows = (words: readonly RemovedStopword[], currentPath: string) =>
  words.map((removed, index) => ({
    key: `${removed.word}-${index}`,
    label: removed.word,
    href: removed.editUrl && removed.setName !== null ? adminHref(removed.editUrl, currentPath) : null,
    accessibleName:
      removed.setName !== null
        ? text("lucenesuite.client.querytester.stopword.set", { word: removed.word, set: removed.setName })
        : text("lucenesuite.client.querytester.stopword", { word: removed.word }),
  }));

/** A typo correction the search made: the word as typed and the index term it was replaced with. */
export interface Correction {
  readonly word: string;
  readonly correction: string;
}

/**
 * Typo corrections as the query tester lists them, "typed → corrected".
 * @param corrections Corrections in query order.
 * @returns One row per correction, with a key unique within the list and its label.
 */
export const correctionRows = (corrections: readonly Correction[]) =>
  corrections.map((correction, index) => ({
    key: `${correction.word}-${index}`,
    label: `${correction.word} → ${correction.correction}`,
  }));

/** The steps of a search that the query tester reports on. */
export type StepId = "synonyms" | "stopwords" | "rules" | "corrections" | "access";

/** What one step did in a search: not run because its switch is off, failed, or ran and changed `count` things. */
export interface TraceStep {
  readonly id: StepId;
  readonly state: "off" | "failed" | "ran";
  /** Synonyms applied, words removed, rules fired, words corrected or access filters applied; 0 unless the step ran. */
  readonly count: number;
}

/** The warning for a step that failed: the search ran without it, or showed nothing when an access filter failed. */
export const stepFailed = (id: StepId): string => {
  switch (id) {
    case "synonyms":
      return text("lucenesuite.client.querytester.failed.synonyms");
    case "stopwords":
      return text("lucenesuite.client.querytester.failed.stopwords");
    case "rules":
      return text("lucenesuite.client.querytester.failed.rules");
    case "corrections":
      return text("lucenesuite.client.querytester.failed.corrections");
    case "access":
      return text("lucenesuite.client.querytester.failed.access");
  }
};

/**
 * What each step of a search did, in the order the server runs them.
 * @param result The search's answer.
 * @param ran The switches the search was sent with, which can differ from those on screen while a newer search runs.
 * @returns One entry per step; "off" wins over "failed", since a step that is off never runs. The access step, which no switch turns off, is there only
 * when the index has access filters.
 */
export const traceSteps = (
  result: {
    readonly synonymsFailed: boolean;
    readonly appliedSynonyms: readonly unknown[];
    readonly stopwordsFailed: boolean;
    readonly removedStopwords: readonly unknown[];
    readonly rulesFailed: boolean;
    readonly firedRules: readonly unknown[];
    readonly typoToleranceFailed: boolean;
    readonly appliedCorrections: readonly unknown[];
    readonly accessFilters?: readonly { readonly status: string }[];
  },
  ran: { readonly applySynonyms: boolean; readonly applyStopwords: boolean; readonly applyRules: boolean; readonly applyTypoTolerance: boolean },
): TraceStep[] => {
  const step = (id: StepId, on: boolean, failed: boolean, changes: readonly unknown[]): TraceStep => {
    const state = !on ? "off" : failed ? "failed" : "ran";
    return { id, state, count: state === "ran" ? changes.length : 0 };
  };
  const access = result.accessFilters ?? [];
  return [
    step("synonyms", ran.applySynonyms, result.synonymsFailed, result.appliedSynonyms),
    step("stopwords", ran.applyStopwords, result.stopwordsFailed, result.removedStopwords),
    step("rules", ran.applyRules, result.rulesFailed, result.firedRules),
    step("corrections", ran.applyTypoTolerance, result.typoToleranceFailed, result.appliedCorrections),
    ...(access.length > 0 ? [step("access", true, access.some((filter) => filter.status !== "applied"), access)] : []),
  ];
};

/** The name of a search step, as its trace button reads it. */
export const stepLabel = (id: StepId): string => {
  switch (id) {
    case "synonyms":
      return text("lucenesuite.client.querytester.step.synonyms");
    case "stopwords":
      return text("lucenesuite.client.querytester.step.stopwords");
    case "rules":
      return text("lucenesuite.client.querytester.step.rules");
    case "corrections":
      return text("lucenesuite.client.querytester.step.corrections");
    case "access":
      return text("lucenesuite.client.querytester.step.access");
  }
};

/** A step as its button reads: "Rules: 2", "Rules: 0", "Rules: off" or "Rules: failed". */
export const stepText = ({ id, state, count }: TraceStep) =>
  state === "ran"
    ? text("lucenesuite.client.querytester.step.count", { step: stepLabel(id), number: count })
    : state === "off"
      ? text("lucenesuite.client.querytester.step.off", { step: stepLabel(id) })
      : text("lucenesuite.client.querytester.step.failed", { step: stepLabel(id) });

/** A "Did you mean" correction of a search: the corrected query text and where it came from. */
export interface DidYouMean {
  readonly text: string;
  readonly source: "popularSearch" | "indexTerms";
}

/** What the tester shows under a result's summary: nothing, the failure warning, or the suggestion with its source. */
export type DidYouMeanLine =
  | { readonly kind: "none" }
  | { readonly kind: "failed" }
  | { readonly kind: "shown"; readonly text: string; readonly source: string };

/** Where a suggestion came from, as the line names it; empty for a source this client does not know. */
const didYouMeanSource = (source: DidYouMean["source"]): string =>
  source === "popularSearch"
    ? text("lucenesuite.client.querytester.didyoumean.popular")
    : source === "indexTerms"
      ? text("lucenesuite.client.querytester.didyoumean.terms")
      : "";

/**
 * The "Did you mean" line of a search result.
 * @param result The result's suggestion and failure flag; an older server that sends neither gives "none".
 * @returns "failed" when the suggestion could not be computed, "shown" with the text and its source label when there is one, else "none".
 */
export const didYouMeanLine = (result: { readonly didYouMean?: DidYouMean | null; readonly didYouMeanFailed?: boolean }): DidYouMeanLine =>
  result.didYouMeanFailed
    ? { kind: "failed" }
    : result.didYouMean
      ? { kind: "shown", text: result.didYouMean.text, source: didYouMeanSource(result.didYouMean.source) }
      : { kind: "none" };

/** Name of the rule that pinned the hit, or null for an organic hit. */
export const pinningRuleName = (hit: PinnableHit, rules: readonly FiredRule[]) =>
  hit.pinnedByRuleId === null || hit.pinnedByRuleId === undefined
    ? null
    : ruleName(rules.find((rule) => rule.ruleId === hit.pinnedByRuleId), hit.pinnedByRuleId);

/** 1-based position of the index-th hit on a page. */
export const position = (page: number, pageSize: number, index: number) => (page - 1) * pageSize + index + 1;

/** A score bar's share of the page's top score; 0 (empty bar) for non-finite or non-positive values. */
export const scoreRatio = (score: number, top: number) =>
  Number.isFinite(score) && Number.isFinite(top) && score > 0 && top > 0 ? Math.min(1, score / top) : 0;

/** Why a tester action that needs the searched query is unavailable for a blank one. */
const noQuery = () => text("lucenesuite.client.querytester.noquery");

/**
 * Why "Pin for this query" and "Hide for this query" are unavailable for a hit, or null. The query becomes the new rule's
 * condition, so it must be one a condition can hold; without one the pin or hide would apply to every search.
 * @param itemGuid The hit's ItemGuid; null when the index does not store one.
 * @param query The query the hit was found with.
 */
export const pinHideReason = (itemGuid: string | null, query: string, canManageRules: boolean): string | null => {
  const trimmed = query.trim();
  return itemGuid === null
    ? text("lucenesuite.client.querytester.noitemguid")
    : !canManageRules
      ? text("lucenesuite.client.common.requires.managerules")
      : trimmed === ""
        ? noQuery()
        : !isConditionText(trimmed)
          ? text("lucenesuite.client.querytester.querytoolong", { max: MAX_CONDITION_LENGTH })
          : null;
};

/**
 * Why Create rule or Add synonym is unavailable for the searched query, or null.
 * @param permission The Site search permission the action needs.
 */
export const queryActionReason = (query: string, allowed: boolean, permission: "rules" | "synonyms"): string | null =>
  !allowed
    ? permission === "rules"
      ? text("lucenesuite.client.common.requires.managerules")
      : text("lucenesuite.client.common.requires.managesynonyms")
    : query.trim() === ""
      ? noQuery()
      : null;

/**
 * A result's relevance score as the editor's admin locale writes it, with four decimals, as in "1.2346" or "1,2346".
 * @param score The score Lucene gave the result.
 * @param locale The admin's formatting culture; undefined uses the browser's.
 */
export const formatScore = (score: number, locale: string | undefined): string =>
  new Intl.NumberFormat(locale, { minimumFractionDigits: 4, maximumFractionDigits: 4, useGrouping: false }).format(score);

/**
 * How long a search took, in milliseconds with one decimal, as in "12.5 ms" or "12,5 ms".
 * @param ms The elapsed milliseconds.
 * @param locale The admin's formatting culture; undefined uses the browser's.
 */
export const formatElapsed = (ms: number, locale: string | undefined): string =>
  `${new Intl.NumberFormat(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(ms)} ms`;
