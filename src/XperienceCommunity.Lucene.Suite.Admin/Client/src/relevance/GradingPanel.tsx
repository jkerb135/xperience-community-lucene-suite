import { useEffect, useReducer, useRef, useState } from "react";
import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  ButtonType,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Input,
  NotificationBarAlert,
  NotificationBarInfo,
  RadioButton,
  RadioGroup,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
  Tag,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state.ts";
import { focusOnMount } from "../reports/dashboard.tsx";
import { Loading } from "../reports/patterns.tsx";
import { text } from "../text.ts";
import { GRADES, gradeChanges, gradeLabel, hasChanges, panelReducer, type ChangeResult, type DraftResult, type GradedResult, type SearchAnswer } from "./relevance.ts";

export interface GradingPanelProps {
  readonly isVisible: boolean;
  /** The search to grade; empty opens the panel with an empty search box. */
  readonly query: string;
  /** The language searched; null for every language. */
  readonly language: string | null;
  readonly canManage: boolean;
  /** Whether Draft with AI is offered. */
  readonly canDraft: boolean;
  readonly onClose: () => void;
  /** Called after grades are saved, so the listing reloads. */
  readonly onSaved: () => void;
}

/**
 * The grading side panel: runs a search as the admin preview does, shows its top results with a 0 to 3 grade each, and saves the
 * graded ones. A grade a person did not set or confirm keeps its Drafted tag and is saved as a draft.
 */
