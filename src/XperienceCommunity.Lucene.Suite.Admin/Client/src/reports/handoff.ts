// A one-time hand-over of a report query, an item's GUID or unsaved field weights to the page an action opens. It lives in sessionStorage (this tab
// only) because admin URLs cannot carry state, and it is bound to the exact target page so it can never fill an
// existing rule, synonym or suggestion.

// "ruleCondition" is the query that goes with a pinned or hidden item. It is kept under its own key, so the rule editor's
// pins, hides and conditions each read and clear their part, whichever loads first.
export type HandoffTarget =
  | "queryTester"
  | "queryTesterDraft"
  | "queryTesterVariant"
  | "indexSettingsDraft"
  | "ruleCreate"
  | "synonymCreate"
  | "suggestionCreate"
  | "rulePin"
  | "ruleHide"
  | "ruleCondition";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Most entries a field weights draft may hold; the server refuses more. */
export const MAX_DRAFT_FIELDS = 50;

/**
 * The field weights draft check on read, for the query tester and for the way back to Index settings: a JSON object of 1–50 field names, each mapped to a positive finite number.
 * Anything else (arrays, strings, null, empty objects, non-number weights) is refused. The server checks the draft again.
 * @param payload The handed-over text.
 * @returns Whether the page may use it.
 */
export const isDraftPayload = (payload: string): boolean => {
  try {
    const value: unknown = JSON.parse(payload);
    if (typeof value !== "object" || value === null || Array.isArray(value)) {
      return false;
    }
    const weights = Object.values(value as Record<string, unknown>);
    return weights.length > 0 && weights.length <= MAX_DRAFT_FIELDS && weights.every((weight) => typeof weight === "number" && Number.isFinite(weight) && weight > 0);
  } catch {
    return false;
  }
};

/** A test variant to view in the query tester: the test's ID and a variant key other than the control, as "12:b". */
const VARIANT = /^[1-9]\d{0,9}:[bcd]$/;

/** Most characters of a rule condition's text (the server's limit); a longer query is not handed over as a condition. */
export const MAX_CONDITION_LENGTH = 200;

/** True for a query a rule condition can hold: not blank and at most {@link MAX_CONDITION_LENGTH} characters once trimmed. */
export const isConditionText = (query: string) => {
  const text = query.trim();
  return text.length > 0 && text.length <= MAX_CONDITION_LENGTH;
};

/**
 * The item targets carry an ItemGuid, the draft targets field weights, the variant target a test and variant key and the condition target a condition text;
 * anything else in them is refused on read.
 */
const validPayload = (target: HandoffTarget, payload: string) =>
  target === "rulePin" || target === "ruleHide"
    ? GUID.test(payload)
    : target === "queryTesterDraft" || target === "indexSettingsDraft"
      ? isDraftPayload(payload)
      : target === "queryTesterVariant"
        ? VARIANT.test(payload)
        : target === "ruleCondition"
          ? isConditionText(payload)
          : true;

export interface StorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

interface Handoff {
  readonly target: HandoffTarget;
  readonly path: string;
  readonly query: string;
  /** More entries for a list target (the synonym terms editor), after the query; absent for every other target. */
  readonly terms?: readonly string[];
  /** The content language code name the query was reported in, for the query tester; absent for every language. */
  readonly language?: string;
  readonly expires: number;
}

/** Most extra entries a handoff carries; the editor that takes them applies its own limits on top. */
export const MAX_HANDED_TERMS = 10;

const KEY = "lucene-suite:handoff";
const CONDITION_KEY = "lucene-suite:handoff:condition";

/** The storage key of a target's handoff. */
const keyOf = (target: HandoffTarget) => (target === "ruleCondition" ? CONDITION_KEY : KEY);
export const HANDOFF_LIFETIME_MS = 2 * 60 * 1000;

const session = (): StorageLike | null => {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
};

/**
 * Leaves a query for the page at targetPath (admin-root-relative, e.g. "/site-search/indexes/4/rules/create").
 * `terms` adds more entries after the query for a list target; only {@link peekTerms} reads them.
 * `language` adds the content language the query was reported in; only {@link peekLanguage} reads it.
 * Every other handoff also removes a condition left earlier, so it never joins an item it was not given with.
 */
export const give = (
  target: HandoffTarget,
  targetPath: string,
  query: string,
  now = Date.now(),
  storage = session(),
  terms: readonly string[] = [],
  language: string | null = null,
): void => {
  try {
    const handoff: Handoff = {
      target,
      path: targetPath,
      query,
      expires: now + HANDOFF_LIFETIME_MS,
      ...(terms.length > 0 ? { terms: terms.slice(0, MAX_HANDED_TERMS) } : {}),
      ...(language ? { language } : {}),
    };
    if (target !== "ruleCondition") {
      storage?.removeItem(CONDITION_KEY);
    }
    storage?.setItem(keyOf(target), JSON.stringify(handoff));
  } catch {
    // Storage full or blocked: the target simply opens empty.
  }
};

