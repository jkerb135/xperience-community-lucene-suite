import type { RuleError } from "../rules/state";

const letterOrDigit = /[\p{L}\p{Nd}]/u;

/** Trims leading and trailing characters that are not letters or digits from one word. */
const trimWord = (word: string) => {
  let start = 0;
  let end = word.length;
  while (start < end && !letterOrDigit.test(word[start])) {
    start++;
  }
  while (end > start && !letterOrDigit.test(word[end - 1])) {
    end--;
  }
  return word.slice(start, end);
};

/** Mirrors the server's SynonymEngine.MatchKey, so duplicate checks agree (shared vectors in the tests). */
export const matchKey = (text: string) =>
  text
    .trim()
    .toLowerCase()
    .split(/\s+/)
    .map(trimWord)
    .filter((word) => word.length > 0)
    .join(" ");

/** Reads the stored entries JSON; malformed JSON or a non-array reads as no entries, and non-string entries as empty strings. */
export const parseTerms = (json: string | undefined): string[] => {
  try {
    const parsed: unknown = JSON.parse(json?.trim() ? json : "[]");
    return Array.isArray(parsed) ? parsed.map((term) => (typeof term === "string" ? term : "")) : [];
  } catch {
    return [];
  }
};

/** No terms is an empty value, so the server's required check (skipped until save) reports it. */
export const serializeTerms = (terms: readonly string[]) => (terms.length === 0 ? "" : JSON.stringify(terms));

/** What the editor calls one entry in its messages: a synonym "term" or a stopword "word". */
export type ChipNoun = "term" | "word";

/** Why an entry was not added; `duplicate` and `limit` let a paste skip or stop instead of failing. */
type AddFailure = { error: string; reason: "empty" | "invalid" | "duplicate" | "limit" };

/**
 * Checks and adds one entry.
 * @param terms Current entries.
 * @param text Typed or pasted text; inner whitespace collapses to one space.
 * @param maxTerms Most entries allowed.
 * @param maxLength Most characters per entry.
 * @param noun Wording of the messages.
 * @returns The new entries, or the error and its reason.
 */
const tryAdd = (terms: readonly string[], text: string, maxTerms: number, maxLength: number, noun: ChipNoun): { terms: string[] } | AddFailure => {
  const term = text.trim().replace(/\s+/g, " ");
  if (!term) {
    return { error: `Type a ${noun} to add.`, reason: "empty" };
  }
  if (!letterOrDigit.test(term)) {
    return { error: `A ${noun} needs a letter or digit.`, reason: "invalid" };
  }
  if (term.length > maxLength) {
    return { error: `At most ${maxLength} characters.`, reason: "invalid" };
  }
  if (terms.some((existing) => matchKey(existing) === matchKey(term))) {
    return { error: `"${term}" is already a ${noun}.`, reason: "duplicate" };
  }
  if (terms.length >= maxTerms) {
    return { error: `At most ${maxTerms} ${noun}s.`, reason: "limit" };
  }
  return { terms: [...terms, term] };
};

/**
 * Adds the typed text as a term, or explains why not.
 * @param terms Current entries.
 * @param text Typed text.
 * @param maxTerms Most entries allowed.
 * @param maxLength Most characters per entry.
 * @param noun Wording of the messages; "term" unless given.
 * @returns The new entries, or the error.
 */
export const addTerm = (terms: readonly string[], text: string, maxTerms: number, maxLength: number, noun: ChipNoun = "term"): { terms: string[] } | { error: string } => {
  const result = tryAdd(terms, text, maxTerms, maxLength, noun);
  return "error" in result ? { error: result.error } : result;
};

/** Options of {@link addPasted}. */
export interface PasteOptions {
  readonly maxTerms: number;
  readonly maxLength: number;
  /** Also split on spaces and tabs (stopwords are single words); synonym terms may be phrases, so they never do. */
  readonly splitOnSpaces: boolean;
  readonly noun?: ChipNoun;
}

/** Whether pasted text holds a separator, so the paste should be split into entries instead of typed. */
export const hasSeparator = (text: string, splitOnSpaces: boolean) => (splitOnSpaces ? /[,\s]/ : /[,\r\n]/).test(text.trim());