export const GradingPanel = ({ isVisible, query, language, canManage, canDraft, onClose, onSaved }: GradingPanelProps) => {
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [state, dispatch] = useReducer(panelReducer, { status: "idle" });
  const [typed, setTyped] = useState(query);
  const [drafting, setDrafting] = useState(false);
  const [draftError, setDraftError] = useState<string>();
  const draftRun = useRef<AbortController | undefined>(undefined);

  const search = async (value: string) => {
    if (value.trim() === "") {
      return;
    }
    draftRun.current?.abort();
    setDraftError(undefined);
    dispatch({ type: "search", query: value });
    const { latest, value: answer } = await request((abort) => executeCommand<SearchAnswer, object>("Search", { query: value, language }, undefined, abort));
    if (latest) {
      dispatch({ type: "answer", answer });
    }
  };

  // Opening the panel for a listed search runs it; closing it drops the results.
  useEffect(() => {
    setTyped(query);
    if (isVisible && query !== "") {
      void search(query);
    } else if (!isVisible) {
      // Closing the panel cancels a running draft.
      draftRun.current?.abort();
      setDraftError(undefined);
      dispatch({ type: "reset" });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isVisible, query, language]);

  const save = async () => {
    if (state.status !== "ready") {
      return;
    }
    dispatch({ type: "save" });
    let result: ChangeResult | undefined;
    try {
      result = await executeCommand<ChangeResult, object>("SaveGrades", { query: state.query, language, grades: gradeChanges(state.results) });
    } catch {
      result = undefined;
    }
    dispatch({ type: "saved", result });
    if (result !== undefined && !result.error) {
      onSaved();
    }
  };

  const draft = async () => {
    if (state.status !== "ready" && state.status !== "saved") {
      return;
    }
    const mine = new AbortController();
    draftRun.current = mine;
    setDrafting(true);
    setDraftError(undefined);
    let result: DraftResult | undefined;
    try {
      result = await executeCommand<DraftResult, object>("DraftGrades", { query: state.query, language }, undefined, mine);
    } catch {
      result = undefined;
    }
    if (mine.signal.aborted) {
      return;
    }
    setDrafting(false);
    if (result === undefined || result.failed || result.error) {
      setDraftError(result?.error ?? text("lucenesuite.client.aireview.failed"));
      return;
    }
    dispatch({ type: "drafts", grades: result.grades });
  };

  const results = state.status === "ready" || state.status === "saving" || state.status === "saved" ? state.results : undefined;
  return (
    <SidePanel
      headline={text("lucenesuite.client.relevance.panel.title")}
      size={SidePanelSize.Stackable}
      isVisible={isVisible}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onClose}
      footer={
        canManage && results !== undefined && results.length > 0 ? (
          <div style={{ display: "flex", gap: Spacing.M }}>
            <Button
              label={text("lucenesuite.client.relevance.save")}
              color={ButtonColor.Primary}
              inProgress={state.status === "saving"}
              disabled={state.status !== "ready" || drafting || !hasChanges(results)}
              onClick={() => void save()}
            />
            {canDraft && (
              <Button
                label={text("lucenesuite.client.relevance.draft")}
                icon="xp-magic-edit"
                color={ButtonColor.Secondary}
                inProgress={drafting}
                disabled={drafting || state.status === "saving" || results.every((result) => result.grade !== null)}
                onClick={() => void draft()}
              />
            )}
            <Button label={text("lucenesuite.client.common.close")} color={ButtonColor.Secondary} disabled={state.status === "saving"} onClick={onClose} />
          </div>
        ) : undefined
      }
    >
      {isVisible && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.L}>
            <form
              role="search"
              style={{ display: "flex", alignItems: "flex-end", gap: Spacing.M }}
              onSubmit={(event) => {
                event.preventDefault();
                void search(typed);
              }}
            >
              <div style={{ flex: "1 1 auto", maxWidth: "28rem" }}>
                <Input label={text("lucenesuite.client.relevance.search")} value={typed} onChange={(event) => setTyped(event.target.value)} />
              </div>
              <Button
                label={text("lucenesuite.client.relevance.search.run")}
                type={ButtonType.Submit}
                color={ButtonColor.Secondary}
                disabled={typed.trim() === "" || state.status === "loading" || state.status === "saving"}
              />
            </form>
            {state.status === "loading" && <Loading label={text("lucenesuite.client.relevance.loading")} />}
            {state.status === "error" && <NotificationBarAlert>{state.message}</NotificationBarAlert>}
            {results !== undefined && "error" in state && state.error && <NotificationBarAlert>{state.error}</NotificationBarAlert>}
            {draftError && <NotificationBarAlert onDismiss={() => setDraftError(undefined)}>{draftError}</NotificationBarAlert>}
            {state.status === "saved" && <NotificationBarInfo>{text("lucenesuite.client.relevance.saved")}</NotificationBarInfo>}
            {results !== undefined && results.length === 0 && (
              <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
                {text("lucenesuite.client.relevance.noresults")}
              </Callout>
            )}
            {results !== undefined && results.length > 0 && (
              <ol aria-label={text("lucenesuite.client.relevance.results")} style={{ listStyle: "none", margin: 0, padding: 0 }}>
                {results.map((result, position) => (
                  <ResultRow
                    key={result.itemGuid}
                    result={result}
                    position={position + 1}
                    disabled={!canManage || state.status === "saving" || drafting}
                    onGrade={(grade) => dispatch({ type: "grade", itemGuid: result.itemGuid, grade })}
                    onConfirm={() => dispatch({ type: "confirm", itemGuid: result.itemGuid })}
                  />
                ))}
              </ol>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};

/** One result: its rank, title and link, its 0 to 3 grade, and the Drafted tag with Confirm while the grade is a draft. */
const ResultRow = ({
  result,
  position,
  disabled,
  onGrade,
  onConfirm,
}: {
  readonly result: GradedResult;
  readonly position: number;
  readonly disabled: boolean;
  readonly onGrade: (grade: number | null) => void;
  readonly onConfirm: () => void;
}) => {
  return (
    <li style={{ padding: `${Spacing.M} 0`, borderBottom: `${Spacing.Micro} solid var(--color-border-default)` }}>
      <Stack spacing={Spacing.S}>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "baseline", gap: Spacing.S }}>
          <span style={{ color: "var(--color-text-low-emphasis)", fontVariantNumeric: "tabular-nums" }}>{position}.</span>
          <span style={{ fontWeight: 700, overflowWrap: "anywhere" }}>{result.title}</span>
          {result.url && <span style={{ color: "var(--color-text-low-emphasis)", overflowWrap: "anywhere" }}>{result.url}</span>}
          {result.grade !== null && result.isDraft && <Tag label={text("lucenesuite.client.relevance.drafted")} />}
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
          <RadioGroup
            name={`grade-${result.itemGuid}`}
            ariaLabel={text("lucenesuite.client.relevance.grade.label", { title: result.title })}
            inline
            disabled={disabled}
            value={result.grade === null ? "" : String(result.grade)}
            onChange={(value) => onGrade(Number(value))}
          >
            {GRADES.map((grade) => (
              <RadioButton key={grade} value={String(grade)}>
                {gradeLabel(grade)}
              </RadioButton>
            ))}
          </RadioGroup>
          {result.grade !== null && result.isDraft && !disabled && (
            <Button label={text("lucenesuite.client.relevance.confirm")} size={ButtonSize.S} color={ButtonColor.Tertiary} onClick={onConfirm} />
          )}
          {result.grade !== null && !disabled && (
            <Button
              label={text("lucenesuite.client.relevance.clear")}
              size={ButtonSize.S}
              color={ButtonColor.Tertiary}
              onClick={() => onGrade(null)}
            />
          )}
        </div>
      </Stack>
    </li>
  );
};
