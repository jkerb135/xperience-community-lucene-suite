import type { FocusEvent } from "react";
import { text } from "../text.ts";
import { removeAt, replaceAt, type RuleError } from "./state.ts";

/** Whether any or all of a rule's groups, or of a group's conditions, must match. */
export type Match = "any" | "all";

/** One condition: its registered type and settings, kept as stored. `key` identifies it in the editor only and is never saved. */
export interface ConditionEntry {
  readonly key: number;
  readonly type: string;
  readonly properties?: unknown;
}

/** A group of conditions combined by its own match. `key` identifies it in the editor only. */
export interface ConditionGroup {
  readonly key: number;
  readonly match: Match;
  readonly conditions: readonly ConditionEntry[];
}

/** A rule's conditions in the grouped shape the server stores. */
export interface ConditionsModel {
  readonly match: Match;
  readonly groups: readonly ConditionGroup[];
}

/** The identifiers of the built-in conditions, which have their own controls. */
export const PRESET = {
  queryText: "LuceneSuite.QueryText",
  facet: "LuceneSuite.Facet",
  contactGroup: "LuceneSuite.ContactGroup",
  signedInMember: "LuceneSuite.SignedInMember",
  memberRole: "LuceneSuite.MemberRole",
  queryMatchesField: "LuceneSuite.QueryMatchesField",
} as const;

/** A rule without conditions; it fires on every search. */
export const EMPTY: ConditionsModel = { match: "any", groups: [] };

let lastKey = 0;

/** A key no other group or condition of this page has. */
const nextKey = () => ++lastKey;

/** A stored value as an object's members; anything else reads as none. */
export const record = (value: unknown): Readonly<Record<string, unknown>> =>
  value && typeof value === "object" && !Array.isArray(value) ? (value as Record<string, unknown>) : {};

/** A stored match; absent or anything but "all" is any, as the server reads it. */
const matchOf = (value: unknown): Match => (typeof value === "string" && value.toLowerCase() === "all" ? "all" : "any");

/** A stored list; anything else reads as empty. */
const list = (value: unknown): unknown[] => (Array.isArray(value) ? value : []);

/**
 * Reads the conditions field's JSON.
 * @param json The field's value; blank or an empty list is a rule without conditions.
 * @returns The conditions with fresh keys, or null when the value is not readable in the grouped shape (the editor then leaves it as stored).
 */
export const parseConditions = (json: string | undefined): ConditionsModel | null => {
  let parsed: unknown;
  try {
    parsed = json?.trim() ? JSON.parse(json) : {};
  } catch {
    return null;
  }

  if (Array.isArray(parsed) && parsed.length === 0) {
    return EMPTY;
  }

  const root = record(parsed);
  if (Array.isArray(parsed) || parsed === null || typeof parsed !== "object" || (root.groups !== undefined && !Array.isArray(root.groups))) {
    return null;
  }

  return {
    match: matchOf(root.match),
    groups: list(root.groups).map((group) => ({
      key: nextKey(),
      match: matchOf(record(group).match),
      conditions: list(record(group).conditions).map((entry) => {
        const type = record(entry).type;
        return { key: nextKey(), type: typeof type === "string" ? type : "", properties: record(entry).properties };
      }),
    })),
  };
};

/**
 * Writes conditions in the grouped shape; entries keep their stored settings as they are, and a group's or condition's index in the
 * JSON is its index in the editor, so server error paths point at it directly.
 * @param model The conditions.
 * @returns The field's JSON.
 */
export const serializeConditions = (model: ConditionsModel): string =>
  JSON.stringify({
    match: model.match,
    groups: model.groups.map((group) => ({
      match: group.match,
      conditions: group.conditions.map((entry) => (entry.properties === undefined ? { type: entry.type } : { type: entry.type, properties: entry.properties })),
    })),
  });

/**
 * The settings a new condition of a type starts with: an empty value to fill in for the built-in ones, the type's defaults for any other.
 * @param type The type's identifier.
 * @returns The settings, or undefined for the type's defaults.
 */
