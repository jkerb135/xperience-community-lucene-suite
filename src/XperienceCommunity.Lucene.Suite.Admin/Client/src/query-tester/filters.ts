import type { TraceStep } from "./state";
import { formatCount, text } from "../text.ts";

/** What a developer filter row tests: an exact term, any value, or a range. */
export type Condition = "equals" | "exists" | "between";

/** The Lucene type a range or sort reads the field as; it must match the field the indexing strategy wrote. */
export type ValueType = "text" | "int32" | "int64" | "single" | "double";

/** One developer filter row as edited in the panel. */
export interface FilterRow {
  /** Stable React key, unique within the panel. */
  readonly key: number;
  readonly field: string;
  readonly condition: Condition;
  readonly type: ValueType;
  readonly value: string;
  readonly from: string;
  readonly to: string;
  /** True sends the row as part of the access filter, which also binds pins. */
  readonly access: boolean;
}

/** The sort; an empty field sorts by relevance. */
export interface SortChoice {
  readonly field: string;
  readonly type: ValueType;
  readonly descending: boolean;
}

/** Everything the Developer filters panel applies to a search. */
export interface DeveloperFilters {
  readonly rows: readonly FilterRow[];
  readonly sort: SortChoice;
}

/** Per-field problems of one row; an absent key means that field is fine. */
export interface RowErrors {
  readonly field?: string;
  readonly value?: string;
  readonly from?: string;
  readonly to?: string;
}

export const noDeveloperFilters: DeveloperFilters = { rows: [], sort: { field: "", type: "text", descending: false } };

export const conditions: readonly { readonly value: Condition; readonly label: string }[] = [
  {
    value: "equals",
    get label() {
      return text("lucenesuite.client.filters.condition.equals");
    },
  },
  {
    value: "exists",
    get label() {
      return text("lucenesuite.client.filters.condition.exists");
    },
  },
  {
    value: "between",
    get label() {
      return text("lucenesuite.client.filters.condition.between");
    },
  },
];

/** Types with the Lucene field class each one reads, shown so a developer can match the indexing strategy; numeric types keep their .NET names. */
export const valueTypes: readonly { readonly value: ValueType; readonly label: string; readonly fieldClass: string }[] = [
  {
    value: "text",
    get label() {
      return text("lucenesuite.client.filters.type.text");
    },
    fieldClass: "StringField",
  },
  { value: "int32", label: "Int32", fieldClass: "Int32Field" },
  { value: "int64", label: "Int64", fieldClass: "Int64Field" },
  { value: "single", label: "Single", fieldClass: "SingleField" },
  { value: "double", label: "Double", fieldClass: "DoubleField" },
];

/** A new, empty row: "equals" on no field yet. */
export const emptyRow = (key: number): FilterRow => ({ key, field: "", condition: "equals", type: "text", value: "", from: "", to: "", access: false });

/** A key no row of <paramref name="rows"/> uses. */
export const nextKey = (rows: readonly FilterRow[]) => Math.max(0, ...rows.map((row) => row.key)) + 1;

const integerLimits: Partial<Record<ValueType, readonly [bigint, bigint]>> = {
  int32: [-(2n ** 31n), 2n ** 31n - 1n],
  int64: [-(2n ** 63n), 2n ** 63n - 1n],
};

/**
 * Reads a bound the way the server parses it (invariant culture): whole numbers for Int32/Int64 within their range,
 * finite decimals for Single/Double.
 * @returns The number (a bigint for integers, so Int64 bounds compare exactly), null for an empty bound, or undefined when it is not a valid number.
 */
export const parseBound = (text: string, type: ValueType): number | bigint | null | undefined => {
  const trimmed = text.trim();
  if (trimmed === "") {
    return null;
  }
  const limits = integerLimits[type];
  if (limits) {
    if (!/^[+-]?\d+$/.test(trimmed)) {
      return undefined;
    }
    const value = BigInt(trimmed);
    return value < limits[0] || value > limits[1] ? undefined : value;
  }
  if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(trimmed)) {
    return undefined;
  }
  const value = Number(trimmed);
  return Number.isFinite(value) ? value : undefined;
};

