import { type SuiteStrings, type SuiteStringValues, type Translations } from "./lucene-suite-text.ts";
export type { SuiteStrings, SuiteStringValues, Translations };
/** A group's name, or a function that returns it from the box's strings. */
export type GroupLabel = string | ((strings: SuiteStrings) => string);
/** One recorded step of a search. */
export type SearchStep = {
    searchId: string;
    sequence: number;
};
/** What a source's `fetch` gets besides the text. */
export type FetchContext = {
    /** Aborted when a newer text supersedes this one. */
    signal: AbortSignal;
    /**
     * The step of this request in the box's search; call it once, only for a request that records the search. Null when the box is untracked
     * (no events URL, settings unavailable) or the request was superseded.
     */
    tracking: () => Promise<SearchStep | null>;
    /** The box's document. */
    document: Document;
    /** The box's page language: the `lang` of the form or its nearest ancestor that has one, else the document's; empty when neither is set. */
    lang: string;
};
/** What a source's `render` gets besides the item. */
export type RenderContext = {
    /** Creates the content. */
    document: Document;
    /** The text the items were fetched for. */
    q: string;
    /** The `role="option"` element the content goes into (for classes). */
    option: HTMLElement;
    /** The item's `role="group"` element (for attributes that apply to every option of the group). */
    group: HTMLElement;
    /** The search form. */
    form: HTMLFormElement;
    /** The box's events URL. */
    events: string | undefined;
    /** The box's visitor strings in the form's language. */
    strings: SuiteStrings;
};
/** What a source's `choose` gets besides the item. */
export type ChooseContext = {
    /** Puts the text in the box and submits the form. */
    submit: (text: string) => void;
    /**
     * Fetches the choosing source again for the shown text and lists the result, keeping focus in the box; `message` is announced instead of
     * the option count.
     */
    refresh: (message?: string) => void;
    /** The box's visitor strings in the form's language. */
    strings: SuiteStrings;
};
/** A list of items the box offers for a text. */
export type AutocompleteSource = {
    /** Identifies the source, and its own group, in `columns`. */
    name: string;
    /** The own group's accessible name and visible heading; empty for neither. */
    label: GroupLabel;
    /** Further groups the source's items are split into, listed before its own group. */
    groups?: {
        name: string;
        label: GroupLabel;
        heading?: boolean;
    }[];
    /** The name of an item's group; items it does not name go to the source's own group. */
    groupOf?: (item: any) => string | undefined;
    /** Shortest text the source is asked for; the box's `minLength` by default. */
    minLength?: number;
    /** The items for a text. A rejection or a non-array lists the source as empty. */
    fetch: (q: string, context: FetchContext) => unknown[] | Promise<unknown[]>;
    /** The content of an item's option; null skips the item. */
    render: (item: any, context: RenderContext) => Node | string | null;
    /** Chooses an item by Enter or pointer. An option that holds a link is chosen by clicking the link instead. */
    choose?: (item: any, context: ChooseContext) => void;
    /** Called with the normalized text on every submit of the form. */
    onSubmit?: (text: string) => void;
};
/** The options of `createAutocomplete`. */
export type AutocompleteOptions = {
    /** The sources, in display order. */
    sources: AutocompleteSource[];
    /**
     * Group names per column; a source's name takes all of its groups that no earlier name took. Groups not listed get a last column. Without
     * it groups stack.
     */
    columns?: string[][];
    /** Quiet time after typing before the sources are asked (default 150). */
    delayMs?: number;
    /** Shortest text a source is asked for unless it sets its own (default 2). */
    minLength?: number;
    /** The Suite's events URL; without it nothing is tracked. */
    events?: string;
    /** The box's visitor strings by language, ahead of the form's `data-lucene-suite-strings` and the shipped English. */
    translations?: Translations;
};
/**
 * Turns a search form into an ARIA 1.2 combobox over several sources. The form needs an input named `q`, a `[role="listbox"]` and a
 * `[role="status"]` element. Each change of the text asks every source whose minimum length is met (after `delayMs`), aborts the requests
 * of an earlier text, and lists each source as its own group once all have answered. With `events`, type-ahead requests are steps of one
 * tracked search, and every submit adds hidden `sid`, `seq` and `submit=1` fields so the search page continues that search.
 * @param form The search form.
 * @param options The sources, layout, tracking and translations.
 * @returns `close` hides the list and cancels pending requests; `destroy` also removes the
 *   box's listeners and the list's content.
 * @throws {Error} When the form lacks the input, the listbox or the status element.
 */
