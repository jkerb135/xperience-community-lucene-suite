import { formatRate } from "../reports/report.ts";
import { formatCount, text } from "../text.ts";
import { CONTROL, keyLabel } from "./variants.ts";

/** A rate's verdict against the control (TestResultsComparison.Verdict). */
export type Verdict = "notEnoughData" | "tooFewEvents" | "notSignificant" | "higher" | "lower";

/** One rate of a variant against the control's. */
export interface Comparison {
  /** The variant's rate minus the control's, in percentage points; null when either has no searches. */
  readonly differencePoints: number | null;
  readonly verdict: Verdict;
}

/** One variant of the report (TestResultsVariant). */
export interface ResultsVariant {
  readonly key: string;
  /** Null when the variant is no longer in the test. */
  readonly name: string | null;
  readonly searches: number;
  readonly sessionDays: number;
  readonly clickThroughRate: number | null;
  readonly noResultRate: number | null;
  readonly conversionRate: number | null;
  readonly averageClickPosition: number | null;
  /** Null for the control. */
  readonly clickThrough: Comparison | null;
  readonly noResult: Comparison | null;
  readonly conversion: Comparison | null;
  /** The Apply dialog's lines, one per change against the index now. */
  readonly changes: readonly string[];
  readonly changesSettings: boolean;
  readonly changesRules: boolean;
}

/** The Results page's report (TestResultsReport). */
export interface ResultsReport {
  readonly missing: boolean;
  readonly status: "Draft" | "Running" | "Stopped" | "Applied" | "";
  readonly name: string;
  readonly version: string | null;
  readonly startDay: string | null;
  readonly endDay: string | null;
  readonly days: number;
  readonly fullDays: number;
  readonly appliedKey: string | null;
  readonly appliedName: string | null;
  /** The last counted UTC day; null before the first day is counted. */
  readonly countsUpTo: string | null;
  readonly counted: number;
  readonly total: number;
  readonly cookieLevel: string;
  readonly minSearches: number;
  readonly minFullDays: number;
  readonly warnings: readonly string[];
  readonly variants: readonly ResultsVariant[];
}

/** The tested rates, in the table's order. */
export type RateMetric = "clickThrough" | "noResult" | "conversion";

/** What the user may do, as the page's client properties say. */
export interface ResultsPermissions {
  readonly canManageTests: boolean;
  readonly canManageIndexSettings: boolean;
  readonly canManageRules: boolean;
}

/**
 * A verdict as the comparison table words it.
 * @param metric The rate it is about; "too few events" names the rate's event.
 * @param verdict The verdict.
 */
export const verdictText = (metric: RateMetric, verdict: Verdict): string => {
  switch (verdict) {
    case "tooFewEvents":
      return metric === "clickThrough"
        ? text("lucenesuite.client.tests.results.verdict.fewclicks")
        : metric === "conversion"
          ? text("lucenesuite.client.tests.results.verdict.fewconversions")
          : text("lucenesuite.client.tests.results.verdict.fewnoresults");
    case "notSignificant":
      return text("lucenesuite.client.tests.results.verdict.notsignificant");
    case "higher":
      return text("lucenesuite.client.tests.results.verdict.higher");
    case "lower":
      return text("lucenesuite.client.tests.results.verdict.lower");
    default:
      return text("lucenesuite.client.tests.results.verdict.notenoughdata");
  }
};

/**
 * Whether a significant difference is good or bad for the metric: higher click-through and conversion are good, a higher no-result rate is bad.
 * @returns "good" or "bad" for a significant verdict; null for every other verdict, which is shown as neutral text.
 */
export const verdictTone = (metric: RateMetric, verdict: Verdict): "good" | "bad" | null =>
  verdict === "higher" ? (metric === "noResult" ? "bad" : "good") : verdict === "lower" ? (metric === "noResult" ? "good" : "bad") : null;

/** A variant as the report names it: "Control", "Variant B "Lighter synonyms"", or "Variant B (removed)" for one no longer in the test. */
export const variantName = (key: string, name: string | null): string =>
  key === CONTROL
    ? keyLabel(key)
    : name === null
      ? text("lucenesuite.client.tests.results.variant.removed", { key: keyLabel(key) })
      : text("lucenesuite.client.tests.results.variant", { key: keyLabel(key), name });

/**
 * The Apply dialog's sentence about the evidence: below the minimum sample nothing was tested; above it, a variant with no significant
 * difference says so.
 * @returns The sentence; null when a difference is significant.
 */
