import { text } from "../text.ts";

/** A language of the index, as the page offers it. */
export interface LanguageChoice {
  readonly name: string;
  readonly displayName: string;
}

/** A registered ranking method; the standard ranking has an empty identifier. */
export interface RankingMethodChoice {
  readonly identifier: string;
  readonly name: string;
  readonly description: string | null;
}

/** The Relevance page's template properties. */
export interface RelevanceTemplateProps {
  readonly canManage: boolean;
  /** Whether Draft with AI is offered. */
  readonly canDraft: boolean;
  readonly languages: readonly LanguageChoice[];
  readonly rankingMethods: readonly RankingMethodChoice[];
  readonly indexRankingMethod: string;
}

/** A listed search, as the Measure command returns it. */
export interface RelevanceRow {
  readonly query: string;
  readonly gradedResults: number;
  readonly drafts: number;
  readonly ndcg: number | null;
  readonly lastGraded: string | null;
}

/** The Measure command's answer. */
export interface MeasureResult {
  readonly error: string | null;
  readonly rankingMethod: string;
  readonly meanNdcg: number | null;
  readonly scoredSearches: number;
  readonly rows: readonly RelevanceRow[];
}

/** A search result with its stored grade, as the Search command returns it. */
export interface SearchResult {
  readonly itemGuid: string;
  readonly title: string;
  /** A safe link to the item; null when there is none. */
  readonly url: string | null;
  readonly grade: number | null;
  readonly isDraft: boolean;
}

/** The Search command's answer. */
export interface SearchAnswer {
  readonly error: string | null;
  readonly query: string;
  readonly results: readonly SearchResult[];
}

/** The answer of SaveGrades, DeleteQuery and AddTopSearches. */
export interface ChangeResult {
  readonly error: string | null;
  readonly count: number;
}

/** A frequent search not listed yet. */
export interface TopSearch {
  readonly query: string;
  readonly searches: number;
}

/** The DraftGrades command's answer. */
export interface DraftResult {
  readonly error: string | null;
  readonly failed: boolean;
  readonly grades: readonly { readonly itemGuid: string; readonly grade: number }[];
}

/** The TopSearches command's answer. */
export interface TopSearchesResult {
  readonly error: string | null;
  readonly searches: readonly TopSearch[];
}

/** The grades from Not relevant (0) to Perfect (3). */
export const GRADES = [0, 1, 2, 3] as const;

/**
 * A grade's name in the admin's language.
 * @param grade 0 to 3.
 * @returns Not relevant, Somewhat, Relevant or Perfect.
 */
export const gradeLabel = (grade: number): string =>
  [
    text("lucenesuite.client.relevance.grade.0"),
    text("lucenesuite.client.relevance.grade.1"),
    text("lucenesuite.client.relevance.grade.2"),
    text("lucenesuite.client.relevance.grade.3"),
  ][grade] ?? String(grade);

/** A result in the grading panel: its stored grade, the grade being edited, and whether that grade is a draft no person confirmed. */
export interface GradedResult extends SearchResult {
  /** The grade as stored when the search ran; null when none. */
  readonly stored: number | null;
  /** Whether the stored grade is a draft. */
  readonly storedDraft: boolean;
}

/** The grading panel's state. */
export type PanelState =
  | { readonly status: "idle" }
  | { readonly status: "loading"; readonly query: string }
  | { readonly status: "error"; readonly query: string; readonly message: string }
  | {
      readonly status: "ready" | "saving" | "saved";
      readonly query: string;
      readonly results: readonly GradedResult[];
      readonly error?: string;
    };

export type PanelAction =
  | { readonly type: "search"; readonly query: string }
  | { readonly type: "answer"; readonly answer: SearchAnswer | undefined }
  | { readonly type: "grade"; readonly itemGuid: string; readonly grade: number | null }
  | { readonly type: "confirm"; readonly itemGuid: string }
  | { readonly type: "drafts"; readonly grades: DraftResult["grades"] }
  | { readonly type: "save" }
  | { readonly type: "saved"; readonly result: ChangeResult | undefined }
  | { readonly type: "reset" };

/**
 * The grading panel's next state. A changed or confirmed grade is no longer a draft; a save that fails keeps the edits.
 * @param state The current state.
 * @param action What happened.
 * @returns The next state.
 */
