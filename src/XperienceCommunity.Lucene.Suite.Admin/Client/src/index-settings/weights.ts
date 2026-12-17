// Field weights as the editor holds them: ordered rows of field name and weight text. The stored value is a JSON object
// (field → weight) in priority order; the server checks the same rules again on save and on every query tester draft.

import { text } from "../text.ts";

/** One editor row: the field name and the weight as typed. */
export interface WeightRow {
  readonly field: string;
  readonly weight: string;
}

/** The server limits the editor enforces first. */
export interface WeightLimits {
  readonly maxFields: number;
  readonly maxFieldNameLength: number;
  readonly maxWeight: number;
}

/** Problems of one row; a missing key means that control is fine. */
export interface RowErrors {
  readonly field?: string;
  readonly weight?: string;
}

/** A new row: no field chosen yet, weight 1. */
export const emptyRow: WeightRow = { field: "", weight: "1" };

/**
 * Reads the stored JSON object into rows, in stored order.
 * @param json The form value.
 * @returns The rows (empty for a blank value), or null when the value is not a JSON object of numbers.
 */
export const parseWeights = (json: string | undefined | null): WeightRow[] | null => {
  if (!json?.trim()) {
    return [];
  }
  try {
    const value: unknown = JSON.parse(json);
    if (typeof value !== "object" || value === null || Array.isArray(value)) {
      return null;
    }
    return Object.entries(value as Record<string, unknown>).map(([field, weight]) => ({
      field,
      weight: typeof weight === "number" ? String(weight) : "",
    }));
  } catch {
    return null;
  }
};

/**
 * Writes rows as the stored JSON object, in row order. A weight that is not a number is written as null so the
 * server reports it; no rows gives an empty string (use the site defaults).
 * @param rows Editor rows.
 * @returns The form value.
 */
export const serializeWeights = (rows: readonly WeightRow[]): string =>
  rows.length === 0
    ? ""
    : `{${rows.map((row) => `${JSON.stringify(row.field)}:${JSON.stringify(toNumber(row.weight))}`).join(",")}}`;

/** The weight text as a number, or null when it is blank or not a finite number. */
const toNumber = (weight: string): number | null => {
  const trimmed = weight.trim();
  const value = trimmed === "" ? Number.NaN : Number(trimmed);
  return Number.isFinite(value) ? value : null;
};

/** Rows with one row replaced. */
export const replaceRow = (rows: readonly WeightRow[], index: number, row: WeightRow): WeightRow[] =>
  rows.map((existing, i) => (i === index ? row : existing));

/** Rows with a new empty row at the end, unless the limit is reached. */
export const addRow = (rows: readonly WeightRow[], maxFields: number): WeightRow[] => (rows.length >= maxFields ? [...rows] : [...rows, emptyRow]);

/** Rows without the row at index. */
export const removeRow = (rows: readonly WeightRow[], index: number): WeightRow[] => rows.filter((_, i) => i !== index);

/**
 * Rows with the row at index moved by delta places (−1 up, +1 down); a move past either end changes nothing.
 * @returns The new rows.
 */
export const moveRow = (rows: readonly WeightRow[], index: number, delta: number): WeightRow[] => {
  const target = index + delta;
  if (index < 0 || index >= rows.length || target < 0 || target >= rows.length) {
    return [...rows];
  }
  const next = [...rows];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
};

/**
 * Checks every row with the server's rules: field required, at most the name limit, not a duplicate of an earlier
 * row (names ignore case), present in the index when the index lists fields, and a weight above 0 (also as the 32-bit
 * float search uses) and at most the weight limit.
 * @param rows Editor rows.
 * @param limits Server limits.
 * @param availableFields The index's fields; empty when unknown (then names are not checked against it).
 * @returns One entry per row.
 */
export const rowErrors = (rows: readonly WeightRow[], limits: WeightLimits, availableFields: readonly string[] = []): RowErrors[] => {
  const seen = new Set<string>();
  const known = new Set(availableFields);
  return rows.map((row) => {
    const errors: { field?: string; weight?: string } = {};
    const field = row.field;
    if (field.trim() === "") {
      errors.field = text("lucenesuite.client.filters.error.field");
    } else if (field.length > limits.maxFieldNameLength) {
      errors.field = text("lucenesuite.client.entries.error.length", { max: limits.maxFieldNameLength });
    } else if (seen.has(field.toLowerCase())) {
      errors.field = text("lucenesuite.client.weights.error.duplicate", { field });
    } else if (known.size > 0 && !known.has(field)) {
      errors.field = text("lucenesuite.client.weights.error.unknown", { field });
    }
    if (field.trim() !== "") {
      seen.add(field.toLowerCase());
    }
    const weight = toNumber(row.weight);
    if (weight === null || !(weight > 0 && Math.fround(weight) > 0 && weight <= limits.maxWeight)) {
      errors.weight = text("lucenesuite.client.weights.error.weight", { max: limits.maxWeight });
    }
    return errors;
  });
};

/** True when no row has a problem and the list is within the limit (an empty list is valid: it means the site defaults). */
export const isValidList = (rows: readonly WeightRow[], limits: WeightLimits, availableFields: readonly string[] = []): boolean =>
  rows.length <= limits.maxFields && rowErrors(rows, limits, availableFields).every((errors) => errors.field === undefined && errors.weight === undefined);

/** True when the rows can be tried in the query tester: at least one row and every row valid. */
export const isSendable = (rows: readonly WeightRow[], limits: WeightLimits, availableFields: readonly string[] = []): boolean =>
  rows.length > 0 && isValidList(rows, limits, availableFields);