/** The query left for this target on this exact page, if not expired; reads only, so it is safe in render. */
export const peek = (target: HandoffTarget, currentPath: string, now = Date.now(), storage = session()): string | null => {
  try {
    const raw = storage?.getItem(keyOf(target));
    if (!raw) {
      return null;
    }
    const entry = JSON.parse(raw) as Partial<Handoff>;
    return entry.target === target &&
      typeof entry.path === "string" &&
      entry.path.length > 0 &&
      currentPath.endsWith(entry.path) &&
      typeof entry.query === "string" &&
      validPayload(target, entry.query) &&
      typeof entry.expires === "number" &&
      entry.expires >= now
      ? entry.query
      : null;
  } catch {
    return null;
  }
};

/**
 * The query and any extra entries left for this target on this exact page, query first; null when there is no valid
 * handoff. Entries that are not non-empty strings are dropped, and at most {@link MAX_HANDED_TERMS} extras are read.
 */
export const peekTerms = (target: HandoffTarget, currentPath: string, now = Date.now(), storage = session()): string[] | null => {
  const query = peek(target, currentPath, now, storage);
  if (query === null) {
    return null;
  }
  try {
    const extra: unknown = (JSON.parse(storage?.getItem(KEY) ?? "{}") as Partial<Handoff>).terms;
    return [
      query,
      ...(Array.isArray(extra) ? extra.filter((term): term is string => typeof term === "string" && term.trim().length > 0).slice(0, MAX_HANDED_TERMS) : []),
    ];
  } catch {
    return [query];
  }
};

/**
 * The content language left with the query for this target on this exact page; null when there is no valid handoff or it carries no language.
 * The page that reads it still checks the name against the languages it offers.
 */
export const peekLanguage = (target: HandoffTarget, currentPath: string, now = Date.now(), storage = session()): string | null => {
  if (peek(target, currentPath, now, storage) === null) {
    return null;
  }
  try {
    const language: unknown = (JSON.parse(storage?.getItem(keyOf(target)) ?? "{}") as Partial<Handoff>).language;
    return typeof language === "string" && language.trim().length > 0 ? language : null;
  } catch {
    return null;
  }
};

/** Removes the handoff if it was left for this target on this page (used or expired); idempotent. */
export const clear = (target: HandoffTarget, currentPath: string, storage = session()): void => {
  try {
    const raw = storage?.getItem(keyOf(target));
    const entry = raw ? (JSON.parse(raw) as Partial<Handoff>) : null;
    if (entry?.target === target && typeof entry.path === "string" && entry.path.length > 0 && currentPath.endsWith(entry.path)) {
      storage?.removeItem(keyOf(target));
    }
  } catch {
    // Nothing to clear.
  }
};

/** Takes the query once when it was left for this target on this exact page and has not expired; otherwise null. */
export const take = (target: HandoffTarget, currentPath: string, now = Date.now(), storage = session()): string | null => {
  const query = peek(target, currentPath, now, storage);
  clear(target, currentPath, storage);
  return query;
};

/** The index identifier in an admin path such as "/admin/site-search/indexes/4/reports". */
export const indexFromPath = (pathname: string): string | null => /\/site-search\/indexes\/(\d+)(?:\/|$)/.exec(pathname)?.[1] ?? null;

export interface SavedReportState {
  readonly from: string;
  readonly to: string;
  readonly preset: string;
  readonly sort: string;
  readonly page: number;
  /** Selected dashboard metric id; the caller validates it (metricById). */
  readonly metric?: string;
  /** Rows per page of the query table; dropped on load unless one of QUERY_PAGE_SIZES. */
  readonly pageSize?: number;
  /** Selected source ({ kind, endpoint }); the caller validates it against the offered endpoints (offeredSource). */
  readonly source?: unknown;
  /** Selected language ({ kind, name }); the caller validates it against the offered languages (offeredLanguage). */
  readonly language?: unknown;
  /** Selected segment ID as text; the caller validates it against the offered segments (offeredSegment). */
  readonly segment?: unknown;
}

export const QUERY_PAGE_SIZES = [10, 25, 50] as const;

const stateKey = (index: string) => `lucene-suite:reports:${index}`;

/** Drops a page size the query table does not offer. */
const withPageSize = ({ pageSize, ...state }: SavedReportState): SavedReportState =>
  QUERY_PAGE_SIZES.some((size) => size === pageSize) ? { ...state, pageSize } : state;

export const saveReportState = (index: string | null, state: SavedReportState, storage = session()): void => {
  if (index === null) {
    return;
  }
  try {
    storage?.setItem(stateKey(index), JSON.stringify(state));
  } catch {
    // Not saved: the page opens with its defaults next time.
  }
};

/** The saved state of this index's report, or null when missing or malformed; the caller validates the range. */
export const loadReportState = (index: string | null, storage = session()): SavedReportState | null => {
  if (index === null) {
    return null;
  }
  try {
    const raw = storage?.getItem(stateKey(index));
    const state = raw ? (JSON.parse(raw) as Partial<SavedReportState>) : null;
    return state && typeof state.from === "string" && typeof state.to === "string" && typeof state.preset === "string" && typeof state.sort === "string" && Number.isInteger(state.page) && state.page! >= 1
      ? withPageSize(state as SavedReportState)
      : null;
  } catch {
    return null;
  }
};
