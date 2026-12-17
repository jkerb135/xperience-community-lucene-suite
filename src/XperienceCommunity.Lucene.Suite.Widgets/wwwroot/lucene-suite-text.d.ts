/** The values each string's template placeholders and translation function receive, by key. */
export type SuiteStringValues = {
    "Suggestions.Available": {
        count: number;
        formattedCount: string;
        category: Intl.LDMLPluralRule;
    };
    "Autocomplete.Suggestions": {};
    "Autocomplete.Results": {};
    "Autocomplete.DidYouMeanLabel": {};
    "Autocomplete.Recent": {};
    "Autocomplete.RecentCleared": {};
    "DidYouMean": {
        suggestion: string;
    };
};
/** The keys whose string depends on a count. */
export type PluralKey = "Suggestions.Available";
/**
 * A translation of one key: a template with the key's named placeholders, set as text; for a plural key also an object of templates by CLDR
 * plural category, missing categories using `other`; or a function called at every render with the key's values, whose string result is set
 * as text and whose Node result is inserted as is.
 */
export type TranslationValue<K extends keyof SuiteStringValues> = string | ((values: SuiteStringValues[K]) => string | Node) | (K extends PluralKey ? Partial<Record<Intl.LDMLPluralRule, string>> : never);
/** Translations by BCP 47 language tag, matched ignoring case; a page in `de-CH` takes a key from `de-CH`, then from `de`. */
export type Translations = Record<string, {
    [K in keyof SuiteStringValues]?: TranslationValue<K>;
}>;
/** The strings of one form. */
export type SuiteStrings = {
    /** The form's language tag. */
    lang: string;
    /** The string of a key as text; a translation function's Node result gives its text content. */
    text: <K extends keyof SuiteStringValues>(key: K, values?: Partial<SuiteStringValues[K]>) => string;
    /**
     * The string of a key as a node: a placeholder named in `nodes` is that node, every other value is text; a translation function's Node
     * result is returned as is.
     */
    node: <K extends keyof SuiteStringValues>(key: K, values?: Partial<SuiteStringValues[K]>, nodes?: Record<string, Node>) => Node;
};
/**
 * Creates the strings of a form. The form's language and its `data-lucene-suite-strings` attribute are read once; every call resolves its key
 * again, in order: `translations` for the language and then each parent (`de-CH`, then `de`), the attribute, the shipped English. A source
 * whose value does not fit (a template naming other placeholders than the key's, a plural object on another key, a function that throws or
 * returns neither a string nor a Node) is skipped for the next one, with one console warning per source and key. Counts are written with
 * `Intl.NumberFormat` and pick their category with `Intl.PluralRules`, both for the form's language.
 * @param form The form. @param translations The page's translations.
 */
export declare function createText(form: Element, translations?: Translations): SuiteStrings;
