/**
 * Beacon text: whitespace collapsed, control characters and lone surrogates removed, cut to 100 UTF-16 units without
 * splitting a pair, so a click carrying both texts stays under the 1 KB body limit.
 */
export declare function clip(value: string | null | undefined): string;
/**
 * The click event of a tracked result link, or null when its attributes are missing or invalid.
 * Adds the list's query and the link's title when present; the server uses them only for the contact activity. The title is the link's
 * `data-lucene-suite-title`, else its text.
 */
export declare function clickPayload(link: Element): {
    searchId: string;
    sequence: number;
    itemGuid: string;
    position: number;
    query?: string;
    title?: string;
} | null;
