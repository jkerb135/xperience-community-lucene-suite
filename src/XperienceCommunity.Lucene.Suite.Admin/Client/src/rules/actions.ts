import type { FocusEvent } from "react";
import { record, type EntryError } from "./conditions.ts";
import { nextFreePositions, sameGuid, type RuleError } from "./state.ts";

/** The identifiers of the built-in actions, which share one card per type. */
export const ACTION = {
  pin: "LuceneSuite.Pin",
  hide: "LuceneSuite.Hide",
  boost: "LuceneSuite.Boost",
  customData: "LuceneSuite.CustomData",
} as const;

/**
 * One action: its registered type and settings, kept as stored. `key` identifies it in the editor only; `draft` is custom data text that
 * is not a JSON value yet. Neither is saved.
 */
export interface ActionEntry {
  readonly key: number;
  readonly type: string;
  readonly properties?: unknown;
  readonly draft?: string;
}

/** A card of the actions editor: every action of one built-in type, or one action of any other type. */
export interface ActionCard {
  /** The built-in type's identifier, or the single action's key. */
  readonly key: string;
  readonly type: string;
  /** Positions of the card's actions in the list. */
  readonly indexes: readonly number[];
}

let lastKey = 0;

/** Whether `type` is the built-in action `preset`; identifiers ignore case, as the server reads them. */
export const isType = (type: string, preset: string) => type.toLowerCase() === preset.toLowerCase();

/** The built-in action `type` names, or undefined for a developer's or unknown type. */
export const builtIn = (type: string) => Object.values(ACTION).find((preset) => isType(type, preset));

/**
 * A new action with a key no other action of this page has.
 * @param type The registered type.
 * @param properties Its settings; undefined for a developer's type, whose form fills them.
 */
export const newAction = (type: string, properties?: unknown): ActionEntry => ({ key: ++lastKey, type, properties });

/**
 * Reads the actions field's JSON.
 * @param json The field's value; blank is no actions.
 * @returns The actions with fresh keys, or null when the value is not a list of typed actions (the editor then leaves it as stored).
 */
export const parseActions = (json: string | undefined): ActionEntry[] | null => {
  let parsed: unknown;
  try {
    parsed = JSON.parse(json?.trim() ? json : "[]");
  } catch {
    return null;
  }

  if (!Array.isArray(parsed)) {
    return null;
  }

  return parsed.map((item) => {
    const entry = record(item);
    return entry.properties === undefined ? newAction(String(entry.type ?? "")) : newAction(String(entry.type ?? ""), entry.properties);
  });
};

/** The actions as the field posts them: type and settings, in the editor's order. */
export const serializeActions = (entries: readonly ActionEntry[]): string =>
  JSON.stringify(entries.map((entry) => (entry.properties === undefined ? { type: entry.type } : { type: entry.type, properties: entry.properties })));

/**
 * The editor's cards in the order their first action appears: one per built-in type present, then one per action of any other type.
 * @param entries The actions.
 */
export const actionCards = (entries: readonly ActionEntry[]): ActionCard[] => {
  const cards: ActionCard[] = [];
  entries.forEach((entry, index) => {
    const preset = builtIn(entry.type);
    const shared = preset && cards.find((card) => card.key === preset);
    if (shared) {
      (shared.indexes as number[]).push(index);
    } else {
      cards.push({ key: preset ?? String(entry.key), type: preset ?? entry.type, indexes: [index] });
    }
  });
  return cards;
};

/** The actions of one built-in type, with their positions in the list. */
export const ofType = (entries: readonly ActionEntry[], preset: string) =>
  entries.flatMap((entry, index) => (isType(entry.type, preset) ? [{ entry, index }] : []));

/** Whether a stored pin respects the applied filters; absent is true, as the server reads it. */
const respects = (pin: ActionEntry) => record(pin.properties).respectFilters !== false;

/**
 * The pins card's "must match the applied filters" checkbox: true or false when every pin agrees (true without pins), null when they differ.
 * @param entries The actions.
 */
export const respectFilters = (entries: readonly ActionEntry[]): boolean | null => {
  const values = new Set(ofType(entries, ACTION.pin).map(({ entry }) => respects(entry)));
  return values.size > 1 ? null : !values.has(false);
};

/** Sets every pin's filter setting; the checkbox is the only control that changes it. */
export const setRespectFilters = (entries: readonly ActionEntry[], value: boolean): ActionEntry[] =>
  entries.map((entry) => (isType(entry.type, ACTION.pin) ? { ...entry, properties: { ...record(entry.properties), respectFilters: value } } : entry));