export const applyEvidence = (variant: ResultsVariant): string | null => {
  const verdicts = [variant.clickThrough, variant.noResult, variant.conversion].map((comparison) => comparison?.verdict ?? "notEnoughData");
  if (verdicts.every((verdict) => verdict === "notEnoughData")) {
    return text("lucenesuite.client.tests.apply.belowsample");
  }
  return verdicts.some((verdict) => verdict === "higher" || verdict === "lower")
    ? null
    : text("lucenesuite.client.tests.apply.notsignificant", { key: keyLabel(variant.key) });
};

/**
 * The permissions the user lacks to apply a variant: Manage A/B tests always, Manage index settings for settings or a ranking method,
 * Manage rules for rules.
 * @returns Their names, in that order; empty when Apply is allowed.
 */
export const missingForApply = (variant: ResultsVariant, can: ResultsPermissions): string[] =>
  [
    !can.canManageTests && text("lucenesuite.client.tests.permission.managetests"),
    variant.changesSettings && !can.canManageIndexSettings && text("lucenesuite.client.tests.permission.manageindexsettings"),
    variant.changesRules && !can.canManageRules && text("lucenesuite.client.tests.permission.managerules"),
  ].filter((name): name is string => typeof name === "string");

/**
 * The reason a button is disabled: "Requires Site search → Manage A/B tests and Manage rules".
 * @param missing The missing permissions' names.
 * @param locale The admin's formatting culture; it joins the names.
 */
export const requiresText = (missing: readonly string[], locale: string | undefined): string =>
  text("lucenesuite.client.tests.requires", { permissions: new Intl.ListFormat(locale, { type: "conjunction" }).format(missing) });

/** The line under the page heading: the status and the run, in UTC days; empty for a Draft. */
export const headerLine = (report: ResultsReport): string => {
  const start = report.startDay ?? "";
  const end = report.endDay ?? "";
  switch (report.status) {
    case "Running":
      return text("lucenesuite.client.tests.results.header.running", { start, count: report.days });
    case "Stopped":
      return text("lucenesuite.client.tests.results.header.stopped", { start, end });
    case "Applied":
      return text("lucenesuite.client.tests.results.header.applied", { start, end, key: keyLabel(report.appliedKey ?? ""), name: report.appliedName ?? "" });
    default:
      return "";
  }
};

/**
 * Who is counted: the counted share of the index's searches over the same days, and who the test leaves out. Without index totals at least
 * as large as the counted searches (no history, a retention purge, a missed daily count), only the counted searches are named.
 */
export const countedText = (report: ResultsReport, locale: string | undefined): string =>
  // The test's searches are a subset of the index's, so a zero or smaller total means the index's daily totals are incomplete.
  report.total === 0 || report.total < report.counted
    ? text("lucenesuite.client.tests.results.counted.nototal", { counted: formatCount(report.counted, locale), level: report.cookieLevel })
    : text("lucenesuite.client.tests.results.counted", {
        counted: formatCount(report.counted, locale),
        total: formatCount(report.total, locale),
        share: formatRate(report.counted / report.total, locale),
        level: report.cookieLevel,
      });

/**
 * One variant's progress toward the minimum sample.
 * @returns The share reached (0–100) for the ProgressBar, and its text: "640 of 1,000 searches" or "Enough searches".
 */
export const sampleProgress = (searches: number, minSearches: number, locale: string | undefined): { readonly completed: number; readonly label: string } => ({
  completed: Math.min(100, (searches / minSearches) * 100),
  label:
    searches >= minSearches
      ? text("lucenesuite.client.tests.results.sample.enough")
      : text("lucenesuite.client.tests.results.sample.searches", { searches: formatCount(searches, locale), min: formatCount(minSearches, locale) }),
});

/** The test's progress toward the minimum run: "3 of 7 full days" or "7 full days reached". */
export const daysProgress = (fullDays: number, minFullDays: number): string =>
  fullDays >= minFullDays
    ? text("lucenesuite.client.tests.results.sample.daysreached", { min: minFullDays })
    : text("lucenesuite.client.tests.results.sample.days", { days: fullDays, min: minFullDays });

/**
 * The note under the comparison table: what significant means, with the adjustment clause only when more than one variant is compared.
 * @param compared How many variants are compared with the control.
 */
export const significanceNote = (compared: number): string =>
  compared > 1
    ? text("lucenesuite.client.tests.results.note.adjusted", { count: compared })
    : text("lucenesuite.client.tests.results.note");
