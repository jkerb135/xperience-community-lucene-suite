/** A registered condition or action type, as the rule edit pages' RuleTypes command lists it. */
export interface RuleType {
  /** The identifier stored in rules. */
  readonly identifier: string;
  readonly kind: RuleTypeKind;
  /** Name in the editor's admin language. */
  readonly displayName: string;
  /** Explanation in the editor's admin language, or null. */
  readonly description: string | null;
  /** Admin icon name; the server gives a type registered without one a puzzle piece. */
  readonly iconName: string;
  /** Whether the type has settings to edit. */
  readonly hasProperties: boolean;
  /** Whether the type is built in, with its own controls in the editor. */
  readonly isPreset: boolean;
}

/** Whether a type is a condition or an action. */
export type RuleTypeKind = "condition" | "action";

/** Above this many types of a kind, the type menu gets a filter input. */
export const MENU_FILTER_THRESHOLD = 12;

/**
 * Finds a registered type the way the server does: by kind, and by identifier ignoring case.
 * @param types The registered types.
 * @param kind The entry's kind.
 * @param identifier The stored identifier.
 * @returns The type, or undefined for one this site does not register.
 */
export const findType = (types: readonly RuleType[], kind: RuleTypeKind, identifier: string): RuleType | undefined =>
  types.find((type) => type.kind === kind && type.identifier.toLowerCase() === identifier.toLowerCase());

/**
 * The type menu's items of one kind: built-in types first, then developers' types, each in the order the server lists them, and only those
 * whose name contains the filter.
 * @param types The registered types, as the server lists them.
 * @param kind The kind the menu adds.
 * @param filter Text the editor typed into the filter; blank shows every type.
 * @returns The built-in and the developers' types to show.
 */
export const menuTypes = (types: readonly RuleType[], kind: RuleTypeKind, filter: string) => {
  const needle = filter.trim().toLocaleLowerCase();
  const shown = types.filter((type) => type.kind === kind && type.displayName.toLocaleLowerCase().includes(needle));
  return { builtIn: shown.filter((type) => type.isPreset), developer: shown.filter((type) => !type.isPreset) };
};