/**
 * Adds whole entries (never split on separators), skipping any that are empty, duplicate, too long or over the limit.
 * Used for entries handed over by another page, which must not show errors before the user acts.
 * @param terms Current entries.
 * @param texts Entries to add, in order.
 * @param maxTerms Most entries allowed.
 * @param maxLength Most characters per entry.
 * @param noun Wording of the (discarded) messages.
 * @returns The entries after adding.
 */
export const addEach = (terms: readonly string[], texts: readonly string[], maxTerms: number, maxLength: number, noun: ChipNoun = "term"): string[] =>
  texts.reduce<string[]>((next, text) => {
    const result = tryAdd(next, text, maxTerms, maxLength, noun);
    return "error" in result ? next : result.terms;
  }, [...terms]);

/**
 * Adds every part of pasted text as an entry, in order.
 * Parts are split on commas and new lines (and whitespace with `splitOnSpaces`); empty parts are dropped,
 * duplicates of existing or earlier parts (by match key) are skipped and counted, and the limit stops adding.
 * @param terms Current entries.
 * @param text Pasted text.
 * @param options Limits, splitting and wording.
 * @returns The new entries, how many were added and skipped as duplicates, and the first error (the limit, or an invalid part, which is skipped).
 */
export const addPasted = (terms: readonly string[], text: string, options: PasteOptions) => {
  const noun = options.noun ?? "term";
  const parts = text.split(options.splitOnSpaces ? /[,\s]+/ : /[,\r\n]+/).filter((part) => part.trim().length > 0);
  let next = [...terms];
  let added = 0;
  let skippedDuplicates = 0;
  let error: string | undefined;
  for (const part of parts) {
    const result = tryAdd(next, part, options.maxTerms, options.maxLength, noun);
    if (!("error" in result)) {
      next = result.terms;
      added++;
    } else if (result.reason === "duplicate") {
      skippedDuplicates++;
    } else if (result.reason === "limit") {
      error = result.error;
      break;
    } else {
      error ??= result.error;
    }
  }
  return { terms: next, added, skippedDuplicates, error };
};

/**
 * The one message shown after a paste: the error, then how many duplicates were skipped.
 * @param result What {@link addPasted} returned.
 * @param noun Wording of the message.
 * @returns The message, or undefined when there is nothing to report.
 */
export const pasteMessage = (result: { skippedDuplicates: number; error?: string }, noun: ChipNoun = "term") => {
  const skipped =
    result.skippedDuplicates === 0
      ? undefined
      : `Skipped ${result.skippedDuplicates} duplicate ${result.skippedDuplicates === 1 ? noun : `${noun}s`}.`;
  return [result.error, skipped].filter((part) => part !== undefined).join(" ") || undefined;
};

/**
 * What to do with the Add input's text when the marketer presses Enter, clicks Add or leaves the input:
 * an empty input does nothing; a valid term is added (input cleared); an invalid one stays with its error.
 */
export const commitPending = (terms: readonly string[], text: string, maxTerms: number, maxLength: number, noun: ChipNoun = "term") => {
  if (!text.trim()) {
    return { terms: [...terms], text: "", error: undefined };
  }
  const result = addTerm(terms, text, maxTerms, maxLength, noun);
  return "error" in result ? { terms: [...terms], text, error: result.error } : { terms: result.terms, text: "", error: undefined };
};

/** Focus target after removing chip `index` from `count` chips: the next chip, else the previous, else the Add input. */
export const focusAfterRemove = (index: number, count: number): number | "input" => {
  const remaining = count - 1;
  if (remaining === 0) {
    return "input";
  }
  return index < remaining ? index : index - 1;
};

/**
 * Splits server errors into per-entry messages (by index) and the rest.
 * @param errors Server errors.
 * @param root Path of the entry array: "terms" for synonyms, "words" for stopwords.
 */
export const termErrors = (errors: readonly RuleError[], root: "terms" | "words" = "terms") => {
  const byIndex = new Map<number, string>();
  const unmatched: RuleError[] = [];
  const entry = new RegExp(`^${root}\\[(\\d+)\\]$`);
  for (const error of errors) {
    const match = entry.exec(error.path);
    if (match) {
      const index = Number(match[1]);
      byIndex.set(index, byIndex.has(index) ? `${byIndex.get(index)} ${error.message}` : error.message);
    } else {
      unmatched.push(error);
    }
  }
  return { byIndex, unmatched };
};
