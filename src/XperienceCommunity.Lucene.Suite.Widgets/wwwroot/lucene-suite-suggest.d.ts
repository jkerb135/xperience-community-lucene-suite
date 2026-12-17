import { type Translations } from "./lucene-suite-text.ts";
/** Longest input the endpoint accepts (ISuiteSuggestions.MaxInputLength). */
export declare const MAX_INPUT_LENGTH = 100;
/**
 * Fetches suggestions for q from the suggest endpoint.
 * @param url Endpoint URL, e.g. "/lucenesuite/suggest".
 * @param index Index name (must be in SuggestionIndexes).
 * @param q What the visitor typed.
 * @param options `signal` aborts the request; `lang` is the page's language tag (see `pageLanguage`), sent as `lang` when not empty, so an
 *   index with several languages suggests what visitors searched in that language.
 * @throws {Error & { status?: number }} On a non-2xx answer (status set) or a network error / abort.
 */
export declare function fetchSuggestions(url: string, index: string, q: string, { signal, lang }?: {
    signal?: AbortSignal;
    lang?: string;
}): Promise<string[]>;
/** "none": let the browser handle the key; "submit": Enter without an active option, let the form submit as typed. */
export type SuggestAction = {
    type: "none";
} | {
    type: "move";
} | {
    type: "close";
} | {
    type: "clear";
} | {
    type: "submit";
} | {
    type: "select";
    value: string;
};
/**
 * The keyboard/selection state of one combobox, without DOM.
 */
export declare function createSuggestState(): {
    readonly items: string[];
    readonly active: number;
    readonly open: boolean;
    setItems(items: string[]): void;
    close(): void;
    key(key: string): SuggestAction;
    pick(index: number): SuggestAction;
};
/** The options of `enhanceSearchBox`. */
export type EnhanceOptions = {
    /** Quiet time before a request (default 150). */
    delayMs?: number;
    /** Shortest input that requests (default: data-lucene-suite-min-length, else 2). */
    minLength?: number;
    /** Endpoint (default: data-lucene-suite-suggest). */
    url?: string;
    /** Index (default: data-lucene-suite-index). */
    index?: string;
    fetcher?: typeof fetchSuggestions;
    now?: () => number;
    setTimeout?: (fn: () => void, ms: number) => unknown;
    clearTimeout?: (handle: unknown) => void;
    /** The box's visitor strings by language, ahead of the form's `data-lucene-suite-strings` and the shipped English. */
    translations?: Translations;
};
/**
 * Turns a search form into an ARIA 1.2 combobox. The form must contain the search input
 * (input[type="search"] or input[name="q"]), an empty [role="listbox"] and a [role="status"] element.
 * @returns Whether the form was enhanced (false when the markup, URL or index is missing).
 */
export declare function enhanceSearchBox(form: HTMLFormElement, options?: EnhanceOptions): boolean;
/** Enhances every form[data-lucene-suite-suggest] on the page once, with the strings each form carries; a no-op without a DOM. */
export declare function autoInit(): void;
