// Lucene Suite analytics client. Implements docs/analytics-client-contract.md; keeps state in memory only.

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
export const norm = (q: string) => q.trim().replace(/\s+/g, " ").toLowerCase();

/** Optimal-string-alignment distance (a transposition is one edit). */
export function osa(a: string, b: string): number {
  const d = Array.from({ length: a.length + 1 }, (_, i) => [i, ...Array(b.length).fill(0)]);
  for (let j = 1; j <= b.length; j++) d[0][j] = j;
  for (let i = 1; i <= a.length; i++) {
    for (let j = 1; j <= b.length; j++) {
      d[i][j] = Math.min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
      if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1]) d[i][j] = Math.min(d[i][j], d[i - 2][j - 2] + 1);
    }
  }
  return d[a.length][b.length];
}

/** Whether b is a typo of a; the allowed edits depend on the shorter string's length. */
export function typo(a: string, b: string, cfg: SuiteClientSettings) {
  const shorter = Math.min(a.length, b.length);
  const allowed = shorter >= cfg.typoTwoEditMinLength ? 2 : shorter >= cfg.typoOneEditMinLength ? 1 : 0;
  return allowed > 0 && osa(a, b) <= allowed;
}

/**
 * One tracker per search UI instance. Call beforeSend for every search request you are about to send.
 * @param cfg The server's settings (see loadSettings).
 * @param seed A search the server already recorded (for example a server-rendered
 *   results page, submitted with `query`): the next request with the same text continues it at sequence + 1. Without a seed the first request
 *   starts a new search.
 */
export function createSearchTracker(cfg: SuiteClientSettings, seed?: { searchId: string, sequence: number, query?: string }) {
  const s = { searchId: null as string | null, seq: 0, lastQ: "", lastSentAt: 0, anchor: "", minLen: 0, submitted: false };
  if (seed) {
    // The server's search counts as sent now; a page loaded with text was the visitor's submit.
    const q = norm(seed.query ?? "");
    Object.assign(s, { searchId: seed.searchId, seq: seed.sequence, lastQ: q, lastSentAt: performance.now(), anchor: q, minLen: q.length, submitted: q !== "" });
  }
  const continues = (a: string, b: string) => a.startsWith(b) || b.startsWith(a) || typo(a, b, cfg);

  return {
    /**
     * @param input Raw query text.
     * @param isSubmit True only for Enter or the search button.
     * @param now Monotonic milliseconds.
     */
    beforeSend(input: string, isSubmit: boolean = false, now: number = performance.now()): { searchId: string, sequence: number, isSubmit: boolean } {
      const q = norm(input), changed = q !== s.lastQ;
      const mint = s.searchId == null
        || (changed && now - s.lastSentAt > cfg.textChangeTimeoutMs)
        || (s.submitted && (changed || isSubmit))
        || ((q === "") !== (s.lastQ === ""))
        || (changed && !continues(s.lastQ, q))
        || (changed && (q.startsWith(s.lastQ) || typo(s.lastQ, q, cfg))
            && s.minLen < cfg.deepBackspaceRatio * s.anchor.length && !s.anchor.startsWith(q));
      if (mint) Object.assign(s, { searchId: newGuid(), seq: 0, anchor: q, minLen: q.length, submitted: false });
      if (q.length < s.lastQ.length && s.lastQ.startsWith(q)) s.minLen = Math.min(s.minLen, q.length);
      if (!s.anchor.startsWith(q)) Object.assign(s, { anchor: q, minLen: q.length });
      s.seq++; s.lastQ = q; s.lastSentAt = now; s.submitted ||= isSubmit;
      return { searchId: s.searchId as string, sequence: s.seq, isSubmit };
    },
  };
}

