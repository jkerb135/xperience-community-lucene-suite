// A test's variants as the editor holds them: in key order (control, b, c, d), traffic and values as typed. The form value is the JSON array the
// server reads (TestEditMapping.Parse); the server checks everything again on save.

import type { RuleError } from "../rules/state.ts";
import { text } from "../text.ts";

/** How a setting's value is edited: field weights rows, an on/off switch or a number. */
export type SettingKind = "weights" | "switch" | "number";

/** One changed index setting: its member name in the variant's settings and its value as typed. */
export interface SettingRow {
  /** The setting's member, such as "synonymWeight"; empty until a setting is chosen. */
  readonly key: string;
  /** A number as typed, "true"/"false" for a switch, or a field weights JSON object. */
  readonly value: string;
}

/** One variant block. */
export interface VariantDraft {
  readonly key: string;
  readonly name: string;
  /** The traffic percent as typed. */
  readonly traffic: string;
  /** The ranking method identifier; empty for the standard ranking. */
  readonly rankingMethod: string;
  readonly settings: readonly SettingRow[];
  readonly rulesOff: readonly string[];
  readonly rulesOn: readonly string[];
}

/** The control's key. */
export const CONTROL = "control";

/** A variant key as the editor shows it: "Control", or the upper-case letter. */
export const keyLabel = (key: string) => (key === CONTROL ? text("lucenesuite.client.tests.control") : key.toUpperCase());

/** A variant's default name: "Control" or "Variant B". */
export const defaultName = (key: string) =>
  key === CONTROL ? text("lucenesuite.client.tests.control") : text("lucenesuite.client.tests.variant", { key: key.toUpperCase() });

/** A JSON value as the editor types it: numbers and booleans as their text, anything else as JSON. */
const typed = (value: unknown) => (typeof value === "string" ? value : (JSON.stringify(value) ?? ""));

/** The strings of a JSON array; anything else is empty. */
const strings = (value: unknown): string[] =>
  Array.isArray(value) ? value.map((item) => (typeof item === "string" ? item : JSON.stringify(item))) : [];

/**
 * Reads the form value.
 * @param json The variants JSON array.
 * @returns The variants in order; null when the value is not an array of objects.
 */
export const parseVariants = (json: string | undefined | null): VariantDraft[] | null => {
  try {
    const value: unknown = JSON.parse(json ?? "");
    if (!Array.isArray(value) || value.some((item) => typeof item !== "object" || item === null || Array.isArray(item))) {
      return null;
    }
    return value.map((item: Record<string, unknown>) => {
      const changes = (typeof item.changes === "object" && item.changes !== null ? item.changes : {}) as Record<string, unknown>;
      const settings = (typeof changes.settings === "object" && changes.settings !== null ? changes.settings : {}) as Record<string, unknown>;
      return {
        key: typeof item.key === "string" ? item.key : "",
        name: typeof item.name === "string" ? item.name : "",
        traffic: typed(item.trafficPercent),
        rankingMethod: typeof changes.rankingMethod === "string" ? changes.rankingMethod : "",
        settings: Object.entries(settings).map(([key, setting]) => ({ key, value: typed(setting) })),
        rulesOff: strings(changes.rulesOff),
        rulesOn: strings(changes.rulesOn),
      };
    });
  } catch {
    return null;
  }
};

/** A setting's typed value as JSON: a number when it reads as one, a boolean for a switch, the object for field weights; else the text, for the server to refuse. */
const settingValue = (row: SettingRow, kind: SettingKind | undefined): unknown => {
  if (kind === "switch") {
    return row.value === "true";
  }
  if (kind === "weights") {
    try {
      return row.value.trim() ? JSON.parse(row.value) : {};
    } catch {
      return row.value;
    }
  }
  const trimmed = row.value.trim();
  return trimmed !== "" && Number.isFinite(Number(trimmed)) ? Number(trimmed) : row.value;
};

/**
 * Writes the variants as the form value. Empty parts are left out, and a variant that changes nothing has null changes; a setting row without a
 * chosen setting is not written.
 * @param variants The variants in order.
 * @param kinds Each setting's kind, by its member name.
 * @returns The JSON array.
 */
export const serializeVariants = (variants: readonly VariantDraft[], kinds: Readonly<Record<string, SettingKind>>): string =>
  JSON.stringify(
    variants.map((variant) => {
      const settings = variant.settings.filter((row) => row.key !== "");
      const changes = {
        ...(settings.length > 0 ? { settings: Object.fromEntries(settings.map((row) => [row.key, settingValue(row, kinds[row.key])])) } : {}),
        ...(variant.rankingMethod ? { rankingMethod: variant.rankingMethod } : {}),
        ...(variant.rulesOff.length > 0 ? { rulesOff: variant.rulesOff } : {}),
        ...(variant.rulesOn.length > 0 ? { rulesOn: variant.rulesOn } : {}),
      };
      const traffic = variant.traffic.trim();
      return {
        key: variant.key,
        name: variant.name,
        trafficPercent: /^\d{1,9}$/.test(traffic) ? Number(traffic) : variant.traffic,
        changes: Object.keys(changes).length > 0 ? changes : null,
      };
    }),
  );

/**
 * An even split over a number of variants, the control taking the remainder: 3 gives 34, 33, 33.
 * @param count The number of variants, control included.
 * @returns The percents in order.
 */
export const evenSplit = (count: number): number[] => Array.from({ length: count }, (_, i) => Math.floor(100 / count) + (i === 0 ? 100 % count : 0));

