import { useEffect, useReducer, useRef, useState, type Dispatch, type MutableRefObject, type ReactElement } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  CellType,
  Dialog,
  MenuItem,
  NotificationBarAlert,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
  Table,
  TextWithLabel,
  type ComponentCell,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { formatCount, text } from "../text.ts";
import {
  REVIEW_KINDS,
  contentGapText,
  contentGaps,
  flagReasonLabel,
  reviewKindLabel,
  reviewReducer,
  synonymHandoff,
  synonymOf,
  triageActions,
  triageKindLabel,
  type AiReviewResult,
  type FlaggedSuggestion,
  type ReviewKind,
  type SynonymIdea,
} from "./aiReview.ts";
import { focusOnMount } from "./dashboard.tsx";
import type { ActionProps } from "./NeedsAttention.tsx";
import { Loading } from "./patterns.tsx";
import { RowActions, cell, column, openTarget } from "./QueryTable.tsx";
import type { ReportScope } from "./report.ts";

export interface AiReviewPanelProps {
  readonly isVisible: boolean;
  readonly onClose: () => void;
  /** The report's range, language and segment the review reads. */
  readonly scope: ReportScope;
  /** The range as the report shows it. */
  readonly rangeText: string;
  /** The chosen segment's name; null for all searches. */
  readonly segmentText: string | null;
  readonly actions: ActionProps;
  /** Blocks a suggestion; resolves to null when it is blocked (now or already), or the message to show. */
  readonly onBlock: (suggestion: string) => Promise<string | null>;
}

/**
 * The AI review side panel: picks what to review, runs it with the site's AI service and shows the result with the report's row actions.
 * A run is not stored; closing the panel cancels a running review.
 */
export const AiReviewPanel = (props: AiReviewPanelProps) => {
  const { isVisible, onClose } = props;
  const [kind, setKind] = useState<ReviewKind>("noResults");
  const [state, dispatch] = useReducer(reviewReducer, { status: "idle" });
  const running = useRef<AbortController | undefined>(undefined);

  const cancel = () => {
    running.current?.abort();
    running.current = undefined;
    dispatch({ type: "cancel" });
  };

  // Closing the panel cancels the review it started.
  useEffect(() => {
    if (!isVisible) {
      running.current?.abort();
      running.current = undefined;
      dispatch({ type: "cancel" });
    }
  }, [isVisible]);

  return (
    <SidePanel
      headline={text("lucenesuite.client.aireview.title")}
      size={SidePanelSize.Stackable}
      isVisible={isVisible}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onClose}
    >
      {isVisible && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.L}>
            <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
              {text("lucenesuite.client.aireview.privacy")}
            </Callout>
            <div style={{ maxWidth: "20rem" }}>
              <Select
                label={text("lucenesuite.client.aireview.kind")}
                value={kind}
                disabled={state.status === "running"}
                onChange={(value) => {
                  setKind(value as ReviewKind);
                  dispatch({ type: "kind" });
                }}
              >
                {REVIEW_KINDS.map((choice) => (
                  <MenuItem key={choice} primaryLabel={reviewKindLabel(choice)} value={choice} selected={choice === kind} />
                ))}
              </Select>
            </div>
            {/* Suggestions come from the suggestion window, not the report's range or segment. */}
            {kind !== "suggestions" && (
              <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.XL }}>
                <TextWithLabel label={text("lucenesuite.client.aireview.range")} value={props.rangeText} />
                <TextWithLabel label={text("lucenesuite.client.reports.segment")} value={props.segmentText ?? text("lucenesuite.client.reports.segment.all")} />
              </div>
            )}
            <Runner kind={kind} scope={props.scope} running={running} state={state} dispatch={dispatch} onCancel={cancel} />
            {state.status === "error" && <NotificationBarAlert>{state.message}</NotificationBarAlert>}
            {state.status === "results" && <Results kind={state.kind} result={state.result} actions={props.actions} onBlock={props.onBlock} />}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};

