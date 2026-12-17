/** The search settings the server sends to the tracker. */
export type SuiteClientSettings = {
    textChangeTimeoutMs: number;
    typoOneEditMinLength: number;
    typoTwoEditMinLength: number;
    deepBackspaceRatio: number;
    attributionWindowMs?: number;
    eventsUrl?: string;
};
/** A click or conversion on a listed item, as the events endpoint takes it. */
export type SuiteEvent = {
    searchId: string;
    /** Sequence of the request whose response listed the item. */
    sequence: number;
    itemGuid: string;
    /** 1-based absolute position; required for clicks. */
    position?: number;
    /** Resend the returned id when retrying. */
    eventId?: string;
    /** Clicks only: query of the result list, at most 100 characters. Untrusted; used only for the contact activity. */
    query?: string;
    /** Clicks only: text of the clicked result, at most 100 characters. Untrusted; used only for the contact activity. */
    title?: string;
};
/** Normalizes a query for comparison: trimmed, whitespace collapsed, lower case. */
export declare const norm: (q: string) => string;
/** Optimal-string-alignment distance (a transposition is one edit). */
export declare function osa(a: string, b: string): number;
/** Whether b is a typo of a; the allowed edits depend on the shorter string's length. */
export declare function typo(a: string, b: string, cfg: SuiteClientSettings): boolean;
/**
 * One tracker per search UI instance. Call beforeSend for every search request you are about to send.
 * @param cfg The server's settings (see loadSettings).
 * @param seed A search the server already recorded (for example a server-rendered
 *   results page, submitted with `query`): the next request with the same text continues it at sequence + 1. Without a seed the first request
 *   starts a new search.
 */
export declare function createSearchTracker(cfg: SuiteClientSettings, seed?: {
    searchId: string;
    sequence: number;
    query?: string;
}): {
    /**
     * @param input Raw query text.
     * @param isSubmit True only for Enter or the search button.
     * @param now Monotonic milliseconds.
     */
    beforeSend(input: string, isSubmit?: boolean, now?: number): {
        searchId: string;
        sequence: number;
        isSubmit: boolean;
    };
};
/** Random RFC 4122 version 4 GUID. */
export declare function newGuid(): string;
/** Sends a click on a search result; returns the eventId. */
export declare const sendClick: (eventsUrl: string, e: SuiteEvent) => string;
/** Sends a conversion attributed to a search result; returns the eventId. */
export declare const sendConversion: (eventsUrl: string, e: SuiteEvent) => string;
/**
 * Fetches the server's settings, e.g. from "/lucenesuite/events/settings". Every caller on the page shares one pending or successful
 * request per URL; a failed request is forgotten, so the next call requests again.
 * @returns Rejects on a network error, a non-2xx answer or a body that is not JSON.
 */
export declare function loadSettings(settingsUrl: string): Promise<SuiteClientSettings>;
/** The sr= link parameter: searchId without dashes, sequence and position. */
export declare const formatResultReference: (searchId: string, sequence: number, position: number) => string;
/**
 * Parses an sr= value with the server's rules; null when invalid.
 */
export declare function parseResultReference(value: string | null | undefined): {
    searchId: string;
    sequence: number;
    position: number;
} | null;
/** Whether a value is a GUID, with or without hyphens. */
export declare const isGuid: (value: unknown) => boolean;
/**
 * A URL with its query string edited: `edit` changes the parsed query; path, other keys and fragment stay in place.
 * @param href The URL, relative or absolute.
 * @param edit Changes the query keys.
 * @returns The edited URL, relative when `href` was.
 */
export declare function editQuery(href: string, edit: (params: URLSearchParams) => void): string;
/**
 * The language of the page part an element is in, as search endpoints take it in `lang`: the `lang` attribute of the element or its nearest
 * ancestor that has one, else the document's.
 * @param element The element.
 * @param doc The document; the element's own by default.
 * @returns The tag in its canonical form (`DE-de` becomes `de-DE`); empty when neither is set or the value is no valid tag (`de_DE`).
 */
export declare function pageLanguage(element: Element, doc?: Document | undefined): string;
/** Whether a value is a search ID the server accepts: a GUID other than the empty one. */
export declare const isSearchId: (value: unknown) => boolean;
/**
 * Whether requests to an endpoint must wait: it answered 429, or another endpoint of its origin ran out of the same budget, less than
 * the answer's Retry-After ago.
 * @param url The endpoint URL, absolute or relative to the page.
 * @param budget The per-IP budget its requests take on a Lucene Suite endpoint: "searches" or "typeahead".
 */
export declare const isBackingOff: (url: string, budget: string) => boolean;
/**
 * How long requests to an endpoint must still wait (see isBackingOff).
 * @param url The endpoint URL, absolute or relative to the page.
 * @param budget The per-IP budget its requests take on a Lucene Suite endpoint: "searches" or "typeahead".
 * @returns Milliseconds; 0 when it may be called now.
 */
export declare const backoffWait: (url: string, budget: string) => number;
/**
 * Records a 429: requests to the endpoint, and to every endpoint of its origin sharing the budget its Lucene-Suite-Limit header names,
 * wait for its Retry-After seconds (5 when missing or invalid, at most 60). An HTTP-date Retry-After counts as invalid.
 * @param url The endpoint URL, absolute or relative to the page.
 * @param answer The 429 response.
 */
export declare function noteRateLimit(url: string, answer: {
    headers?: {
        get(name: string): string | null;
    };
}): void;
