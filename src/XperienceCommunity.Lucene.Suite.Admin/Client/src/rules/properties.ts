/** A form item of a developer's properties class, as the server sends Kentico's form item client properties. */
export interface PropertyItem {
  readonly componentName: string;
  /** The property name; a category has none. */
  readonly name?: string;
  readonly label?: string;
  readonly explanationText?: string;
  readonly required?: boolean;
  readonly value?: unknown;
  readonly validationRules?: readonly { readonly isValid: boolean; readonly errorMessage?: string }[];
  /** A drop-down's options. */
  readonly options?: readonly { readonly value: string; readonly text?: string; readonly label?: string }[];
  /** A radio group's layout. */
  readonly inline?: boolean;
}

/** A control the rule editor renders for a Kentico editing component. */
export type PropertyControl = "text" | "number" | "checkbox" | "select" | "radio";

const CONTROLS: Readonly<Record<string, PropertyControl>> = {
  "@kentico/xperience-admin-base/TextInput": "text",
  "@kentico/xperience-admin-base/NumberInput": "number",
  "@kentico/xperience-admin-base/Checkbox": "checkbox",
  "@kentico/xperience-admin-base/DropDownSelector": "select",
  "@kentico/xperience-admin-base/RadioGroup": "radio",
};

/**
 * The control that edits a form item.
 * @param item The form item.
 * @returns The control; undefined for any other editing component, which the editor shows as not editable here.
 */
export const controlOf = (item: PropertyItem): PropertyControl | undefined => CONTROLS[item.componentName];

/**
 * The field values to post: the editor's edits over the values the items were loaded with, so a field the editor cannot render
 * keeps its stored value.
 * @param items The loaded form items; categories (no name) carry no value.
 * @param edits Values the editor changed, by field name.
 * @returns Every field's value by field name.
 */
export const postedValues = (items: readonly PropertyItem[], edits: Readonly<Record<string, unknown>>): Record<string, unknown> =>
  Object.fromEntries(items.filter((item) => item.name).map((item) => [item.name!, Object.hasOwn(edits, item.name!) ? edits[item.name!] : item.value]));

/**
 * A field's error: once the server validated the edited values, its answer; before that, the first failing rule the item was loaded with.
 * @param item The form item.
 * @param errors The last validation's errors by field name; undefined before the first validation.
 * @returns The message, or undefined while the field is valid.
 */
export const errorOf = (item: PropertyItem, errors: Readonly<Record<string, string>> | undefined): string | undefined =>
  errors ? (item.name ? errors[item.name] : undefined) : item.validationRules?.find((rule) => !rule.isValid)?.errorMessage || undefined;

/**
 * A number input's text as the value Kentico's number component binds: empty is no value.
 * @param input The input's text.
 * @returns The number, or null for empty or unreadable text.
 */
export const numberOf = (input: string): number | null => {
  const value = Number(input);
  return input.trim() === "" || !Number.isFinite(value) ? null : value;
};