/** The variants with an even split. */
export const splitEvenly = (variants: readonly VariantDraft[]): VariantDraft[] => {
  const split = evenSplit(variants.length);
  return variants.map((variant, i) => ({ ...variant, traffic: String(split[i]) }));
};

/**
 * Adds a variant with the next key and its default name, then splits the traffic evenly.
 * @param variants The variants in order.
 * @param keys Every variant key in order, control first; its length is the most variants.
 * @returns The new variants; the same ones at the limit.
 */
export const addVariant = (variants: readonly VariantDraft[], keys: readonly string[]): VariantDraft[] => {
  if (variants.length >= keys.length) {
    return [...variants];
  }
  const key = keys[variants.length];
  return splitEvenly([...variants, { key, name: defaultName(key), traffic: "0", rankingMethod: "", settings: [], rulesOff: [], rulesOn: [] }]);
};

/**
 * Removes a variant: its traffic goes to the control, and the variants after it take the keys before them in order (a default name follows its key).
 * @param variants The variants in order.
 * @param index The variant to remove; never the control.
 * @param keys Every variant key in order, control first.
 * @param min The fewest variants, control included.
 * @returns The new variants; the same ones when the variant can't be removed.
 */
export const removeVariant = (variants: readonly VariantDraft[], index: number, keys: readonly string[], min: number): VariantDraft[] => {
  if (index <= 0 || index >= variants.length || variants.length <= min) {
    return [...variants];
  }
  const removed = Number(variants[index].traffic.trim());
  return variants
    .filter((_, i) => i !== index)
    .map((variant, i) => {
      if (i === 0) {
        const control = Number(variant.traffic.trim());
        return Number.isInteger(control) && Number.isInteger(removed) ? { ...variant, traffic: String(control + removed) } : variant;
      }
      const key = keys[i];
      return key === variant.key ? variant : { ...variant, key, name: variant.name === defaultName(variant.key) ? defaultName(key) : variant.name };
    });
};

/** Why Add variant is disabled, or null while another variant may be added. */
export const addReason = (count: number, max: number) => (count >= max ? text("lucenesuite.client.tests.add.limit", { max }) : null);

/** Why Remove variant is disabled, or null while a variant may be removed. */
export const removeReason = (count: number, min: number) => (count <= min ? text("lucenesuite.client.tests.remove.limit") : null);

/**
 * The split line: "Traffic split: Control 50% · B 50% · Total 100%". A traffic that is not a whole number counts as 0 in the total and shows as typed.
 * @param variants The variants in order.
 * @returns The text.
 */
export const splitText = (variants: readonly VariantDraft[]) => {
  const total = variants.reduce((sum, variant) => sum + (/^\d{1,9}$/.test(variant.traffic.trim()) ? Number(variant.traffic.trim()) : 0), 0);
  const parts = variants.map((variant) =>
    text("lucenesuite.client.tests.split.part", { key: keyLabel(variant.key), percent: variant.traffic.trim() || "0" }),
  );
  return text("lucenesuite.client.tests.split", { parts: parts.join(" · "), total });
};

/** Whether a variant other than the control changes nothing, so it searches like the control (an A/A test). */
export const changesNothing = (variant: VariantDraft) =>
  variant.key !== CONTROL &&
  !variant.rankingMethod &&
  variant.settings.every((row) => row.key === "") &&
  variant.rulesOff.length === 0 &&
  variant.rulesOn.length === 0;

/** The error path of a setting a variant changes, as "variants[1].changes.settings.typoWeight". */
export const settingPath = (variantPath: string, key: string) => [variantPath, "changes", "settings", key].join(".");

/** The messages of the errors at exactly this path. */
export const errorsAt = (errors: readonly RuleError[], path: string) => errors.filter((error) => error.path === path).map((error) => error.message);

/** The messages of the errors at this path or under it (a member or an item). */
export const errorsUnder = (errors: readonly RuleError[], path: string) =>
  errors.filter((error) => owns(path, error.path)).map((error) => error.message);

/**
 * The errors of one block that no control of it shows, for the top of the block: the changes' own errors and any path the editor has no control for.
 * @param errors Every error.
 * @param index The block.
 * @param variant The block's variant.
 * @returns The messages, in order.
 */
export const blockErrors = (errors: readonly RuleError[], index: number, variant: VariantDraft) => {
  const at = `variants[${index}]`;
  const shown = [
    `${at}.name`,
    `${at}.trafficPercent`,
    `${at}.key`,
    `${at}.changes.rankingMethod`,
    ...variant.settings.map((row) => settingPath(at, row.key)),
    ...variant.rulesOff.map((_, n) => `${at}.changes.rulesOff[${n}]`),
    ...variant.rulesOn.map((_, n) => `${at}.changes.rulesOn[${n}]`),
  ];
  return errors.filter((error) => owns(at, error.path) && !shown.some((path) => owns(path, error.path))).map((error) => error.message);
};

/** Whether a control at `path` shows the error at `errorPath`: the same path, or one under it (a weight row under Field weights). */
const owns = (path: string, errorPath: string) => errorPath === path || errorPath.startsWith(`${path}.`) || errorPath.startsWith(`${path}[`);

/**
 * The errors the split line shows: the variants list's own, and any at a variant the editor no longer has.
 * @param errors Every error.
 * @param count The variants the editor has.
 * @returns The messages, in order.
 */
export const listErrors = (errors: readonly RuleError[], count: number) =>
  errors
    .filter((error) => {
      if (error.path === "variants") {
        return true;
      }
      const index = /^variants\[(\d+)\]/.exec(error.path)?.[1];
      return index !== undefined && Number(index) >= count;
    })
    .map((error) => error.message);
