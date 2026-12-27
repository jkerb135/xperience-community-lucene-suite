import { text } from "../text.ts";

/** A field one of the site's access filters tests. */
export interface AccessField {
  readonly name: string;
  /** True when the filter compares it with dates rather than exact values. */
  readonly isDate: boolean;
}

/** One of the site's registered access filters, as a search applied it (QueryTesterAccessFilter). */
export interface AccessFilter {
  /** The filter's class name. */
  readonly name: string;
  /** "applied", or why nothing is shown. */
  readonly status: "applied" | "failed" | "empty" | "unknownField";
  /** The documents it lets through, in words; null when it failed or is empty. */
  readonly rule: string | null;
  /** The same with the assumed values in place; null when they change nothing. */
  readonly assumedRule: string | null;
  /** For "unknownField": the field no document of the index holds, or that is tokenized. */
  readonly unknownField: string | null;
  readonly fields: readonly AccessField[];
}

/** Values the query tester assumes for one field of the access filters. */
export interface AssumedAccess {
  readonly field: string;
  /** The values that replace the filters' own; while being edited, one per line and possibly blank. */
  readonly values: readonly string[];
  /** A date field's first day, yyyy-MM-dd in UTC; "" for none. */
  readonly from: string;
  /** A date field's last day, counted to its end; "" for none. */
  readonly to: string;
}

/** Most values of one field, as the server checks. */
export const MAX_VALUES = 20;

/** Longest value, as the server checks. */
export const MAX_VALUE_LENGTH = 256;

/** The entered values without blank lines, spaces around them and repeats. */
const entered = (values: readonly string[]) => [...new Set(values.map((value) => value.trim()).filter((value) => value !== ""))];

/** The assumed values of a field; nothing assumed when it has none yet. */
export const accessOf = (assumed: readonly AssumedAccess[], field: string): AssumedAccess =>
  assumed.find((access) => access.field === field) ?? { field, values: [], from: "", to: "" };

/** The assumed values with one field's changed; a field without an entry gets one at the end. */
export const withAccess = (assumed: readonly AssumedAccess[], field: string, change: Partial<AssumedAccess>): readonly AssumedAccess[] => {
  const changed = { ...accessOf(assumed, field), ...change };
  return assumed.some((access) => access.field === field) ? assumed.map((access) => (access.field === field ? changed : access)) : [...assumed, changed];
};

/** The assumed values as they are applied: trimmed, and without the fields nothing is assumed for. */
export const cleanAccess = (assumed: readonly AssumedAccess[]): readonly AssumedAccess[] =>
  assumed.map((access) => ({ ...access, values: entered(access.values) })).filter((access) => access.values.length > 0 || access.from !== "" || access.to !== "");

/** What is wrong with a field's assumed values, or undefined when the server takes them. */
export const accessError = ({ values, from, to }: AssumedAccess): string | undefined => {
  const given = entered(values);
  return given.length > MAX_VALUES
    ? text("lucenesuite.client.access.error.toomany", { max: MAX_VALUES })
    : given.some((value) => value.length > MAX_VALUE_LENGTH)
      ? text("lucenesuite.client.access.error.toolong", { max: MAX_VALUE_LENGTH })
      : from !== "" && to !== "" && from > to
        ? text("lucenesuite.client.access.error.order")
        : undefined;
};

/** The chip label of a field's assumed values, e.g. "Assumed access: Audience = public, trade". */
export const accessLabel = ({ field, values, from, to }: AssumedAccess): string =>
  values.length > 0
    ? text("lucenesuite.client.access.chip.values", { field, values: values.join(", ") })
    : from !== "" && to !== ""
      ? text("lucenesuite.client.access.chip.between", { field, from, to })
      : from !== ""
        ? text("lucenesuite.client.access.chip.from", { field, from })
        : text("lucenesuite.client.access.chip.to", { field, to });

/** The fields of several filters, each once. */
export const accessFields = (filters: readonly AccessFilter[]): readonly AccessField[] => {
  const fields = new Map<string, AccessField>();
  for (const field of filters.flatMap((filter) => filter.fields)) {
    fields.set(field.name, fields.get(field.name) ?? field);
  }
  return [...fields.values()];
};

/** What a filter lets through, or why it shows nothing, as sentences. */
export const accessSentences = (filter: AccessFilter): string[] => {
  switch (filter.status) {
    case "applied":
      return [
        text("lucenesuite.client.access.applied", { rule: filter.rule ?? "" }),
        ...(filter.assumedRule !== null ? [text("lucenesuite.client.access.assumed", { rule: filter.assumedRule })] : []),
      ];
    case "empty":
      return [text("lucenesuite.client.access.empty")];
    case "unknownField":
      return [text("lucenesuite.client.access.unknownfield", { field: filter.unknownField ?? "" })];
    default:
      return [text("lucenesuite.client.access.failed")];
  }
};