export declare function createAutocomplete(form: HTMLFormElement, { sources, columns, delayMs, minLength, events, translations }: AutocompleteOptions): {
    close: () => void;
    destroy: () => void;
};
/**
 * A source of query suggestions from the Suite's suggest endpoint. Choosing one submits it. Its requests carry no tracking, and the box's page
 * language as `lang`.
 * @param options The endpoint, the index it suggests from,
 *   the most suggestions listed (default 4), and source members to override (`name` "suggestions", `label` (default the string
 *   `Autocomplete.Suggestions`), `render`, `minLength`).
 */
export declare function suggestionsSource({ url, index, max, ...source }: {
    url: string;
    index: string;
    max?: number;
} & Partial<AutocompleteSource>): AutocompleteSource;
/**
 * A source of hits from a type-ahead search endpoint (`UseTypeAhead`). Each request carries the box's `sid` and `seq` when tracked, and its page language as `lang`. A hit
 * renders through the renderer of its `type`, else `render`, with a `link` that carries the result reference and click attributes; the
 * group is marked for the click script, so a click on a preview (by mouse, or by Enter, which clicks the link) records once. With `groups`,
 * one response is split into several groups by hit type (positions stay the server's; every group is marked); hits of other types go to
 * the source's own group, listed last. When the response has no hits but a Did you mean, that is the one option, in a group without a
 * heading: a link to the form's action with `q` and `dym`, whose text is the string `DidYouMean` with the correction highlighted. After a 429 the source fails without a request (the other sources still list)
 * until the answer's Retry-After passes, for every type-ahead endpoint of the origin.
 * @param options
 *   The endpoint, renderers by content type and the default renderer, the most hits listed (default all), the groups by content type, and
 *   source members to override (`name` "items", `label` (default the string `Autocomplete.Results`), `minLength`). The Did you mean group
 *   has no visible heading; its accessible name is the string `Autocomplete.DidYouMeanLabel`.
 */
export declare function typeAheadSource({ endpoint, renderers, render, max, groups, ...overrides }: {
    endpoint: string;
    renderers?: Record<string, (hit: any, context: RenderContext & {
        link: (url?: unknown) => HTMLAnchorElement | null;
        response: any;
    }) => Node | null>;
    render?: (hit: any, context: RenderContext & {
        link: (url?: unknown) => HTMLAnchorElement | null;
        response: any;
    }) => Node | null;
    max?: number;
    groups?: {
        name: string;
        label: GroupLabel;
        types: string[];
    }[];
} & Partial<Omit<AutocompleteSource, "render">>): AutocompleteSource;
/**
 * A source of the visitor's recent searches, kept in `localStorage` on the device and never sent anywhere. Listed from 0 characters (on
 * focus) and filtered by prefix as the visitor types; choosing one submits it. Every submit of the form saves its text (at most 100
 * characters, case-insensitive duplicates removed, newest first, at most `max`). Storage that is unavailable or holds something else
 * counts as empty. The box touches storage only through this source.
 * @param options The storage key (default
 *   "lucene-suite.recent"), the most texts kept and listed (default 5), the text of a last option that clears the list (none without it),
 *   and source members to override (`name` "recent", `label` (default the string `Autocomplete.Recent`), `render` for the texts). After
 *   clearing, the string `Autocomplete.RecentCleared` is announced.
 */
export declare function recentSearchesSource({ key, max, clearLabel, render, ...source }?: {
    key?: string;
    max?: number;
    clearLabel?: string;
} & Partial<AutocompleteSource>): AutocompleteSource;
/**
 * Removes the visitor's recent searches from this device.
 * @param key The storage key (default "lucene-suite.recent").
 */
export declare function clearRecentSearches(key?: string): void;
