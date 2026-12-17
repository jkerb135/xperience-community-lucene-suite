import type { TraceStep } from "./state";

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
  { value: "equals", label: "equals" },
  { value: "exists", label: "has a value" },
  { value: "between", label: "between" },
];

/** Types with the Lucene field class each one reads, shown so a developer can match the indexing strategy. */
export const valueTypes: readonly { readonly value: ValueType; readonly label: string; readonly fieldClass: string }[] = [
  { value: "text", label: "Text", fieldClass: "StringField" },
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
    errors.field = "Choose a field.";
  }
  if (row.condition === "equals" && row.value === "") {
    errors.value = "Enter the exact value.";
  }
  if (row.condition !== "between") {
    return errors;
  }

  const text = row.type === "text";
  const from = text ? (row.from.trim() || null) : parseBound(row.from, row.type);
  const to = text ? (row.to.trim() || null) : parseBound(row.to, row.type);
  const invalid = `Enter a ${row.type === "int32" || row.type === "int64" ? "whole " : ""}number that fits ${row.type === "text" ? "" : valueTypes.find((t) => t.value === row.type)?.label}.`;
  if (from === undefined) {
    errors.from = invalid;
  }
  if (to === undefined) {
    errors.to = invalid;
  }
  if (from === null && to === null) {
    errors.from = "Enter From, To or both.";
  } else if (from != null && to != null && from > to) {
    errors.to = "To must not be below From.";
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
  const text =
    row.condition === "equals"
      ? `${row.field} = ${row.value}`
      : row.condition === "exists"
        ? `Has ${row.field}`
        : from && to
          ? `${row.field} ${from}–${to}`
          : from
            ? `${row.field} ≥ ${from}`
            : `${row.field} ≤ ${to}`;
  return row.access ? `Access: ${text}` : text;
};

/** The sort tag's text, in words so it reads the same aloud: "Sort: Price, high to low". */
export const sortLabel = (sort: SortChoice) =>
  `Sort: ${sort.field}, ${sort.type === "text" ? (sort.descending ? "Z to A" : "A to Z") : sort.descending ? "high to low" : "low to high"}`;

/** True when any developer filter or a sort is applied. */
export const hasDeveloperFilters = ({ rows, sort }: DeveloperFilters) => rows.length > 0 || sort.field.trim() !== "";

/** Removes one row by key. */
export const withoutRow = (filters: DeveloperFilters, key: number): DeveloperFilters => ({ ...filters, rows: filters.rows.filter((row) => row.key !== key) });

/** Removes the sort, back to relevance order. */
export const withoutSort = (filters: DeveloperFilters): DeveloperFilters => ({ ...filters, sort: noDeveloperFilters.sort });

/** The search to run after the filters change: the same query and size, always from page 1, because the result set changed. */
export const searchAfterFilterChange = <T extends { readonly page: number }>(last: T): T => ({ ...last, page: 1 });

/** A number with its noun: "1 result", "1,240 results". */
const counted = (count: number, one: string, many: string) => `${count.toLocaleString()} ${count === 1 ? one : many}`;

/**
 * The status line read after a Results search: "36 results, 2 rules fired, 1 correction, 3 filters, sorted by Price".
 * Steps that failed are named, and steps that changed nothing are left out.
 * @param result The search's answer; undefined before the first one, which reads as nothing.
 * @param failed Whether the latest search failed.
 * @param trace What each step of the search did.
 * @param developer The developer filters and sort it was sent with.
 */
export const resultsStatus = (
  result: { readonly totalHits: number; readonly error: string | null } | undefined,
  failed: boolean,
  trace: readonly TraceStep[],
  { rows, sort }: DeveloperFilters,
) => {
  if (failed) {
    return "Search failed";
  }
  if (!result) {
    return "";
  }
  if (result.error) {
    return `Search rejected: ${result.error}`;
  }
  const parts = [counted(result.totalHits, "result", "results")];
  for (const { id, state, count } of trace) {
    if (state === "failed") {
      parts.push(`${id} failed`);
    } else if (count > 0 && id === "rules") {
      parts.push(counted(count, "rule fired", "rules fired"));
    } else if (count > 0 && id === "corrections") {
      parts.push(counted(count, "correction", "corrections"));
    }
  }
  if (rows.length > 0) {
    parts.push(counted(rows.length, "filter", "filters"));
  }
  if (sort.field.trim() !== "") {
    parts.push(`sorted by ${sort.field.trim()}`);
  }
  return parts.join(", ");
};

/**
 * The status line read after both Compare columns finished: "Baseline 36, Tuned 41 results".
 * @param baseline Baseline's total hits; null when its search failed or was rejected.
 * @param tuned Tuned's total hits; null when its search failed or was rejected.
 */
export const compareStatus = (baseline: number | null, tuned: number | null) =>
  baseline === null
    ? tuned === null
      ? "Search failed"
      : `Baseline failed, Tuned ${counted(tuned, "result", "results")}`
    : tuned === null
      ? `Baseline ${counted(baseline, "result", "results")}, Tuned failed`
      : `Baseline ${baseline.toLocaleString()}, Tuned ${counted(tuned, "result", "results")}`;
