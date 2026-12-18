import type { RowAction } from "./insights.ts";
import { text } from "../text.ts";

/** What an AI review looks at: no-result searches, synonym ideas, or suggestions to block. */
export type ReviewKind = "noResults" | "synonyms" | "suggestions";

export const REVIEW_KINDS: readonly ReviewKind[] = ["noResults", "synonyms", "suggestions"];

/** What a no-result search lacks, as the AI service judged it. */
export type TriageKind = "typo" | "missingSynonym" | "missingContent" | "outOfScope";

/** Why a suggestion should be blocked, as the AI service judged it. */
export type FlagReason = "offensive" | "personalData" | "sensitiveTopic";

export interface TriageRow {
  readonly queryText: string;
  readonly hasPlaceholder: boolean;
  /** No-result searches in the range. */
  readonly searches: number;
  readonly kind: TriageKind;
  /** The corrected spelling, the synonym or the topic; null when the service gave none. */
  readonly suggestion: string | null;
}

export interface SynonymIdea {
  readonly kind: "twoWay" | "oneWay";
  /** The words a one-way synonym expands; null for two-way. */
  readonly input: string | null;
  readonly terms: readonly string[];
  /** The reported searches it would help. */
  readonly fixes: readonly string[];
  readonly searches: number;
}

export interface FlaggedSuggestion {
  readonly suggestion: string;
  readonly searches: number;
  readonly reason: FlagReason;
}

/** The AiReview command's answer: a refusal or invalid input as `error`, the AI service's failure as `failed`, or the kind's rows. */
export interface AiReviewResult {
  readonly error?: string | null;
  readonly failed: boolean;
  readonly noResults: readonly TriageRow[];
  readonly synonyms: readonly SynonymIdea[];
  readonly suggestions: readonly FlaggedSuggestion[];
}

/** The panel's state: nothing run yet, a run in progress, an error to show, or a run's results. */
export type ReviewState =
  | { readonly status: "idle" }
  | { readonly status: "running" }
  | { readonly status: "error"; readonly message: string }
  | { readonly status: "results"; readonly kind: ReviewKind; readonly result: AiReviewResult };

export type ReviewEvent =
  | { readonly type: "run" }
  | { readonly type: "cancel" }
  | { readonly type: "answer"; readonly kind: ReviewKind; readonly result: AiReviewResult | undefined }
  | { readonly type: "kind" };

/**
 * The panel's state after an event. Cancel (or closing the panel) goes back to idle, as a run is not stored; a missing answer or the service's failure shows the generic error, with
 * no technical detail; the server's own message (AI review off, invalid range) is shown as it is; picking another kind discards the last run.
 */
export const reviewReducer = (state: ReviewState, event: ReviewEvent): ReviewState => {
  switch (event.type) {
    case "run":
      return { status: "running" };
    case "cancel":
      return { status: "idle" };
    case "kind":
      return state.status === "running" ? state : { status: "idle" };
    case "answer":
      if (state.status !== "running") {
        return state;
      }
      if (event.result === undefined || event.result.failed) {
        return { status: "error", message: text("lucenesuite.client.aireview.failed") };
      }
      return event.result.error ? { status: "error", message: event.result.error } : { status: "results", kind: event.kind, result: event.result };
  }
};

/** The row actions a no-result search gets for its kind, in the query table's order. */
export const triageActions = (kind: TriageKind): readonly RowAction[] =>
  kind === "typo" || kind === "missingSynonym" ? ["tester", "synonym"] : ["tester", "rule"];

/** The word Add synonym hands over with the search: the corrected spelling or the synonym; none for the other kinds. */
export const synonymOf = (row: TriageRow): string | undefined =>
  (row.kind === "typo" || row.kind === "missingSynonym") && row.suggestion !== null ? row.suggestion : undefined;

/** The searches the site has no content for. */
export const contentGaps = (rows: readonly TriageRow[]): readonly TriageRow[] => rows.filter((row) => row.kind === "missingContent");

/** The content gaps as plain text for the clipboard: one search per line, with its topic in parentheses when the service named one. */
export const contentGapText = (rows: readonly TriageRow[]): string =>
  contentGaps(rows)
    .map((row) => (row.suggestion !== null && row.suggestion !== row.queryText ? `${row.queryText} (${row.suggestion})` : row.queryText))
    .join("\n");

/**
 * What Add synonym hands to Create synonym for an idea: its first term as the query and the rest as more terms. The hand-over carries terms
 * only, so a one-way idea's input is not handed over; the editor sets Kind and Input.
 */
export const synonymHandoff = (idea: SynonymIdea): { readonly query: string; readonly terms: readonly string[] } => ({
  query: idea.terms[0] ?? "",
  terms: idea.terms.slice(1),
});

/** The kind's label for the panel's choice. */
export const reviewKindLabel = (kind: ReviewKind): string =>
  ({
    noResults: () => text("lucenesuite.client.aireview.kind.noresults"),
    synonyms: () => text("lucenesuite.client.aireview.kind.synonyms"),
    suggestions: () => text("lucenesuite.client.aireview.kind.suggestions"),
  })[kind]();

/** A no-result kind's label. */
export const triageKindLabel = (kind: TriageKind): string =>
  ({
    typo: () => text("lucenesuite.client.aireview.triage.typo"),
    missingSynonym: () => text("lucenesuite.client.aireview.triage.missingsynonym"),
    missingContent: () => text("lucenesuite.client.aireview.triage.missingcontent"),
    outOfScope: () => text("lucenesuite.client.aireview.triage.outofscope"),
  })[kind]();

/** A block reason's label. */
export const flagReasonLabel = (reason: FlagReason): string =>
  ({
    offensive: () => text("lucenesuite.client.aireview.reason.offensive"),
    personalData: () => text("lucenesuite.client.aireview.reason.personaldata"),
    sensitiveTopic: () => text("lucenesuite.client.aireview.reason.sensitivetopic"),
  })[reason]();
