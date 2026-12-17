import { contextLabel, type ContactGroup } from "../query-tester/compare.ts";
import type { Facet } from "../query-tester/state.ts";
import { formatCount, text } from "../text.ts";

export type Anchoring = "any" | "is" | "startsWith" | "endsWith" | "contains";

export interface FacetRow {
  readonly dimension: string;
  readonly value: string;
}

export interface ConditionRow {
  readonly anchoring: Anchoring;
  readonly pattern: string;
  readonly facets: readonly FacetRow[];
  readonly contexts: readonly string[];
}

export interface BoostRow {
  readonly field: string;
  readonly value: string;
  readonly strength: string;
}

export interface RuleError {
  readonly path: string;
  readonly message: string;
}

export const anchoringOptions: ReadonlyArray<{ readonly value: Anchoring; readonly label: string }> = [
  {
    value: "any",
    get label() {
      return text("lucenesuite.client.rules.anchoring.any");
    },
  },
  {
    value: "is",
    get label() {
      return text("lucenesuite.client.rules.anchoring.is");
    },
  },
  {
    value: "startsWith",
    get label() {
      return text("lucenesuite.client.rules.anchoring.startswith");
    },
  },
  {
    value: "endsWith",
    get label() {
      return text("lucenesuite.client.rules.anchoring.endswith");
    },
  },
  {
    value: "contains",
    get label() {
      return text("lucenesuite.client.rules.anchoring.contains");
    },
  },
];

export const emptyCondition: ConditionRow = { anchoring: "contains", pattern: "", facets: [], contexts: [] };
export const emptyBoost: BoostRow = { field: "", value: "", strength: "10" };