/** The Run button, or the spinner and Cancel while a review runs; sends the AiReview command with the report's scope. */
const Runner = ({
  kind,
  scope,
  running,
  state,
  dispatch,
  onCancel,
}: {
  readonly kind: ReviewKind;
  readonly scope: ReportScope;
  readonly running: MutableRefObject<AbortController | undefined>;
  readonly state: ReturnType<typeof reviewReducer>;
  readonly dispatch: Dispatch<Parameters<typeof reviewReducer>[1]>;
  readonly onCancel: () => void;
}) => {
  const { executeCommand } = usePageCommandProvider();
  const runButton = useRef<HTMLButtonElement>(null);
  const cancelButton = useRef<HTMLButtonElement>(null);
  const wasRunning = useRef(false);

  // Focus follows the swap: Cancel when the run starts, Run again when it ends.
  useEffect(() => {
    const isRunning = state.status === "running";
    if (isRunning !== wasRunning.current) {
      (isRunning ? cancelButton : runButton).current?.focus();
      wasRunning.current = isRunning;
    }
  }, [state.status]);

  const run = async () => {
    running.current?.abort();
    const mine = new AbortController();
    running.current = mine;
    dispatch({ type: "run" });
    let result: AiReviewResult | undefined;
    try {
      result = await executeCommand<AiReviewResult, object>(
        "AiReview",
        { kind, from: scope.from, to: scope.to, language: scope.language, segment: scope.segment },
        undefined,
        mine,
      );
    } catch {
      result = undefined;
    }
    // A canceled or replaced run's answer is dropped.
    if (running.current === mine) {
      running.current = undefined;
      dispatch({ type: "answer", kind, result });
    }
  };

  return state.status === "running" ? (
    <div style={{ display: "flex", alignItems: "center", gap: Spacing.M }}>
      <Loading label={text("lucenesuite.client.aireview.running")} />
      {/* Loading announces the same text; this copy is for sighted users only. */}
      <span aria-hidden="true" style={{ color: "var(--color-text-low-emphasis)" }}>
        {text("lucenesuite.client.aireview.running")}
      </span>
      <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} buttonRef={cancelButton} onClick={onCancel} />
    </div>
  ) : (
    <div>
      <Button label={text("lucenesuite.client.aireview.run")} color={ButtonColor.Primary} buttonRef={runButton} onClick={() => void run()} />
    </div>
  );
};

