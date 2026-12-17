import type { RuleError } from "../rules/state.ts";
import { formatCount, text } from "../text.ts";

/** A field of the index's document definition as the server offers it to one row component (SearchFieldOption). */
export interface FieldOption {
  readonly name: string;
  readonly displayName: string;
  /** Some of "values", "range", "yesNo", "sort". */
  readonly kinds: readonly string[];
  /** Whether the field holds dates: a range's bounds are then ISO dates (yyyy-MM-dd, UTC). */
  readonly isDate: boolean;
}

export type FilterKind = "values" | "range" | "yesNo";
export type SortDirection = "ascending" | "descending";

export interface ShowOnlyRow {
  readonly field: string;
  readonly values: readonly string[];
}

export interface FilterRow {
  /** The URL key the row was loaded with; absent on a new row, whose key the server derives. */
  readonly key?: string;
  readonly field: string;
  /** "" until a kind is chosen. */
  readonly kind: FilterKind | "";
  readonly label: string;
  /** Range bounds as typed; an ISO date on a date field. */
  readonly min: string;
  readonly max: string;
}

export interface SortRow {
  readonly key?: string;
  readonly field: string;
  readonly direction: SortDirection;
  readonly label: string;
}

export const filterKinds: ReadonlyArray<{ readonly value: FilterKind; readonly label: string }> = [
  {
    value: "values",
    get label() {
      return text("lucenesuite.client.searches.kind.values");
    },
  },
  {
    value: "range",
    get label() {
      return text("lucenesuite.client.searches.kind.range");
    },
  },
  {
    value: "yesNo",
    get label() {
      return text("lucenesuite.client.searches.kind.yesno");
    },
  },
];

export const sortDirections: ReadonlyArray<{ readonly value: SortDirection; readonly label: string }> = [
  {
    value: "ascending",
    get label() {
      return text("lucenesuite.client.searches.direction.ascending");
    },
  },
  {
    value: "descending",
    get label() {
      return text("lucenesuite.client.searches.direction.descending");
    },
  },
];