export const initialProperties = (type: string): unknown => {
  switch (type) {
    case PRESET.queryText:
      return { anchoring: "contains", pattern: "" };
    case PRESET.facet:
      return { dimension: "", value: "" };
    case PRESET.contactGroup:
      return { contactGroups: [""] };
    case PRESET.memberRole:
      return { memberRoles: [""] };
    case PRESET.queryMatchesField:
      return { field: "" };
    default:
      return undefined;
  }
};

/**
 * A new condition of a type, with its initial settings.
 * @param type The type's identifier.
 * @param properties The settings; the type's initial ones when left out.
 * @returns The condition.
 */
export const newCondition = (type: string, properties: unknown = initialProperties(type)): ConditionEntry => ({ key: nextKey(), type, properties });

/** Conditions after adding a group, matched by all of its conditions, that holds one condition. */
export const addGroup = (model: ConditionsModel, entry: ConditionEntry): ConditionsModel => ({
  ...model,
  groups: [...model.groups, { key: nextKey(), match: "all", conditions: [entry] }],
});

/** Conditions after changing one group. */
const updateGroup = (model: ConditionsModel, g: number, change: (group: ConditionGroup) => ConditionGroup): ConditionsModel => ({
  ...model,
  groups: replaceAt(model.groups, g, change(model.groups[g])),
});

/** Conditions after appending a condition to group `g`. */
export const addCondition = (model: ConditionsModel, g: number, entry: ConditionEntry): ConditionsModel =>
  updateGroup(model, g, (group) => ({ ...group, conditions: [...group.conditions, entry] }));

/** Conditions after removing group `g`. */
export const removeGroup = (model: ConditionsModel, g: number): ConditionsModel => ({ ...model, groups: removeAt(model.groups, g) });

/** Conditions after removing condition `c` of group `g`; removing a group's last condition removes the group, as no empty group is kept. */
export const removeCondition = (model: ConditionsModel, g: number, c: number): ConditionsModel =>
  model.groups[g].conditions.length === 1 ? removeGroup(model, g) : updateGroup(model, g, (group) => ({ ...group, conditions: removeAt(group.conditions, c) }));

/** Conditions after changing how group `g` combines its conditions. */
export const setGroupMatch = (model: ConditionsModel, g: number, match: Match): ConditionsModel => updateGroup(model, g, (group) => ({ ...group, match }));

/** Conditions after replacing the settings of condition `c` of group `g`. */
export const setProperties = (model: ConditionsModel, g: number, c: number, properties: unknown): ConditionsModel =>
  updateGroup(model, g, (group) => ({ ...group, conditions: replaceAt(group.conditions, c, { ...group.conditions[c], properties }) }));

/** How many conditions the rule has across its groups. */
export const conditionCount = (model: ConditionsModel) => model.groups.reduce((count, group) => count + group.conditions.length, 0);

/** The word on the operator line between parts combined by `match`: all of them is "And", any of them is "Or". */
export const operatorOf = (match: Match): "And" | "Or" => (match === "all" ? "And" : "Or");

/** The Any/All choices of the operator sentences, worded in the admin's language. */
export const matchOptions = (): ReadonlyArray<{ readonly value: Match; readonly label: string }> => [
  { value: "any", label: text("lucenesuite.client.rules.match.any") },
  { value: "all", label: text("lucenesuite.client.rules.match.all") },
];

/** The query text condition's choices of how the query must match its words. */
export const anchoringOptions = (): ReadonlyArray<{ readonly value: string; readonly label: string }> => [
  { value: "is", label: text("lucenesuite.client.rules.anchoring.is") },
  { value: "startsWith", label: text("lucenesuite.client.rules.anchoring.startswith") },
  { value: "endsWith", label: text("lucenesuite.client.rules.anchoring.endswith") },
  { value: "contains", label: text("lucenesuite.client.rules.anchoring.contains") },
];

/** The rule edit pages' IndexFields command answer. */
export interface IndexFieldsResult {
  readonly fields: string[];
  readonly readable: boolean;
}

/**
 * How the "query matches a field" condition asks for its field: a disabled select while the index's fields load, a select of them once
 * listed, and a text input when the index lists none (never built, or emptied) or could not be read.
 * @param result The IndexFields answer: undefined while loading, null when the command failed.
 */