export const panelReducer = (state: PanelState, action: PanelAction): PanelState => {
  switch (action.type) {
    case "search":
      return { status: "loading", query: action.query };
    case "answer":
      if (state.status !== "loading") {
        return state;
      }
      if (action.answer === undefined || action.answer.error) {
        return { status: "error", query: state.query, message: action.answer?.error ?? text("lucenesuite.client.relevance.searchfailed") };
      }
      return {
        status: "ready",
        query: action.answer.query,
        results: action.answer.results.map((result) => ({ ...result, stored: result.grade, storedDraft: result.isDraft })),
      };
    case "grade":
    case "confirm":
      if (state.status !== "ready" && state.status !== "saved") {
        return state;
      }
      return {
        status: "ready",
        query: state.query,
        results: state.results.map((result) =>
          result.itemGuid !== action.itemGuid ? result : { ...result, grade: action.type === "grade" ? action.grade : result.grade, isDraft: false },
        ),
      };
    case "drafts": {
      if (state.status !== "ready" && state.status !== "saved") {
        return state;
      }
      // Drafts fill only results nobody graded; a grade a person set or kept stays as it is.
      const drafted = new Map(action.grades.map((draft) => [draft.itemGuid.toLowerCase(), draft.grade]));
      return {
        status: "ready",
        query: state.query,
        results: state.results.map((result) => {
          const grade = drafted.get(result.itemGuid.toLowerCase());
          return result.grade === null && grade !== undefined ? { ...result, grade, isDraft: true } : result;
        }),
      };
    }
    case "save":
      return state.status === "ready" ? { ...state, status: "saving", error: undefined } : state;
    case "saved":
      if (state.status !== "saving") {
        return state;
      }
      if (action.result === undefined || action.result.error) {
        return { ...state, status: "ready", error: action.result?.error ?? text("lucenesuite.client.relevance.savefailed") };
      }
      // What was saved is now what is stored.
      return { ...state, status: "saved", results: state.results.map((result) => ({ ...result, stored: result.grade, storedDraft: result.isDraft })) };
    case "reset":
      return { status: "idle" };
  }
};

/** One item's grade for SaveGrades; a null grade deletes the stored one. */
export interface GradeChange {
  readonly itemGuid: string;
  readonly grade: number | null;
  readonly isDraft: boolean;
}

/**
 * The grades SaveGrades stores: every graded result (a draft stays a draft), and a null grade for each stored grade a person cleared.
 * Results never graded are left out.
 * @param results The panel's results.
 * @returns The changes to send.
 */
export const gradeChanges = (results: readonly GradedResult[]): GradeChange[] =>
  results
    .filter((result) => result.grade !== null || result.stored !== null)
    .map((result) => ({ itemGuid: result.itemGuid, grade: result.grade, isDraft: result.grade !== null && result.isDraft }));

/**
 * Whether the panel holds grades that are not saved.
 * @param results The panel's results.
 * @returns True when a grade or its draft flag differs from the stored one.
 */
export const hasChanges = (results: readonly GradedResult[]): boolean =>
  results.some((result) => result.grade !== result.stored || (result.grade !== null && result.isDraft !== result.storedDraft));

/**
 * The name of a ranking method.
 * @param methods The registered methods.
 * @param identifier The method's identifier; empty for the standard ranking.
 * @returns Its name, or the identifier when it is not registered.
 */
export const methodName = (methods: readonly RankingMethodChoice[], identifier: string): string =>
  methods.find((method) => method.identifier.toLowerCase() === identifier.toLowerCase())?.name ?? identifier;

/**
 * An NDCG score as the page shows it, with two decimals in the admin's locale.
 * @param value 0 to 1; null when the search has no relevant result graded.
 * @param locale The admin's formatting culture.
 * @returns The score, or a dash for none.
 */
export const formatNdcg = (value: number | null, locale: string | undefined): string =>
  value === null ? "—" : new Intl.NumberFormat(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value);

/**
 * The page header's baseline sentence, as in "Mean NDCG@10: 0.71 over 24 graded searches (Standard ranking)".
 * @param result The measure.
 * @param methods The registered methods, for the measured method's name.
 * @param locale The admin's formatting culture.
 * @returns The sentence; a hint to grade when no search has a score.
 */
export const baselineText = (result: MeasureResult, methods: readonly RankingMethodChoice[], locale: string | undefined): string =>
  result.meanNdcg === null
    ? text("lucenesuite.client.relevance.baseline.none")
    : text("lucenesuite.client.relevance.baseline", {
        count: result.scoredSearches,
        mean: formatNdcg(result.meanNdcg, locale),
        searches: new Intl.NumberFormat(locale).format(result.scoredSearches),
        method: methodName(methods, result.rankingMethod),
      });
