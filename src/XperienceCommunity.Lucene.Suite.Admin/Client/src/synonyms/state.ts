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

/** What a key pressed on an entry of the list does: move focus to another entry, or remove the entry and move focus. */
export type ListKeyAction = { readonly focus: number } | { readonly remove: number; readonly focus: number | "input" };

/**
 * The list's keyboard model: Left and Right move one entry (stopping at the ends), Home and End go to the first and last,
 * Delete and Backspace remove the focused entry. Indexes are positions in the list as shown.
 * @param key The pressed key (`KeyboardEvent.key`).
 * @param index Position of the focused entry.
 * @param count Entries shown.
 * @returns The action, or undefined for any other key.
 */
export const listKeyAction = (key: string, index: number, count: number): ListKeyAction | undefined => {
  switch (key) {
    case "ArrowLeft":
      return { focus: Math.max(0, index - 1) };
    case "ArrowRight":
      return { focus: Math.min(count - 1, index + 1) };
    case "Home":
      return { focus: 0 };
    case "End":
      return { focus: count - 1 };
    case "Delete":
    case "Backspace":
      return { remove: index, focus: focusAfterRemove(index, count) };
    default:
      return undefined;
  }
};

/** An entry shown in the list, with its position in the stored entries. */
export interface ShownEntry {
  readonly term: string;
  /** Position in the stored entries, which removal and server errors use. */
  readonly index: number;
}

/**
 * The entries a filter shows, in stored order, each with its stored position.
 * @param terms Stored entries.
 * @param query Filter text; matches any part of an entry, ignoring case. Empty shows every entry.
 * @returns The shown entries.
 */
export const filterEntries = (terms: readonly string[], query: string): ShownEntry[] => {
  const needle = query.trim().toLowerCase();
  return terms.map((term, index) => ({ term, index })).filter((entry) => needle === "" || entry.term.toLowerCase().includes(needle));
};

/** Most entries a list holds before it offers a filter. */
export const FILTER_ABOVE = 30;

/** Whether the filter field shows: above {@link FILTER_ABOVE} entries, or while it still holds text. */
export const showsFilter = (count: number, query: string) => count > FILTER_ABOVE || query.trim() !== "";

/** Whether any of the added entries is hidden by the filter, so the filter must be cleared for them to show. */
export const hiddenByFilter = (added: readonly string[], query: string) => added.some((term) => filterEntries([term], query).length === 0);

/**
 * The entry count: "175 words", or "12 of 175 words" while a filter hides some.
 * @param count Stored entries.
 * @param noun Wording.
 * @param shown Entries shown; the same as `count` when nothing is filtered.
 */
export const countText = (count: number, noun: ChipNoun, shown = count) => {
  const total = `${count.toLocaleString("en-US")} ${count === 1 ? noun : `${noun}s`}`;
  return shown === count ? total : `${shown.toLocaleString("en-US")} of ${total}`;
};

/** The entries as the text mode shows them: one per line. */
export const formatText = (terms: readonly string[]) => terms.join("\n");

/** What the text mode's text holds: the entries, with how many duplicates and blank lines were dropped, or the first invalid line. */
export type TextParse =
  | { readonly ok: true; readonly terms: string[]; readonly duplicates: number; readonly blankLines: number }
  | {
      readonly ok: false;
      /** The message, naming the line. */
      readonly error: string;
      /** The invalid line, counted from 1. */
      readonly line: number;
      /** Every non-blank entry as typed, the invalid one included, so a save of this text is refused by the server. */
      readonly entries: string[];
    };

/**
 * Reads the text mode's text: one entry per line, or, with `splitOnSpaces` (stopwords), every word of a line, split like a paste.
 * Blank lines and duplicates (by match key) are dropped and counted; trailing blank lines are not counted.
 * @param text The text.
 * @param options Limits, splitting and wording.
 * @returns The entries, or the first line holding an invalid entry or going over the limit.
 */
export const parseText = (text: string, options: PasteOptions): TextParse => {
  const noun = options.noun ?? "term";
  const trimmed = text.replace(/\s+$/, "");
  const lines = trimmed === "" ? [] : trimmed.split(/\r?\n/);
  const partsOf = (line: string) => (options.splitOnSpaces ? line.split(/[,\s]+/) : [line]).filter((part) => part.trim() !== "");
  let terms: string[] = [];
  let duplicates = 0;
  let blankLines = 0;
  for (const [i, line] of lines.entries()) {
    if (line.trim() === "") {
      blankLines++;
      continue;
    }
    for (const part of partsOf(line)) {
      const result = tryAdd(terms, part, options.maxTerms, options.maxLength, noun);
      if (!("error" in result)) {
        terms = result.terms;
      } else if (result.reason === "duplicate") {
        duplicates++;
      } else {
        return { ok: false, error: `Line ${i + 1}: ${result.error}`, line: i + 1, entries: lines.flatMap(partsOf).map((entry) => entry.trim().replace(/\s+/g, " ")) };
      }
    }
  }
  return { ok: true, terms, duplicates, blankLines };
};

/**
 * The message after the text mode was applied: what was dropped.
 * @returns "Removed 2 duplicate words and 1 blank line.", or undefined when nothing was dropped.
 */
export const droppedMessage = (duplicates: number, blankLines: number, noun: ChipNoun) => {
  const parts = [
    duplicates === 0 ? undefined : `${duplicates} duplicate ${duplicates === 1 ? noun : `${noun}s`}`,
    blankLines === 0 ? undefined : `${blankLines} blank ${blankLines === 1 ? "line" : "lines"}`,
  ].filter((part) => part !== undefined);
  return parts.length === 0 ? undefined : `Removed ${parts.join(" and ")}.`;
};

/** Stored kind of a one-way synonym (SynonymSerializer.OneWay). */
export const ONE_WAY = "oneWay";

/** Entries named in a sentence before "and N more". */
const NAMED_TERMS = 5;

/** Numbers spelled out in sentences, up to the most terms a synonym holds. */
const NUMBER_WORDS = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];

/** "sofa, couch, settee", or the first five and "and N more". */
const termList = (terms: readonly string[]) =>
  terms.length > NAMED_TERMS ? `${terms.slice(0, NAMED_TERMS).join(", ")} and ${terms.length - NAMED_TERMS} more` : terms.join(", ");

/**
 * What a search does with a synonym, in one sentence; or, while it has fewer entries than its kind needs, what is missing.
 * @param kind Stored kind; anything but one-way reads as two-way, the form's default.
 * @param input The one-way input term.
 * @param terms The terms.
 * @returns E.g. "Searching any of sofa, couch, settee finds all three." or "Searching tv also finds television, flat screen."
 */
export const synonymSentence = (kind: string | undefined, input: string | undefined, terms: readonly string[]) => {
  if (kind === ONE_WAY) {
    const from = input?.trim() ?? "";
    if (from === "" && terms.length === 0) {
      return "Enter the input term and add at least one term.";
    }
    if (from === "") {
      return "Enter the input term.";
    }
    return terms.length === 0 ? "Add at least one term." : `Searching ${from} also finds ${termList(terms)}.`;
  }
  if (terms.length < 2) {
    return terms.length === 0 ? "Add at least two terms." : "Add one more term.";
  }
  const all = terms.length === 2 ? "both" : `all ${NUMBER_WORDS[terms.length] ?? terms.length}`;
  return `Searching any of ${termList(terms)} finds ${all}.`;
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