/** Random RFC 4122 version 4 GUID. */
export function newGuid() {
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = Array.from(b, (x) => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

/**
 * Sends an event to the events endpoint: by beacon, else by a keep-alive POST whose failure is ignored.
 * @param url The events URL.
 * @param payload The event; without an eventId it gets a new one.
 * @returns The sent eventId.
 */
function send(url: string, payload: SuiteEvent & { type: string }) {
  const event = { ...payload, eventId: payload.eventId ?? newGuid() };
  const body = JSON.stringify(event);
  // sendBeacon survives navigation; it returns false when the browser refuses to queue the body.
  if (!globalThis.navigator?.sendBeacon?.(url, body)) {
    fetch(url, { method: "POST", body, keepalive: true, headers: { "Content-Type": "application/json" } }).catch(() => {});
  }
  return event.eventId;
}

/** Sends a click on a search result; returns the eventId. */
export const sendClick = (eventsUrl: string, e: SuiteEvent) => send(eventsUrl, { ...e, type: "click" });

/** Sends a conversion attributed to a search result; returns the eventId. */
export const sendConversion = (eventsUrl: string, e: SuiteEvent) => send(eventsUrl, { ...e, type: "conversion" });

/** The pending or successful settings request of each settings URL on this page. */
// Kept on globalThis so every copy of this module on the page shares one settings request per URL.
const settingsByUrl = (globalThis as unknown as Record<symbol, Map<string, Promise<SuiteClientSettings>> | undefined>)[Symbol.for("XperienceCommunity.LuceneSuite.settings.v1")] ??= new Map();

/**
 * Fetches the server's settings, e.g. from "/lucenesuite/events/settings". Every caller on the page shares one pending or successful
 * request per URL; a failed request is forgotten, so the next call requests again.
 * @returns Rejects on a network error, a non-2xx answer or a body that is not JSON.
 */
export function loadSettings(settingsUrl: string): Promise<SuiteClientSettings> {
  let pending = settingsByUrl.get(settingsUrl);
  if (!pending) {
    pending = (async () => {
      const response = await fetch(settingsUrl);
      if (!response.ok) throw new Error(`Lucene Suite settings: HTTP ${response.status}`);
      return response.json();
    })();
    settingsByUrl.set(settingsUrl, pending);
    pending.catch(() => {
      if (settingsByUrl.get(settingsUrl) === pending) settingsByUrl.delete(settingsUrl);
    });
  }
  return pending;
}

/** The sr= link parameter: searchId without dashes, sequence and position. */
export const formatResultReference = (searchId: string, sequence: number, position: number) =>
  `${searchId.replace(/-/g, "").toLowerCase()}.${sequence}.${position}`;

/**
 * Parses an sr= value with the server's rules; null when invalid.
 */
export function parseResultReference(value: string | null | undefined): { searchId: string, sequence: number, position: number } | null {
  const m = value != null && value.length <= 64 ? /^([0-9a-f]{32})\.(\d+)\.(\d+)$/i.exec(value) : null;
  if (!m || /^0+$/.test(m[1])) return null;
  const sequence = Number(m[2]), position = Number(m[3]);
  if (sequence < 1 || sequence > 2147483647 || position < 1 || position > 1000) return null;
  const h = m[1].toLowerCase();
  return { searchId: `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`, sequence, position };
}

/** Whether a value is a GUID, with or without hyphens. */
export const isGuid = (value: unknown) =>
  typeof value === "string" && /^[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}$/i.test(value);

/**
 * A URL with its query string edited: `edit` changes the parsed query; path, other keys and fragment stay in place.
 * @param href The URL, relative or absolute.
 * @param edit Changes the query keys.
 * @returns The edited URL, relative when `href` was.
 */
export function editQuery(href: string, edit: (params: URLSearchParams) => void): string {
  const base = "http://lucene-suite.invalid";
  const url = new URL(href, `${base}/`);
  edit(url.searchParams);
  const relative = url.pathname + url.search + url.hash;
  return url.origin === base ? relative : url.origin + relative;
}

/**
 * The language of the page part an element is in, as search endpoints take it in `lang`: the `lang` attribute of the element or its nearest
 * ancestor that has one, else the document's.
 * @param element The element.
 * @param doc The document; the element's own by default.
 * @returns The tag in its canonical form (`DE-de` becomes `de-DE`); empty when neither is set or the value is no valid tag (`de_DE`).
 */
export function pageLanguage(element: Element, doc: Document | undefined = element.ownerDocument): string {
  const raw = element.closest?.("[lang]")?.getAttribute("lang") || doc?.documentElement?.lang || "";
  try {
    return raw ? Intl.getCanonicalLocales(raw)[0] : "";
  } catch {
    return "";
  }
}

/** Whether a value is a search ID the server accepts: a GUID other than the empty one. */
export const isSearchId = (value: unknown) => isGuid(value) && !/^[0-]+$/.test(value as string);

/** Response header of a 429 that names the per-IP budget the request ran out of (searches, typeahead, suggestions or events). */
const LIMIT_HEADER = "Lucene-Suite-Limit";

/** Wait after a 429 whose Retry-After is missing or invalid, and the longest wait a Retry-After may ask for, in milliseconds. */
const DEFAULT_WAIT_MS = 5000, MAX_WAIT_MS = 60000;

/** Until when (Date.now milliseconds) requests wait, by origin + budget or origin + path. */
// Kept on globalThis so every copy of this module on the page waits on the same 429.
const waitUntil = (globalThis as unknown as Record<symbol, Map<string, number> | undefined>)[Symbol.for("XperienceCommunity.LuceneSuite.backoff.v1")] ??= new Map();

/**
 * The back-off keys of an endpoint URL: its origin + path, and its origin + a budget when one is given.
 * @param url The endpoint URL, absolute or relative to the page.
 * @param budget The per-IP budget its requests take.
 * @returns The keys.
 */
function waitKeys(url: string, budget?: string | null): string[] {
  const { origin, pathname } = new URL(url, globalThis.location?.href ?? "http://lucene-suite.invalid/");
  return budget ? [origin + pathname, `${origin} ${budget}`] : [origin + pathname];
}

/**
 * Whether requests to an endpoint must wait: it answered 429, or another endpoint of its origin ran out of the same budget, less than
 * the answer's Retry-After ago.
 * @param url The endpoint URL, absolute or relative to the page.
 * @param budget The per-IP budget its requests take on a Lucene Suite endpoint: "searches" or "typeahead".
 */
export const isBackingOff = (url: string, budget: string): boolean => backoffWait(url, budget) > 0;

/**
 * How long requests to an endpoint must still wait (see isBackingOff).
 * @param url The endpoint URL, absolute or relative to the page.
 * @param budget The per-IP budget its requests take on a Lucene Suite endpoint: "searches" or "typeahead".
 * @returns Milliseconds; 0 when it may be called now.
 */
export const backoffWait = (url: string, budget: string): number => Math.max(0, ...waitKeys(url, budget).map((key) => (waitUntil.get(key) ?? 0) - Date.now()));

/**
 * Records a 429: requests to the endpoint, and to every endpoint of its origin sharing the budget its Lucene-Suite-Limit header names,
 * wait for its Retry-After seconds (5 when missing or invalid, at most 60). An HTTP-date Retry-After counts as invalid.
 * @param url The endpoint URL, absolute or relative to the page.
 * @param answer The 429 response.
 */
export function noteRateLimit(url: string, answer: { headers?: { get(name: string): string | null } }) {
  const seconds = Number(answer.headers?.get?.("Retry-After") || NaN);
  const until = Date.now() + (seconds > 0 ? Math.min(seconds * 1000, MAX_WAIT_MS) : DEFAULT_WAIT_MS);
  for (const key of waitKeys(url, answer.headers?.get?.(LIMIT_HEADER))) waitUntil.set(key, until);
}