export const fieldControl = (result: IndexFieldsResult | null | undefined): "loading" | "select" | "input" =>
  result === undefined ? "loading" : result?.readable && Array.isArray(result.fields) && result.fields.length > 0 ? "select" : "input";

/**
 * The path of a condition's setting below the condition, as server errors name it.
 * @param field The setting's path below the settings, such as "pattern" or "contactGroups[1]".
 */
export const settingPath = (field: string) => ["properties", field].join(".");

/** A server error of one condition, with its path below the condition, such as "properties.pattern" ("" for the condition itself). */
export interface EntryError extends RuleError {
  readonly field: string;
}

/**
 * Sorts the server's errors of the conditions JSON by where they show: on a condition, under a group's operator row, or under the field.
 * @param errors The errors, with paths such as "groups[0].conditions[1].properties.pattern".
 * @returns Lookups of a condition's and a group's errors, and the errors of the whole field.
 */
export const partitionConditionErrors = (errors: readonly RuleError[]) => {
  const entries = new Map<string, EntryError[]>();
  const groups = new Map<number, RuleError[]>();
  const field: RuleError[] = [];
  for (const error of errors) {
    const entry = /^groups\[(\d+)\]\.conditions\[(\d+)\](?:\.(.+))?$/.exec(error.path);
    const group = /^groups\[(\d+)\](?:\..+)?$/.exec(error.path);
    if (entry) {
      const key = `${entry[1]}/${entry[2]}`;
      entries.set(key, [...(entries.get(key) ?? []), { ...error, field: entry[3] ?? "" }]);
    } else if (group) {
      groups.set(Number(group[1]), [...(groups.get(Number(group[1])) ?? []), error]);
    } else {
      field.push(error);
    }
  }

  return {
    entry: (g: number, c: number): readonly EntryError[] => entries.get(`${g}/${c}`) ?? [],
    group: (g: number): readonly RuleError[] => groups.get(g) ?? [],
    field,
  };
};

/**
 * A .NET property name as the server stores it in a condition's settings (System.Text.Json's camel case: "MinimumResults" is
 * "minimumResults", "URLValue" is "urlValue").
 * @param name The property name of a form item.
 * @returns The stored member name.
 */
export const jsonName = (name: string): string => {
  if (name === "" || name[0] === name[0].toLowerCase()) {
    return name;
  }

  const chars = [...name];
  const upper = (c: string) => c !== c.toLowerCase();
  for (let i = 0; i < chars.length; i++) {
    if (i === 1 && !upper(chars[i])) {
      break;
    }

    // Stops before the last capital of a leading run, which starts the next word.
    if (i > 0 && i + 1 < chars.length && !upper(chars[i + 1])) {
      if (chars[i + 1] === " ") {
        chars[i] = chars[i].toLowerCase();
      }

      break;
    }

    chars[i] = chars[i].toLowerCase();
  }

  return chars.join("");
};

/**
 * A developer's condition's settings with the editor's edits applied: stored members kept as they are, each edited field written under its
 * stored name, so a field the editor never touched is saved byte for byte.
 * @param stored The stored settings.
 * @param edits Edited values by form field name.
 * @returns The settings to save.
 */
export const withEdits = (stored: unknown, edits: Readonly<Record<string, unknown>>): Record<string, unknown> => ({
  ...record(stored),
  ...Object.fromEntries(Object.entries(edits).map(([name, value]) => [jsonName(name), value])),
});

/** What a built-in condition's controls get from the conditions component. */
export interface EntryControlProps {
  /** The condition's stored settings. */
  readonly properties: Readonly<Record<string, unknown>>;
  /** Saves new settings. */
  readonly onChange: (properties: Record<string, unknown>) => void;
  readonly editable: boolean;
  /** A page-unique id for a control of this condition. */
  readonly id: (suffix: string) => string;
  /** The error props of the control editing `field`, a path below the settings such as "pattern" or "contactGroups[1]". */
  readonly error: (field: string) => { invalid: boolean; validationMessage?: string; onBlur: (event: FocusEvent<HTMLElement>) => void };
  /** Marks `field` as left, so its error may show. */
  readonly touch: (field: string) => void;
  /** A blur handler that marks `field` as left without showing its error on this control. */
  readonly leave: (field: string) => (event: FocusEvent<HTMLElement>) => void;
}