/** What is wrong with a row, checked as the server will: a field, a value for equals, and for between at least one valid bound, From not above To. */
export const rowErrors = (row: FilterRow): RowErrors => {
  const errors: { field?: string; value?: string; from?: string; to?: string } = {};
  if (row.field.trim() === "") {
    errors.field = text("lucenesuite.client.filters.error.field");
  }
  if (row.condition === "equals" && row.value === "") {
    errors.value = text("lucenesuite.client.filters.error.value");
  }
  if (row.condition !== "between") {
    return errors;
  }

  const textual = row.type === "text";
  const from = textual ? (row.from.trim() || null) : parseBound(row.from, row.type);
  const to = textual ? (row.to.trim() || null) : parseBound(row.to, row.type);
  // Only a numeric bound can be invalid; a text bound is any text.
  const type = valueTypes.find((t) => t.value === row.type)?.label;
  const invalid = () =>
    row.type === "int32" || row.type === "int64"
      ? text("lucenesuite.client.filters.error.wholenumber", { type })
      : text("lucenesuite.client.filters.error.number", { type });
  if (from === undefined) {
    errors.from = invalid();
  }
  if (to === undefined) {
    errors.to = invalid();
  }
  if (from === null && to === null) {
    errors.from = text("lucenesuite.client.filters.error.bounds");
  } else if (from != null && to != null && from > to) {
    errors.to = text("lucenesuite.client.filters.error.order");
  }
  return errors;
};

/** True when no row has a problem. */
export const allValid = (rows: readonly FilterRow[]) => rows.every((row) => Object.keys(rowErrors(row)).length === 0);

/** The Search command's Filters and Sort arguments; rows send only what their condition uses. */
export const toArguments = ({ rows, sort }: DeveloperFilters) => ({
  filters: rows.map((row) => ({
    field: row.field.trim(),
    condition: row.condition,
    type: row.condition === "between" ? row.type : null,
    value: row.condition === "equals" ? row.value : null,
    from: row.condition === "between" ? row.from.trim() : null,
    to: row.condition === "between" ? row.to.trim() : null,
    access: row.access,
  })),
  sort: sort.field.trim() === "" ? null : { field: sort.field.trim(), type: sort.type, descending: sort.descending },
});

/** A tag's text: "Price 10–50", "Stock ≥ 1", "Has Summary", "Kind = tools"; access rows start with "Access:". */
export const tagLabel = (row: FilterRow) => {
  const from = row.from.trim();
  const to = row.to.trim();
  const label =
    row.condition === "equals"
      ? `${row.field} = ${row.value}`
      : row.condition === "exists"
        ? text("lucenesuite.client.filters.tag.exists", { field: row.field })
        : from && to
          ? `${row.field} ${from}–${to}`
          : from
            ? `${row.field} ≥ ${from}`
            : `${row.field} ≤ ${to}`;
  return row.access ? text("lucenesuite.client.filters.tag.access", { filter: label }) : label;
};

/** The sort tag's text, in words so it reads the same aloud: "Sort: Price, high to low". */
export const sortLabel = ({ field, type, descending }: SortChoice) =>
  type === "text"
    ? descending
      ? text("lucenesuite.client.filters.sort.za", { field })
      : text("lucenesuite.client.filters.sort.az", { field })
    : descending
      ? text("lucenesuite.client.filters.sort.highlow", { field })
      : text("lucenesuite.client.filters.sort.lowhigh", { field });

/** True when any developer filter or a sort is applied. */
export const hasDeveloperFilters = ({ rows, sort }: DeveloperFilters) => rows.length > 0 || sort.field.trim() !== "";

/** Removes one row by key. */
export const withoutRow = (filters: DeveloperFilters, key: number): DeveloperFilters => ({ ...filters, rows: filters.rows.filter((row) => row.key !== key) });

/** Removes the sort, back to relevance order. */
export const withoutSort = (filters: DeveloperFilters): DeveloperFilters => ({ ...filters, sort: noDeveloperFilters.sort });

