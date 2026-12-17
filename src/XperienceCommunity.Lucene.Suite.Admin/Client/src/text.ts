import i18next from "i18next";

/**
 * A text of the Site search admin in the editor's admin language, from the Suite's client resource strings on the admin's
 * shared i18next instance. Call it while rendering or handling an event, never when a module loads, so the strings are loaded
 * and the editor's language applies.
 * @param key A `lucenesuite.client.*` key; a counted text gives its key without the `_one`/`_other` ending and a `count`.
 * @param values The values of the key's `{{name}}` placeholders, inserted as they are: React escapes what it renders, so the
 * text is not HTML-escaped first. `count` picks the plural form.
 * @returns The text; the English one when the editor's language lacks the key.
 */
export const text = (key: string, values?: Record<string, unknown>): string =>
  i18next.t(key, { ...values, interpolation: { escapeValue: false } });
