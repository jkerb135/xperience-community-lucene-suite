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

/**
 * A number as the editor's admin locale writes it, with its digit grouping and decimal mark, as in "1,240" or "1.240".
 * @param value The number.
 * @param locale The admin's formatting culture, `useGlobalization().uiLocale`; undefined uses the browser's.
 * @returns The formatted number.
 */
export const formatCount = (value: number, locale: string | undefined): string => new Intl.NumberFormat(locale).format(value);