/** The search to run after the filters change: the same query and size, always from page 1, because the result set changed. */
export const searchAfterFilterChange = <T extends { readonly page: number }>(last: T): T => ({ ...last, page: 1 });

/**
 * The status line read after a Results search: "36 results, 2 rules fired, 1 correction, 3 filters, sorted by Price".
 * Steps that failed are named, and steps that changed nothing are left out.
 * @param result The search's answer; undefined before the first one, which reads as nothing.
 * @param failed Whether the latest search failed.
 * @param trace What each step of the search did.
 * @param developer The developer filters and sort it was sent with.
 * @param locale The admin's formatting culture for the counts.
 */
export const resultsStatus = (
  result: { readonly totalHits: number; readonly error: string | null } | undefined,
  failed: boolean,
  trace: readonly TraceStep[],
  { rows, sort }: DeveloperFilters,
  locale: string | undefined,
) => {
  if (failed) {
    return text("lucenesuite.client.querytester.status.failed");
  }
  if (!result) {
    return "";
  }
  if (result.error) {
    return text("lucenesuite.client.querytester.status.rejected", { error: result.error });
  }
  const parts = [text("lucenesuite.client.querytester.status.results", { count: result.totalHits, results: formatCount(result.totalHits, locale) })];
  for (const { id, state, count } of trace) {
    if (state === "failed") {
      parts.push(stepFailedStatus(id));
    } else if (count > 0 && id === "rules") {
      parts.push(text("lucenesuite.client.querytester.status.rules", { count, rules: formatCount(count, locale) }));
    } else if (count > 0 && id === "corrections") {
      parts.push(text("lucenesuite.client.querytester.status.corrections", { count, corrections: formatCount(count, locale) }));
    }
  }
  if (rows.length > 0) {
    parts.push(text("lucenesuite.client.querytester.status.filters", { count: rows.length, filters: formatCount(rows.length, locale) }));
  }
  if (sort.field.trim() !== "") {
    parts.push(text("lucenesuite.client.querytester.status.sorted", { field: sort.field.trim() }));
  }
  return parts.join(", ");
};

/** The part of the status line that names a failed step. */
const stepFailedStatus = (id: TraceStep["id"]): string => {
  switch (id) {
    case "synonyms":
      return text("lucenesuite.client.querytester.status.failed.synonyms");
    case "stopwords":
      return text("lucenesuite.client.querytester.status.failed.stopwords");
    case "rules":
      return text("lucenesuite.client.querytester.status.failed.rules");
    case "corrections":
      return text("lucenesuite.client.querytester.status.failed.corrections");
  }
};

/**
 * The status line read after both Compare columns finished: "Baseline 36, Tuned 41 results".
 * @param baseline Baseline's total hits; null when its search failed or was rejected.
 * @param tuned Tuned's total hits; null when its search failed or was rejected.
 * @param locale The admin's formatting culture for the counts.
 * @param names The columns' names: Baseline and Tuned, or a test's control and variant.
 */
export const compareStatus = (
  baseline: number | null,
  tuned: number | null,
  locale: string | undefined,
  { baselineName, tunedName }: { readonly baselineName: string; readonly tunedName: string } = {
    baselineName: text("lucenesuite.client.compare.baseline"),
    tunedName: text("lucenesuite.client.compare.tuned"),
  },
) =>
  baseline === null
    ? tuned === null
      ? text("lucenesuite.client.querytester.status.failed")
      : text("lucenesuite.client.compare.status.baselinefailed", { baselineName, tunedName, count: tuned, tuned: formatCount(tuned, locale) })
    : tuned === null
      ? text("lucenesuite.client.compare.status.tunedfailed", { baselineName, tunedName, count: baseline, baseline: formatCount(baseline, locale) })
      : text("lucenesuite.client.compare.status.both", {
          baselineName,
          tunedName,
          count: tuned,
          baseline: formatCount(baseline, locale),
          tuned: formatCount(tuned, locale),
        });