/** A stored value as text; anything but a string reads as empty. */
const asString = (value: unknown) => (typeof value === "string" ? value : "");
const parseArray = (json: string | undefined): unknown[] => {
  try {
    const parsed: unknown = JSON.parse(json?.trim() ? json : "[]");
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
};
const record = (value: unknown): Record<string, unknown> => (value && typeof value === "object" ? (value as Record<string, unknown>) : {});

export const parseConditions = (json: string | undefined): ConditionRow[] =>
  parseArray(json).map((item) => {
    const condition = record(item);
    const anchoring = anchoringOptions.some((o) => o.value === condition.anchoring) ? (condition.anchoring as Anchoring) : "any";
    return {
      anchoring: typeof condition.pattern === "string" ? anchoring : "any",
      pattern: asString(condition.pattern),
      facets: (Array.isArray(condition.facets) ? condition.facets : []).map((f) => ({ dimension: asString(record(f).dimension), value: asString(record(f).value) })),
      contexts: (Array.isArray(condition.contexts) ? condition.contexts : []).map(asString),
    };
  });

// Row i serializes to conditions[i], so server error paths index the rows directly.
export const serializeConditions = (rows: readonly ConditionRow[]): string =>
  JSON.stringify(
    rows.map((row) => ({
      ...(row.anchoring === "any" ? {} : { anchoring: row.anchoring, pattern: row.pattern }),
      ...(row.facets.length ? { facets: row.facets } : {}),
      ...(row.contexts.length ? { contexts: row.contexts } : {}),
    })),
  );

export const parseBoosts = (json: string | undefined): BoostRow[] =>
  parseArray(json).map((item) => {
    const boost = record(item);
    return { field: asString(boost.field), value: asString(boost.value), strength: boost.strength === undefined ? "" : String(boost.strength) };
  });

// A non-integer strength is sent as typed, so the server reports it on the strength control.
export const serializeBoosts = (rows: readonly BoostRow[]): string =>
  JSON.stringify(
    rows.map((row) => ({
      field: row.field,
      value: row.value,
      strength: /^-?\d+$/.test(row.strength.trim()) ? Number(row.strength.trim()) : row.strength,
    })),
  );

/** Every path a conditions control shows errors for. */
export const conditionControlPaths = (rows: readonly ConditionRow[]): string[] =>
  rows.flatMap((row, i) => [
    `conditions[${i}].anchoring`,
    `conditions[${i}].pattern`,
    `conditions[${i}].facets`,
    `conditions[${i}].contexts`,
    ...row.facets.flatMap((_, j) => [`conditions[${i}].facets[${j}].dimension`, `conditions[${i}].facets[${j}].value`]),
    ...row.contexts.map((_, j) => `conditions[${i}].contexts[${j}]`),
  ]);

/** Every path a boosts control shows errors for; a row-level error (duplicate) shows on its value. */
export const boostControlPaths = (rows: readonly BoostRow[]): string[] =>
  rows.flatMap((_, i) => [`actions.boosts[${i}].field`, `actions.boosts[${i}].value`, `actions.boosts[${i}].strength`]);

export const boostAlias = (path: string) => (/^actions\.boosts\[\d+\]$/.test(path) ? `${path}.value` : path);

/** Splits errors into per-control messages and the rest, which the component lists in a notification bar. */
export const partitionErrors = (errors: readonly RuleError[], controlPaths: readonly string[], alias: (path: string) => string = (p) => p) => {
  const known = new Set(controlPaths);
  const byPath = new Map<string, string>();
  const unmatched: RuleError[] = [];
  for (const error of errors) {
    const path = alias(error.path);
    if (known.has(path)) {
      byPath.set(path, byPath.has(path) ? `${byPath.get(path)} ${error.message}` : error.message);
    } else {
      unmatched.push(error);
    }
  }
  return { byPath, unmatched };
};

export const replaceAt = <T>(items: readonly T[], index: number, item: T): T[] => items.map((existing, i) => (i === index ? item : existing));
export const removeAt = <T>(items: readonly T[], index: number): T[] => items.filter((_, i) => i !== index);
export const canAdd = (count: number, limit: number) => count < limit;

/** What an "Add …" button adds, and to what: a rule's conditions, a condition's facets, and so on. */
export type LimitedList = "conditions" | "groups" | "facets" | "contexts" | "boosts" | "pins" | "hides";

/**
 * Why an "Add …" button is disabled: null below the limit, else a sentence such as "A rule can have up to 25 conditions."
 * @param count How many there are now.
 * @param limit The most the server accepts.
 * @param list What is limited.
 * @param locale The admin's formatting culture for the numbers.
 */
export const limitText = (count: number, limit: number, list: LimitedList, locale: string | undefined): string | null => {
  if (canAdd(count, limit)) {
    return null;
  }
  const max = formatCount(limit, locale);
  switch (list) {
    case "conditions":
      return text("lucenesuite.client.rules.limit.conditions", { max });
    case "groups":
      return text("lucenesuite.client.rules.limit.groups", { max });
    case "facets":
      return text("lucenesuite.client.rules.limit.facets", { max });
    case "contexts":
      return text("lucenesuite.client.rules.limit.contexts", { max });
    case "boosts":
      return text("lucenesuite.client.rules.limit.boosts", { max });
    case "pins":
      return text("lucenesuite.client.rules.limit.pins", { max });
    case "hides":
      return text("lucenesuite.client.rules.limit.hides", { max });
  }
};

/** The word shown before a part of a condition; null where no part comes before it. */
export type ConditionOperator = "And" | "Or" | null;

/**
 * The operator before each facet and each visitor context of a condition, as the server matches them: the text (when the
 * condition has one), every facet and at least one of the contexts must match. "Any query" adds no text part, so nothing
 * stands before the first part that follows it.
 * @param row The condition.
 * @returns One operator per facet and one per context, in display order.
 */
export const conditionOperators = (row: ConditionRow): { readonly facets: ConditionOperator[]; readonly contexts: ConditionOperator[] } => {
  const hasText = row.anchoring !== "any";
  return {
    facets: row.facets.map((_, j) => (hasText || j > 0 ? "And" : null)),
    contexts: row.contexts.map((_, j) => (j > 0 ? "Or" : hasText || row.facets.length > 0 ? "And" : null)),
  };
};

/** The word the operator line shows for an operator, in the admin's language. */
export const operatorText = (operator: "And" | "Or") =>
  operator === "And" ? text("lucenesuite.client.rules.operator.and") : text("lucenesuite.client.rules.operator.or");

/** A rule without conditions fires on every search (RuleEngine), so the Conditions section warns while the list is empty; saving stays allowed. */
export const conditionsWarning = (rows: readonly ConditionRow[]): string | null =>
  rows.length === 0 ? text("lucenesuite.client.rules.noconditions") : null;

/** Calls `run` after `delayMs` of quiet; a newer call cancels the pending one. */
export const debounce = <A extends unknown[]>(run: (...args: A) => void, delayMs: number) => {
  let timer: ReturnType<typeof setTimeout> | undefined;
  return (...args: A) => {
    if (timer !== undefined) {
      clearTimeout(timer);
    }
    timer = setTimeout(() => run(...args), delayMs);
  };
};

export interface PinRow {
  readonly itemGuid: string;
  readonly position: string;
}

/** An indexed item as the Search and Describe commands return it. */
export interface RuleItem {
  readonly itemGuid: string;
  readonly title: string;
  readonly contentType: string | null;
}

export const sameGuid = (guid: string) => guid.toLowerCase();

export const parsePins = (json: string | undefined): PinRow[] =>
  parseArray(json).map((item) => {
    const pin = record(item);
    return { itemGuid: asString(pin.itemGuid), position: pin.position === undefined ? "" : String(pin.position) };
  });

// Like boosts, a non-integer position is sent as typed so the server reports it on the position control.
export const serializePins = (rows: readonly PinRow[]): string =>
  JSON.stringify(
    rows.map((row) => ({
      itemGuid: row.itemGuid,
      position: /^\d+$/.test(row.position.trim()) ? Number(row.position.trim()) : row.position,
    })),
  );

export const parseHides = (json: string | undefined): string[] => parseArray(json).map(asString);
export const serializeHides = (guids: readonly string[]): string => JSON.stringify(guids);

/** The `count` lowest positions from 1 that are not taken. */
export const nextFreePositions = (taken: readonly number[], count: number): number[] => {
  const used = new Set(taken);
  const free: number[] = [];
  for (let position = 1; free.length < count; position++) {
    if (!used.has(position)) {
      free.push(position);
    }
  }
  return free;
};

/** Appends pins for items not pinned yet, at the next free positions, in the order chosen. */
export const addPins = (rows: readonly PinRow[], guids: readonly string[]): PinRow[] => {
  const pinned = new Set(rows.map((row) => sameGuid(row.itemGuid)));
  const fresh = guids.filter((guid, i) => !pinned.has(sameGuid(guid)) && guids.findIndex((g) => sameGuid(g) === sameGuid(guid)) === i);
  const taken = rows.map((row) => Number(row.position.trim())).filter((position) => Number.isInteger(position));
  const positions = nextFreePositions(taken, fresh.length);
  return [...rows, ...fresh.map((itemGuid, i) => ({ itemGuid, position: String(positions[i]) }))];
};

/** Appends hides for items not hidden yet, in the order chosen. */
export const addHides = (hides: readonly string[], guids: readonly string[]): string[] => {
  const result = [...hides];
  for (const guid of guids) {
    if (!result.some((existing) => sameGuid(existing) === sameGuid(guid))) {
      result.push(guid);
    }
  }
  return result;
};

/** How the picker shows a result: already in this list (checked), in the other list, or free to choose. */
export const pickerRow = (guid: string, selected: ReadonlySet<string>, added: ReadonlySet<string>, excluded: ReadonlySet<string>, excludedNote: string) => {
  const key = sameGuid(guid);
  if (added.has(key)) {
    return { checked: true, disabled: true, note: text("lucenesuite.client.items.picker.added") };
  }
  if (excluded.has(key)) {
    return { checked: false, disabled: true, note: excludedNote };
  }
  return { checked: selected.has(key), disabled: false, note: undefined };
};

export const toggleItem = (selected: ReadonlySet<string>, guid: string, checked: boolean): Set<string> => {
  const next = new Set(selected);
  if (checked) {
    next.add(sameGuid(guid));
  } else {
    next.delete(sameGuid(guid));
  }
  return next;
};

/** Every path a pins control shows errors for; a row-level error shows on the item. */
export const pinControlPaths = (rows: readonly PinRow[]): string[] =>
  rows.flatMap((_, i) => [`actions.pins[${i}].position`, `actions.pins[${i}].itemGuid`]);

export const pinAlias = (path: string) => (/^actions\.pins\[\d+\]$/.test(path) ? `${path}.itemGuid` : path);

export const hideControlPaths = (hides: readonly string[]): string[] => hides.map((_, i) => `actions.hides[${i}]`);

/** A form field's value by name, ignoring case (the form runtime's key casing is the server's property name). */
export const fieldValue = (values: Readonly<Record<string, unknown>> | undefined, name: string): string | undefined => {
  const key = Object.keys(values ?? {}).find((k) => k.toLowerCase() === name.toLowerCase());
  const value = key === undefined ? undefined : values?.[key];
  return typeof value === "string" ? value : undefined;
};

/**
 * Whether a server error at `path` may show: after a failed save (the field is invalid), or once the user left the
 * control or a group containing it. "" stands for the whole component; "conditions[0]" covers "conditions[0].facets".
 */
export const isShown = (path: string, touched: ReadonlySet<string>, invalid: boolean): boolean =>
  invalid || [...touched].some((t) => t === "" || path === t || path.startsWith(`${t}.`) || path.startsWith(`${t}[`));

/**
 * Select value of the "Custom context…" / "Other value…" options. Whitespace only, which the server never stores as a context
 * or a facet value, so it can never be mistaken for a stored one.
 */
export const TYPED = " ";

/** How a context row shows: a contact group, a typed context (Input revealed), or nothing chosen yet. */
export const contextChoice = (value: string, groups: readonly ContactGroup[], typed: boolean): "group" | "custom" | "none" =>
  !typed && groups.some((group) => group.name === value) ? "group" : typed || value !== "" ? "custom" : "none";

export const contextSelectValue = (value: string, groups: readonly ContactGroup[], typed: boolean) => {
  const choice = contextChoice(value, groups, typed);
  return choice === "group" ? value : choice === "custom" ? TYPED : "";
};

/** The stored context after the user picks `selected`: "Custom context…" keeps a typed value and starts empty from a group. */
export const contextFromSelect = (selected: string | undefined, current: string, groups: readonly ContactGroup[]) =>
  selected === TYPED
    ? { value: groups.some((group) => group.name === current) ? "" : current, typed: true }
    : { value: selected ?? "", typed: false };

export const contextOptions = (groups: readonly ContactGroup[]) => [
  ...groups.map((group) => ({ value: group.name, primary: contextLabel(group.name, groups), secondary: text("lucenesuite.client.rules.context.group") })),
  { value: TYPED, primary: text("lucenesuite.client.rules.context.custom.option"), secondary: undefined },
];

const listed = (dimension: string, value: string, facets: readonly Facet[] | undefined) =>
  facets?.find((facet) => facet.dimension === dimension)?.values.some((v) => v.label === value) ?? false;

/** How a facet value shows: one the index reports, a stored one it no longer reports, a typed one (Input revealed), or none. */
export const facetChoice = (dimension: string, value: string, facets: readonly Facet[], typed: boolean): "listed" | "stale" | "other" | "none" =>
  typed ? "other" : value === "" ? "none" : listed(dimension, value, facets) ? "listed" : "stale";

export const facetSelectValue = (dimension: string, value: string, facets: readonly Facet[], typed: boolean) =>
  facetChoice(dimension, value, facets, typed) === "other" ? TYPED : value;

/** The stored facet value after the user picks `selected`: "Other value…" keeps a value the index doesn't list and starts empty from a listed one. */
export const facetFromSelect = (selected: string | undefined, dimension: string, current: string, facets: readonly Facet[]) =>
  selected === TYPED ? { value: listed(dimension, current, facets) ? "" : current, typed: true } : { value: selected ?? "", typed: false };

/** The note on a stored facet or value the index no longer reports. */
const stale = () => text("lucenesuite.client.rules.facet.stale");

/** The index's dimensions, plus a stored one it no longer reports. `facets` undefined (still loading) labels nothing as stale. */
export const dimensionOptions = (dimension: string, facets: readonly Facet[] | undefined) => [
  ...(facets ?? []).map((facet) => ({ value: facet.dimension, primary: facet.dimension, secondary: undefined as string | undefined })),
  ...(dimension !== "" && !facets?.some((facet) => facet.dimension === dimension)
    ? [{ value: dimension, primary: dimension, secondary: facets ? stale() : undefined }]
    : []),
];

/** The dimension's values with counts, a stored value the index no longer reports, then "Other value…". */
export const facetValueOptions = (dimension: string, value: string, facets: readonly Facet[] | undefined, typed: boolean, locale: string | undefined) => [
  ...(facets?.find((facet) => facet.dimension === dimension)?.values ?? []).map((v) => ({
    value: v.label,
    primary: v.label,
    secondary: formatCount(v.count, locale) as string | undefined,
  })),
  ...(!typed && value !== "" && !listed(dimension, value, facets) ? [{ value, primary: value, secondary: facets ? stale() : undefined }] : []),
  { value: TYPED, primary: text("lucenesuite.client.rules.facet.other"), secondary: undefined },
];

/** The Status command's arguments from the form's values: a picked Date as its instant, a server string untouched (the server knows its time zone). */
export const statusArguments = (values: Readonly<Record<string, unknown>> | undefined) => {
  const raw = (name: string) => values?.[Object.keys(values).find((k) => k.toLowerCase() === name.toLowerCase()) ?? ""];
  const date = (value: unknown) => (value instanceof Date ? (isNaN(value.getTime()) ? null : value.toISOString()) : typeof value === "string" && value !== "" ? value : null);
  return { enabled: raw("Enabled") === true, validFromUtc: date(raw("ValidFrom")), validUntilUtc: date(raw("ValidUntil")) };
};

/** Input types whose Enter key is a button press, not a form submission. */
const BUTTON_TYPES = new Set(["button", "submit", "reset", "image"]);

/**
 * Whether a key press would submit the page's form by implicit submission: Enter in an input that is not a button. Form components'
 * own inputs, and those of the side panels they open, sit inside the native edit form, so Enter there must not save the form.
 */
export const submitsPageForm = (key: string, target: { readonly tagName?: string; readonly type?: string } | null) =>
  key === "Enter" && target?.tagName === "INPUT" && !BUTTON_TYPES.has((target.type || "text").toLowerCase());