/** A run's table for its kind; an empty run says so. */
const Results = ({
  kind,
  result,
  actions,
  onBlock,
}: {
  readonly kind: ReviewKind;
  readonly result: AiReviewResult;
  readonly actions: ActionProps;
  readonly onBlock: (suggestion: string) => Promise<string | null>;
}) => {
  const count = kind === "noResults" ? result.noResults.length : kind === "synonyms" ? result.synonyms.length : result.suggestions.length;
  if (count === 0) {
    return <p style={{ margin: 0, color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.aireview.nothing")}</p>;
  }
  return (
    // The tables scroll inside the panel rather than widening it.
    <div style={{ overflowX: "auto" }}>
      {kind === "noResults" ? (
        <Triage result={result} actions={actions} />
      ) : kind === "synonyms" ? (
        <Synonyms ideas={result.synonyms} actions={actions} />
      ) : (
        <Suggestions flagged={result.suggestions} actions={actions} onBlock={onBlock} />
      )}
    </div>
  );
};

/** A component cell of the actions column. */
const actionCell = (render: () => ReactElement): ComponentCell => ({ type: CellType.Component, columnName: "actions", component: render });

/** The no-result searches with what they lack and their fixes, then the content gaps with Copy. */
const Triage = ({ result, actions }: { readonly result: AiReviewResult; readonly actions: ActionProps }) => {
  const { uiLocale: locale } = useGlobalization();
  const [copied, setCopied] = useState<"done" | "failed">();
  const gaps = contentGaps(result.noResults);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(contentGapText(result.noResults));
      setCopied("done");
    } catch {
      setCopied("failed");
    }
  };
  return (
    <Stack spacing={Spacing.L}>
      <Table
        columns={[
          column("query", text("lucenesuite.client.queries.column.query"), 24),
          column("searches", text("lucenesuite.client.reports.metric.searches"), 10, 6),
          column("kind", text("lucenesuite.client.aireview.column.kind"), 14, 8),
          column("suggestion", text("lucenesuite.client.aireview.column.suggestion"), 20),
          column("actions", text("lucenesuite.client.common.actions"), 12, 9),
        ]}
        rows={result.noResults.map(
          (row, i): TableRow => ({
            identifier: i,
            disabled: false,
            cells: [
              cell(row.queryText, "query"),
              cell(formatCount(row.searches, locale), "searches"),
              cell(triageKindLabel(row.kind), "kind"),
              cell(row.suggestion ?? "", "suggestion"),
              actionCell(() => (
                <RowActions row={{ queryText: row.queryText, isBrowse: false, hasPlaceholder: row.hasPlaceholder }} actions={triageActions(row.kind)} synonymOf={synonymOf(row)} {...actions} onBlock={undefined} />
              )),
            ],
          }),
        )}
      />
      {gaps.length > 0 && (
        <Stack spacing={Spacing.S}>
          <div role="heading" aria-level={3} style={{ fontWeight: 600 }}>
            {text("lucenesuite.client.aireview.gaps")}
          </div>
          <ul style={{ margin: 0, paddingLeft: Spacing.L }}>
            {gaps.map((gap) => (
              <li key={gap.queryText}>{gap.suggestion ? text("lucenesuite.client.aireview.gaps.row", { query: gap.queryText, topic: gap.suggestion }) : gap.queryText}</li>
            ))}
          </ul>
          <div style={{ display: "flex", alignItems: "center", gap: Spacing.M }}>
            <Button label={text("lucenesuite.client.aireview.gaps.copy")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={() => void copy()} />
            <span role="status" style={{ color: "var(--color-text-low-emphasis)" }}>
              {copied === "done" ? text("lucenesuite.client.aireview.gaps.copied") : copied === "failed" ? text("lucenesuite.client.aireview.gaps.copyfailed") : ""}
            </span>
          </div>
        </Stack>
      )}
    </Stack>
  );
};

/** The synonym ideas with the searches they would fix and Add synonym. */
const Synonyms = ({ ideas, actions }: { readonly ideas: readonly SynonymIdea[]; readonly actions: ActionProps }) => {
  const { uiLocale: locale } = useGlobalization();
  return (
    <Table
      columns={[
        column("terms", text("lucenesuite.client.aireview.column.terms"), 24),
        column("kind", text("lucenesuite.client.aireview.column.kind"), 14, 8),
        column("fixes", text("lucenesuite.client.aireview.column.fixes"), 24),
        column("actions", text("lucenesuite.client.common.actions"), 8, 6),
      ]}
      rows={ideas.map((idea, i): TableRow => {
        const handoff = synonymHandoff(idea);
        const terms = idea.terms.join(", ");
        return {
          identifier: i,
          disabled: false,
          cells: [
            cell(idea.input ? text("lucenesuite.client.aireview.oneway.terms", { input: idea.input, terms }) : terms, "terms"),
            cell(idea.kind === "oneWay" ? text("lucenesuite.client.aireview.oneway") : text("lucenesuite.client.aireview.twoway"), "kind"),
            cell(text("lucenesuite.client.aireview.fixes.row", { count: idea.searches, searches: formatCount(idea.searches, locale), queries: idea.fixes.join(", ") }), "fixes"),
            actionCell(() => (
              <Button
                icon="xp-arrows-h"
                size={ButtonSize.S}
                color={ButtonColor.Quinary}
                borderless
                aria-label={text("lucenesuite.client.aireview.addsynonym.name", { terms })}
                title={actions.canManageSynonyms ? text("lucenesuite.client.queries.action.synonym") : text("lucenesuite.client.common.requires.managesynonyms")}
                disabled={!actions.canManageSynonyms}
                onClick={() => openTarget("synonymCreate", actions.synonymCreatePath, handoff.query, handoff.terms)}
              />
            )),
          ],
        };
      })}
    />
  );
};

/** The suggestions to block, each blocked after a confirmation. */
const Suggestions = ({
  flagged,
  actions,
  onBlock,
}: {
  readonly flagged: readonly FlaggedSuggestion[];
  readonly actions: ActionProps;
  readonly onBlock: (suggestion: string) => Promise<string | null>;
}) => {
  const [confirming, setConfirming] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [blocked, setBlocked] = useState<ReadonlySet<string>>(new Set());
  const close = () => {
    setConfirming(undefined);
    setError(undefined);
  };
  // A failed block keeps the dialog open with its message; a done one closes it and marks the row.
  const confirm = async () => {
    if (confirming === undefined || busy) {
      return;
    }
    setBusy(true);
    setError(undefined);
    const failure = await onBlock(confirming);
    setBusy(false);
    if (failure !== null) {
      setError(failure);
      return;
    }
    setBlocked((current) => new Set([...current, confirming]));
    close();
  };
  return (
    <>
      <Table
        columns={[
          column("suggestion", text("lucenesuite.client.aireview.column.suggestion"), 28),
          column("reason", text("lucenesuite.client.aireview.column.reason"), 16, 8),
          column("actions", text("lucenesuite.client.common.actions"), 10, 6),
        ]}
        rows={flagged.map(
          (row, i): TableRow => ({
            identifier: i,
            disabled: false,
            cells: [
              cell(row.suggestion, "suggestion"),
              // The Block button stays after a block so the dialog can return focus to it; the reason cell marks the row.
              cell(blocked.has(row.suggestion) ? text("lucenesuite.client.aireview.blocked", { reason: flagReasonLabel(row.reason) }) : flagReasonLabel(row.reason), "reason"),
              actionCell(() => (
                <RowActions
                  row={{ queryText: row.suggestion, isBrowse: false, hasPlaceholder: false }}
                  actions={["block"]}
                  {...actions}
                  onBlock={(suggestion) => setConfirming(suggestion)}
                />
              )),
            ],
          }),
        )}
      />
      <Dialog
        isOpen={confirming !== undefined}
        headline={text("lucenesuite.client.aireview.block.headline")}
        headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
        isDismissable={!busy}
        shouldReturnFocusAfterClose
        onClose={close}
        actionInProgress={busy}
        notificationBar={error ? <NotificationBarAlert>{error}</NotificationBarAlert> : undefined}
        cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: close, disabled: busy }}
        confirmAction={{ label: text("lucenesuite.client.queries.action.block"), inProgress: busy, onClick: () => void confirm() }}
      >
        <span>{text("lucenesuite.client.aireview.block.text", { suggestion: confirming ?? "" })}</span>
      </Dialog>
    </>
  );
};
