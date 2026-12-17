import { DASH, barRatio, formatPosition, formatRate, percentileLabel, type Percentile, type Tone } from "./report.ts";
import { formatCount, text } from "../text.ts";

export type InsightKind = "ContentGap" | "RelevanceMiss" | "BuriedAnswer" | "SlowQuery" | "Regression";

/** A row action of the query table; RowActions shows a subset of them. */
export type RowAction = "tester" | "rule" | "synonym" | "suggest" | "block";

export interface InsightRow {
  readonly kind: InsightKind;
  readonly queryText: string;
  readonly hasPlaceholder: boolean;
  readonly searches: number;
  readonly affected: number;
  readonly noResultRate: number | null;
  readonly ctr: number | null;
  readonly avgClickPosition: number | null;
  readonly latencyP95: Percentile | null;
  readonly previousSearches: number;
  readonly previousNoResultRate: number | null;
  readonly previousCtr: number | null;
  readonly appliedSynonyms: readonly { readonly id: number; readonly editUrl: string }[];
  readonly firedRules: readonly { readonly id: number; readonly name: string; readonly editUrl: string }[];
}

export interface InsightsResult {
  readonly error?: string | null;
  readonly findings: InsightRow[];
  readonly omitted: number;
  readonly considered: number;
  readonly truncated: boolean;
  readonly previousIsPartial: boolean;
  readonly annotationsFailed: boolean;
}

export interface KindInfo {
  readonly label: string;
  readonly explanation: string;
  readonly actions: readonly RowAction[];
}

/** Display order of the kind groups (the server's tie-break order). */
export const KINDS: readonly InsightKind[] = ["ContentGap", "RelevanceMiss", "BuriedAnswer", "SlowQuery", "Regression"];

export const kindInfo = (kind: InsightKind): KindInfo => {
  switch (kind) {
    case "ContentGap":
      return {
        label: text("lucenesuite.client.insights.contentgap"),
        explanation: text("lucenesuite.client.insights.contentgap.explanation"),
        actions: ["synonym", "rule", "tester"],
      };
    case "RelevanceMiss":
      return {
        label: text("lucenesuite.client.insights.relevancemiss"),
        explanation: text("lucenesuite.client.insights.relevancemiss.explanation"),
        actions: ["rule", "tester", "block"],
      };
    case "BuriedAnswer":
      return {
        label: text("lucenesuite.client.insights.buriedanswer"),
        explanation: text("lucenesuite.client.insights.buriedanswer.explanation"),
        actions: ["rule", "tester"],
      };
    case "SlowQuery":
      return { label: text("lucenesuite.client.insights.slowquery"), explanation: text("lucenesuite.client.insights.slowquery.explanation"), actions: ["tester"] };
    case "Regression":
      return {
        label: text("lucenesuite.client.insights.regression"),
        explanation: text("lucenesuite.client.insights.regression.explanation"),
        actions: ["tester", "rule", "synonym"],
      };
  }
};

/** A rate's change from the previous period, as in "CTR 40.0% → 20.0%", when it got worse; else null. */
const change = (key: "noresultrate" | "ctr", previous: number | null, current: number | null, worse: boolean, locale: string | undefined) => {
  if (previous == null || current == null || !worse) {
    return null;
  }
  const [before, after] = [formatRate(previous, locale), formatRate(current, locale)];
  return key === "ctr"
    ? text("lucenesuite.client.insights.change.ctr", { previous: before, current: after })
    : text("lucenesuite.client.insights.change.noresultrate", { previous: before, current: after });
};

/** One line of evidence for a finding, from the figures the server sent. */
export const evidence = (row: InsightRow, bounds: readonly number[], locale: string | undefined): string => {
  const searches = formatCount(row.searches, locale);
  const affected = formatCount(row.affected, locale);
  switch (row.kind) {
    case "ContentGap":
      return text("lucenesuite.client.insights.evidence.contentgap", { affected, searches, rate: formatRate(row.noResultRate, locale) });
    case "RelevanceMiss":
      return text("lucenesuite.client.insights.evidence.relevancemiss", { affected, searches, rate: formatRate(row.ctr, locale) });
    case "BuriedAnswer":
      return text("lucenesuite.client.insights.evidence.buriedanswer", { position: formatPosition(row.avgClickPosition, locale), affected });
    case "SlowQuery":
      return text("lucenesuite.client.insights.evidence.slowquery", { affected, searches, p95: percentileLabel(row.latencyP95, bounds, locale) });
    case "Regression": {
      const worse = [
        change("noresultrate", row.previousNoResultRate, row.noResultRate, (row.noResultRate ?? 0) > (row.previousNoResultRate ?? 0), locale),
        change("ctr", row.previousCtr, row.ctr, (row.ctr ?? 0) < (row.previousCtr ?? 0), locale),
      ].filter(Boolean);
      return worse.length > 0 ? worse.join(" · ") : text("lucenesuite.client.insights.evidence.regression");
    }
  }
};