/** A stored value as text; anything but a string reads as empty. */
const asString = (value: unknown) => (typeof value === "string" ? value : "");
const record = (value: unknown): Record<string, unknown> => (value && typeof value === "object" ? (value as Record<string, unknown>) : {});
const parseArray = (json: string | undefined): unknown[] => {
  try {
    const parsed: unknown = JSON.parse(json?.trim() ? json : "[]");
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
};
const bound = (value: unknown) => (typeof value === "number" ? String(value) : asString(value));
const key = (value: unknown) => (typeof value === "string" && value !== "" ? { key: value } : {});

export const parseShowOnly = (json: string | undefined): ShowOnlyRow[] =>
  parseArray(json).map((item) => {
    const row = record(item);
    return { field: asString(row.field), values: (Array.isArray(row.values) ? row.values : []).map(asString) };
  });

// Row i serializes to showOnly[i], so server error paths index the rows directly.
export const serializeShowOnly = (rows: readonly ShowOnlyRow[]): string => JSON.stringify(rows.map((row) => ({ field: row.field, values: row.values })));

export const parseFilters = (json: string | undefined): FilterRow[] =>
  parseArray(json).map((item) => {
    const row = record(item);
    const kind = filterKinds.some((k) => k.value === row.kind) ? (row.kind as FilterKind) : "";
    return { ...key(row.key), field: asString(row.field), kind, label: asString(row.label), min: bound(row.min), max: bound(row.max) };
  });

/**
 * The stored filter shape. The server refuses unknown members, so only stored ones are written: the loaded key (never an invented one),
 * the kind once chosen, a label only when typed (empty means the field's display name) and bounds only when typed. A bound that is not a
 * number is sent as typed, so the server reports it on that row.
 */
export const serializeFilters = (rows: readonly FilterRow[]): string =>
  JSON.stringify(
    rows.map((row) => ({
      ...(row.key ? { key: row.key } : {}),
      field: row.field,
      ...(row.kind ? { kind: row.kind } : {}),
      ...(row.label !== "" ? { label: row.label } : {}),
      ...(row.min.trim() !== "" ? { min: numberOrText(row.min) } : {}),
      ...(row.max.trim() !== "" ? { max: numberOrText(row.max) } : {}),
    })),
  );

const numberOrText = (value: string) => (/^-?\d+(\.\d+)?$/.test(value.trim()) ? Number(value.trim()) : value);

export const parseSorts = (json: string | undefined): SortRow[] =>
  parseArray(json).map((item) => {
    const row = record(item);
    return { ...key(row.key), field: asString(row.field), direction: row.direction === "descending" ? "descending" : "ascending", label: asString(row.label) };
  });

export const serializeSorts = (rows: readonly SortRow[]): string =>
  JSON.stringify(
    rows.map((row) => ({
      ...(row.key ? { key: row.key } : {}),
      field: row.field,
      direction: row.direction,
      ...(row.label !== "" ? { label: row.label } : {}),
    })),
  );

/** The rows with the one at `index` moved `delta` places (-1 up, 1 down); unchanged when it would leave the list. */
export const moveRow = <T>(rows: readonly T[], index: number, delta: -1 | 1): T[] => {
  const target = index + delta;
  if (index < 0 || index >= rows.length || target < 0 || target >= rows.length) {
    return [...rows];
  }
  const next = [...rows];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
};

/**
 * The button to focus after a move, so focus stays on the moved row: the same direction's button at the row's new place, or the other
 * one when the row reached the end (a disabled button can't hold focus).
 */
export const focusAfterMove = (index: number, delta: -1 | 1, count: number): { readonly index: number; readonly button: "up" | "down" } => {
  const moved = Math.min(Math.max(index + delta, 0), count - 1);
  const atEnd = delta < 0 ? moved === 0 : moved === count - 1;
  return { index: moved, button: (delta < 0) !== atEnd ? "up" : "down" };
};

/** Why Add is disabled, or null while another row fits. */
export const limitReason = (count: number, max: number, reason: (max: number) => string): string | null => (count < max ? null : reason(max));

/** Why Add filter is disabled at the limit. */
export const filterLimit = (max: number) => text("lucenesuite.client.searches.limit.filters", { max });
/** Why Add sort option is disabled at the limit. */
export const sortLimit = (max: number) => text("lucenesuite.client.searches.limit.sorts", { max });
/** Why Add condition is disabled at the limit. */
export const showOnlyLimit = (max: number) => text("lucenesuite.client.searches.limit.showonly", { max });
/** Why no more values can be chosen for a condition. */
export const valueLimit = (max: number) => text("lucenesuite.client.searches.limit.values", { max });

/** The filter kinds a field supports, in the editor's order. */
export const kindsOf = (field: FieldOption | undefined) => filterKinds.filter((kind) => field?.kinds.includes(kind.value) ?? false);

/** A new row's kind on `field`: preselected when the field supports exactly one. */
export const defaultKind = (field: FieldOption | undefined): FilterKind | "" => {
  const kinds = kindsOf(field);
  return kinds.length === 1 ? kinds[0].value : "";
};

/** The fields by display name with the code name as secondary text, plus a stored field the definition no longer has. */
export const fieldOptions = (fields: readonly FieldOption[], current: string) => [
  ...fields.map((field) => ({ value: field.name, primary: field.displayName, secondary: field.name as string | undefined })),
  ...(current !== "" && !fields.some((field) => field.name === current)
    ? [{ value: current, primary: current, secondary: text("lucenesuite.client.searches.field.stale") as string | undefined }]
    : []),
];

/** What a row of a search's settings is: a show-only condition, a filter or a sort option. */
export type RowNoun = "condition" | "filter" | "sort";

/** The heading of a row: "Filter 2: Year"; the field's display name, else its stored name, once one is chosen. */
export const rowTitle = (noun: RowNoun, index: number, field: string, fields: readonly FieldOption[], label = "") => {
  const name = label.trim() || fields.find((f) => f.name === field)?.displayName || field;
  const number = index + 1;
  switch (noun) {
    case "condition":
      return name ? text("lucenesuite.client.searches.title.condition.named", { number, name }) : text("lucenesuite.client.searches.title.condition", { number });
    case "filter":
      return name ? text("lucenesuite.client.searches.title.filter.named", { number, name }) : text("lucenesuite.client.searches.title.filter", { number });
    case "sort":
      return name ? text("lucenesuite.client.searches.title.sort.named", { number, name }) : text("lucenesuite.client.searches.title.sort", { number });
  }
};

/** The SearchDraftArguments of the commands, from the form's (unsaved) values; `overrides` replaces members such as the editing component's own JSON. */
export const draftArguments = (values: Readonly<Record<string, unknown>> | undefined, overrides: Partial<SearchDraftArguments> = {}): SearchDraftArguments => {
  const raw = (name: string) => values?.[Object.keys(values).find((k) => k.toLowerCase() === name.toLowerCase()) ?? ""];
  const str = (name: string) => (typeof raw(name) === "string" ? (raw(name) as string) : null);
  const size = raw("PageSize");
  // The command binds an int?: anything but a whole number is sent as null, which the server reports as required.
  const pageSize =
    typeof size === "number" && Number.isInteger(size) ? size : typeof size === "string" && /^\d{1,9}$/.test(size.trim()) ? Number(size.trim()) : null;
  return {
    name: str("Name"),
    pageSize,
    track: raw("Track") !== false,
    titleField: str("TitleField"),
    urlField: str("UrlField"),
    summaryField: str("SummaryField"),
    showOnly: str("ShowOnly"),
    filters: str("Filters"),
    sorts: str("Sorts"),
    ...overrides,
  };
};

export interface SearchDraftArguments {
  readonly name: string | null;
  readonly pageSize: number | null;
  readonly track: boolean;
  readonly titleField: string | null;
  readonly urlField: string | null;
  readonly summaryField: string | null;
  readonly showOnly: string | null;
  readonly filters: string | null;
  readonly sorts: string | null;
}

/** The problems at or under one JSON member ("filters" keeps "filters" and "filters[2].label"). */
export const errorsAt = (errors: readonly RuleError[], member: string) =>
  errors.filter((error) => error.path === member || error.path.startsWith(`${member}[`));

/** The row of a path, for row-level errors: "filters[2].label" → "filters[2]"; null for a path outside rows. */
export const rowOf = (path: string) => /^[a-zA-Z]+\[\d+\]/.exec(path)?.[0] ?? null;

/** One answer of the FieldValues command, with the trimmed text it was asked for. */
export interface PickerResult {
  readonly search: string;
  readonly values: ReadonlyArray<{ readonly value: string; readonly count: number }>;
  /** The chosen values and the typed text no document has, as the server counted them: a value absent from the capped `values` may exist. */
  readonly missing: readonly string[];
  readonly error: string | null;
}

/**
 * The values a value picker lists: the chosen ones the index didn't return first, then the returned ones. A chosen value's count is 0 when
 * the server said no document has it, and null when it is unknown.
 */
export const pickerValues = ({ values, missing }: Pick<PickerResult, "values" | "missing">, chosen: readonly string[]) => [
  ...chosen
    .filter((value) => !values.some((item) => item.value === value))
    .map((value) => ({ value, count: missing.includes(value) ? 0 : (null as number | null) })),
  ...values.map((item) => ({ value: item.value, count: item.count as number | null })),
];

/** A listed value's checkbox text: the value with its document count, or marked when no document has it. */
export const pickerLabel = ({ value, count }: { readonly value: string; readonly count: number | null }, locale: string | undefined) =>
  count === null
    ? value
    : count === 0
      ? text("lucenesuite.client.searches.value.nodocuments", { value })
      : text("lucenesuite.client.common.labelcount", { label: value, number: formatCount(count, locale) });

/**
 * The typed text as a value to use, and whether no document has it. Null while the answer for this text is not loaded, and when the text is
 * empty, over the limit, listed or already chosen.
 */
export const typedValue = (
  search: string,
  result: PickerResult | undefined,
  chosen: readonly string[],
  maxLength: number,
): { readonly value: string; readonly missing: boolean } | null => {
  const value = search.trim();
  if (!result || result.error || result.search !== value || value === "" || value.length > maxLength) {
    return null;
  }
  return chosen.includes(value) || result.values.some((item) => item.value === value) ? null : { value, missing: result.missing.includes(value) };
};

/** Adds or removes a value; adding is refused (unchanged) once `max` values are chosen. */
export const toggleValue = (chosen: readonly string[], value: string, checked: boolean, max: number): string[] =>
  checked ? (chosen.includes(value) || chosen.length >= max ? [...chosen] : [...chosen, value]) : chosen.filter((v) => v !== value);

/** A Preview filter's query values after a change: none for an empty selection, so the key is left out like a visitor's URL. */
export const setPreviewValue = (values: Readonly<Record<string, readonly string[]>>, name: string, next: readonly string[]) => {
  const result: Record<string, readonly string[]> = { ...values };
  if (next.length === 0) {
    delete result[name];
  } else {
    result[name] = next;
  }
  return result;
};

/** A range's query value, "min..max" with an open side left empty; null when both sides are empty. */
export const rangeValue = (min: string, max: string) => (min.trim() === "" && max.trim() === "" ? null : `${min.trim()}..${max.trim()}`);

/** The ISO date (yyyy-MM-dd) of the day a UTC date picker shows; "" when it is cleared. */
export const toIsoDate = (date: Date | null): string => date?.toISOString().slice(0, 10) ?? "";

/** A UTC date picker's value for an ISO date; null for anything else, such as an empty bound. */
export const fromIsoDate = (iso: string): Date | null => {
  // An ISO date without a time is midnight UTC in every browser time zone.
  const date = new Date(/^\d{4}-\d{2}-\d{2}$/.test(iso) ? iso : NaN);
  return Number.isNaN(date.getTime()) ? null : date;
};

/** How many results Preview found, and how many of them it shows. */
export const resultCount = (total: number, shown: number, locale: string | undefined) => {
  const results = formatCount(total, locale);
  return total === shown
    ? text("lucenesuite.client.searches.results", { count: total, results })
    : text("lucenesuite.client.searches.results.first", { count: total, results, shown });
};

/** The messages of the problems in one row (`row` is "filters[2]"), joined; used for the problems no control of the row shows. */
export const rowMessages = (errors: readonly RuleError[], row: string) =>
  errors
    .filter((error) => rowOf(error.path) === row)
    .map((error) => error.message)
    .join(" ");

/** The messages of the problems outside every row (the whole list, or a path the editor doesn't know), joined. */
export const listMessages = (errors: readonly RuleError[]) =>
  errors
    .filter((error) => rowOf(error.path) === null)
    .map((error) => error.message)
    .join(" ");

/** A row's name in its buttons' accessible names, unique on the page: "filter 2 (Year)"; "filter 2" until a field is chosen. */
export const rowName = (noun: RowNoun, index: number, field: string, fields: readonly FieldOption[], label = "") => {
  const name = label.trim() || fields.find((f) => f.name === field)?.displayName || field;
  const number = index + 1;
  switch (noun) {
    case "condition":
      return name ? text("lucenesuite.client.searches.name.condition.named", { number, name }) : text("lucenesuite.client.searches.name.condition", { number });
    case "filter":
      return name ? text("lucenesuite.client.searches.name.filter.named", { number, name }) : text("lucenesuite.client.searches.name.filter", { number });
    case "sort":
      return name ? text("lucenesuite.client.searches.name.sort.named", { number, name }) : text("lucenesuite.client.searches.name.sort", { number });
  }
};