/**
 * Appends pins for items not pinned yet, at the lowest free positions, in the order chosen. They take the pins' common filter setting,
 * or the default (true) while the pins differ.
 * @param entries The actions.
 * @param guids The chosen items.
 */
export const addPins = (entries: readonly ActionEntry[], guids: readonly string[]): ActionEntry[] => {
  const pins = ofType(entries, ACTION.pin).map(({ entry }) => record(entry.properties));
  const fresh = fresher(pins.map((pin) => String(pin.itemGuid ?? "")), guids);
  const positions = nextFreePositions(pins.map((pin) => Number(pin.position)).filter(Number.isInteger), fresh.length);
  const respect = respectFilters(entries) ?? true;
  return [...entries, ...fresh.map((itemGuid, i) => newAction(ACTION.pin, { itemGuid, position: positions[i], respectFilters: respect }))];
};

/**
 * Appends hides for items not hidden yet, in the order chosen.
 * @param entries The actions.
 * @param guids The chosen items.
 */
export const addHides = (entries: readonly ActionEntry[], guids: readonly string[]): ActionEntry[] => {
  const hidden = ofType(entries, ACTION.hide).map(({ entry }) => String(record(entry.properties).itemGuid ?? ""));
  return [...entries, ...fresher(hidden, guids).map((itemGuid) => newAction(ACTION.hide, { itemGuid }))];
};

/** The chosen items that are not in `existing`, each once, in the order chosen. */
const fresher = (existing: readonly string[], guids: readonly string[]) => {
  const seen = new Set(existing.map(sameGuid));
  return guids.filter((guid) => !seen.has(sameGuid(guid)) && seen.add(sameGuid(guid)));
};

/** A new boost row's settings. */
export const newBoost = () => newAction(ACTION.boost, { field: "", value: "", strength: 10 });

/**
 * A number field's text as the server reads it: an integer as a number, anything else as typed so the server reports it on the field.
 * @param text The typed text.
 */
export const integerOrText = (text: string): number | string => (/^-?\d+$/.test(text.trim()) ? Number(text.trim()) : text);

/** The text the custom data box shows: the draft being typed, or the stored data as indented JSON. */
export const customDataText = (entry: ActionEntry) => {
  const data = record(entry.properties).data;
  return entry.draft ?? (data === undefined ? "" : JSON.stringify(data, null, 2));
};

/**
 * The custom data action with the typed text: its JSON value when it reads as one, else the text itself, which the server refuses on the
 * box ("Must be a JSON object.") while the draft stays as typed.
 * @param entry The custom data action.
 * @param text The typed text.
 */
export const withCustomData = (entry: ActionEntry, text: string): ActionEntry => {
  try {
    return { ...entry, properties: { ...record(entry.properties), data: JSON.parse(text) }, draft: text };
  } catch {
    return { ...entry, properties: { ...record(entry.properties), data: text }, draft: text };
  }
};

/**
 * Sorts the server's errors of the actions JSON by where they show: on an action, or under the field.
 * @param errors The errors, with paths such as "actions[2].properties.position".
 * @returns A lookup of an action's errors, with paths below the action, and the errors of the whole field.
 */
export const partitionActionErrors = (errors: readonly RuleError[]) => {
  const entries = new Map<number, EntryError[]>();
  const field: RuleError[] = [];
  for (const error of errors) {
    const match = /^actions\[(\d+)\](?:\.(.+))?$/.exec(error.path);
    if (match) {
      const index = Number(match[1]);
      entries.set(index, [...(entries.get(index) ?? []), { ...error, field: match[2] ?? "" }]);
    } else {
      field.push(error);
    }
  }

  return { entry: (index: number): readonly EntryError[] => entries.get(index) ?? [], field };
};

/** What a built-in action's card body gets from the actions component. */
export interface ActionCardProps {
  /** Every action of the rule; the card edits those of its type. */
  readonly entries: readonly ActionEntry[];
  /** Saves new actions. */
  readonly update: (next: ActionEntry[]) => void;
  readonly editable: boolean;
  /** A page-unique id for a control of the action with editor key `key`. */
  readonly id: (key: number, suffix: string) => string;
  /** The error props of the control editing `field` (a path below the action, such as "properties.position") of the action at `index`. */
  readonly error: (index: number, field: string) => { invalid: boolean; validationMessage?: string; onBlur: (event: FocusEvent<HTMLElement>) => void };
  /** The visible messages at `field` of the action at `index`, or undefined. */
  readonly message: (index: number, field: string) => string | undefined;
  /** Focuses the first element matching `selector` inside the editor after the next render. */
  readonly focusLater: (selector: string, fallback?: string) => void;
  /** The selector of this card. */
  readonly card: string;
  /** The editor's UI locale, for the limit texts. */
  readonly locale: string | undefined;
}