/** Findings grouped in the fixed kind order; kinds without findings are left out. Server order is kept within a kind. */
export const groupByKind = (rows: readonly InsightRow[]) =>
  KINDS.map((kind) => ({ kind, rows: rows.filter((row) => row.kind === kind) })).filter((group) => group.rows.length > 0);

/** The first findings in server order (most affected searches first). */
export const topFindings = (rows: readonly InsightRow[], count: number) => rows.slice(0, count);

/** Edit links of the synonyms and rules that already apply; paths are admin-root relative (use adminHref). */
export const fixLinks = (row: InsightRow) => [
  ...row.appliedSynonyms.map((synonym, i) => ({
    key: `synonym-${synonym.id}`,
    label: row.appliedSynonyms.length > 1 ? text("lucenesuite.client.insights.fix.synonymnumbered", { number: i + 1 }) : text("lucenesuite.client.insights.fix.synonym"),
    editUrl: synonym.editUrl,
  })),
  ...row.firedRules.map((rule) => ({ key: `rule-${rule.id}`, label: text("lucenesuite.client.insights.fix.rule", { name: rule.name }), editUrl: rule.editUrl })),
];

/** "12 findings · 40 queries checked", noting the caps when they applied. */
export const summary = (result: InsightsResult, locale: string | undefined): string => {
  const total = result.findings.length + result.omitted;
  const queries = formatCount(result.considered, locale);
  return [
    text("lucenesuite.client.insights.summary.findings", { count: total, findings: formatCount(total, locale) }),
    result.truncated
      ? text("lucenesuite.client.insights.summary.checkedmost", { count: result.considered, queries })
      : text("lucenesuite.client.insights.summary.checked", { count: result.considered, queries }),
    result.omitted > 0 ? text("lucenesuite.client.insights.summary.top", { shown: formatCount(result.findings.length, locale) }) : null,
  ]
    .filter(Boolean)
    .join(" · ");
};

export interface FindingBar {
  readonly ratio: number;
  readonly tone: Tone;
  readonly label: string;
}

/** A finding's bar for a rate: its share of the full width, in the bad tone, labeled with the rate. */
const rateBar = (rate: number | null, locale: string | undefined): FindingBar => ({ ratio: barRatio(rate), tone: "bad", label: formatRate(rate, locale) });

/** Worsening of a rate in points (positive = worse), or null without both values. */
const worsening = (previous: number | null, current: number | null, higherIsWorse: boolean) =>
  previous == null || current == null ? null : higherIsWorse ? current - previous : previous - current;

/** The data bar of a finding: the figure its kind is about, as a 0–1 share (average position as a share of 10). */
export const findingBar = (row: InsightRow, locale: string | undefined): FindingBar => {
  switch (row.kind) {
    case "ContentGap":
      return rateBar(row.noResultRate, locale);
    case "RelevanceMiss":
      return rateBar(row.ctr, locale);
    case "BuriedAnswer":
      return { ratio: barRatio(row.avgClickPosition, 10), tone: "neutral", label: formatPosition(row.avgClickPosition, locale) };
    case "SlowQuery":
      return rateBar(row.searches > 0 ? row.affected / row.searches : null, locale);
    case "Regression": {
      // The rate that got worse by more points, as the server's affected count does.
      const rise = worsening(row.previousNoResultRate, row.noResultRate, true) ?? 0;
      const fall = worsening(row.previousCtr, row.ctr, false) ?? 0;
      return rise <= 0 && fall <= 0 ? { ratio: 0, tone: "neutral", label: DASH } : rateBar(rise >= fall ? row.noResultRate : row.ctr, locale);
    }
  }
};
