import { useCallback, useEffect, useRef, useState, type RefObject } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  CellType,
  ColumnContentType,
  DropDownActionMenu,
  DropDownPlacement,
  Headline,
  HeadlineSize,
  MenuItem,
  NotificationBarAlert,
  NotificationBarInfo,
  Select,
  Spacing,
  Stack,
  Table,
  type ComponentCell,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { ConfirmDialog } from "../ConfirmDialog.tsx";
import { pageStyle } from "../layout.ts";
import { returnFocus } from "../query-tester/focus.ts";
import { latestRequest } from "../query-tester/state.ts";
import { Loading } from "../reports/patterns.tsx";
import { cell, column } from "../reports/QueryTable.tsx";
import { formatCount, text } from "../text.ts";
import { AddTopSearchesDialog } from "./AddTopSearchesDialog.tsx";
import { GradingPanel } from "./GradingPanel.tsx";
import { baselineText, formatNdcg, type ChangeResult, type MeasureResult, type RelevanceRow, type RelevanceTemplateProps } from "./relevance.ts";

/** The Select value of "every language", which no language code name can be. */
const ALL = "*";

/**
 * The Relevance page of one index: the searches graded for it, their NDCG@10 under a chosen ranking method and the mean, with
 * grading in a side panel. Viewers see the scores; Manage relevance grades is needed to change grades.
 */
export const RelevanceTemplate = ({ canManage, canDraft, languages, rankingMethods, indexRankingMethod }: RelevanceTemplateProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [language, setLanguage] = useState<string | null>(null);
  const [method, setMethod] = useState(indexRankingMethod);
  const [result, setResult] = useState<MeasureResult>();
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string>();
  const [reload, setReload] = useState(0);
  const [panel, setPanel] = useState<{ readonly query: string }>();
  const [topOpen, setTopOpen] = useState(false);
  const [deleting, setDeleting] = useState<string>();
  const [deleteBusy, setDeleteBusy] = useState(false);
  const [deleteError, setDeleteError] = useState<string>();
  const [notice, setNotice] = useState<string>();
  // The control that opened the panel, which gets focus back when the panel closes.
  const opener = useRef<HTMLElement | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    const { latest, value } = await request((abort) => executeCommand<MeasureResult, object>("Measure", { language, method }, undefined, abort));
    if (!latest) {
      return;
    }
    setLoading(false);
    if (value === undefined || value.error) {
      setLoadError(value?.error ?? text("lucenesuite.client.relevance.loadfailed"));
      return;
    }
    setLoadError(undefined);
    setResult(value);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [language, method]);

  useEffect(() => {
    void load();
  }, [load, reload]);

  const openPanel = (query: string, from: HTMLElement | null) => {
    opener.current = from;
    setNotice(undefined);
    setPanel({ query });
  };
  const closePanel = () => {
    setPanel(undefined);
    returnFocus(() => (opener.current?.isConnected ? opener.current : null));
  };

  const confirmDelete = async () => {
    if (deleting === undefined) {
      return;
    }
    setDeleteBusy(true);
    let change: ChangeResult | undefined;
    try {
      change = await executeCommand<ChangeResult, object>("DeleteQuery", { query: deleting, language });
    } catch {
      change = undefined;
    }
    setDeleteBusy(false);
    if (change === undefined || change.error) {
      setDeleteError(change?.error ?? text("lucenesuite.client.relevance.savefailed"));
      return;
    }
    setNotice(text("lucenesuite.client.relevance.deleted", { query: deleting }));
    setDeleting(undefined);
    setReload((n) => n + 1);
  };

  const gradeButton = (color: ButtonColor) => (
    <Button label={text("lucenesuite.client.relevance.grade")} icon="xp-plus" color={color} onClick={(event) => openPanel("", event.currentTarget as HTMLElement)} />
  );
  const rows = result?.rows ?? [];
  const languageValue = language ?? ALL;

  return (
    <div style={pageStyle}>
      <Stack spacing={Spacing.XL}>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", justifyContent: "space-between", gap: Spacing.L }}>
          <div role="heading" aria-level={1}>
            <Headline size={HeadlineSize.M}>{text("lucenesuite.client.relevance.heading")}</Headline>
          </div>
          {/* With no searches listed, the empty state holds the primary action. */}
          {canManage && (
            <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.M }}>
              <Button label={text("lucenesuite.client.relevance.top")} color={ButtonColor.Secondary} onClick={() => setTopOpen(true)} />
              {rows.length > 0 && gradeButton(ButtonColor.Primary)}
            </div>
          )}
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-end", gap: Spacing.L }}>
          <div style={{ width: "16rem" }}>
            <Select label={text("lucenesuite.client.relevance.method")} value={method} onChange={(value) => setMethod(value ?? "")}>
              {rankingMethods.map((choice) => (
                <MenuItem key={choice.identifier} primaryLabel={choice.name} secondaryLabel={choice.description ?? undefined} value={choice.identifier} selected={choice.identifier === method} />
              ))}
            </Select>
          </div>
          {languages.length > 0 && (
            <div style={{ width: "16rem" }}>
              <Select label={text("lucenesuite.client.common.language")} value={languageValue} onChange={(value) => setLanguage(value === ALL || !value ? null : value)}>
                <MenuItem primaryLabel={text("lucenesuite.client.common.language.all")} value={ALL} selected={language === null} />
                {languages.map((choice) => (
                  <MenuItem key={choice.name} primaryLabel={choice.displayName} value={choice.name} selected={choice.name === language} />
                ))}
              </Select>
            </div>
          )}
        </div>
        {loadError && (
          <NotificationBarAlert
            actions={<Button label={text("lucenesuite.client.common.retry")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={() => setReload((n) => n + 1)} />}
          >
            {loadError}
          </NotificationBarAlert>
        )}
        {notice && <NotificationBarInfo onDismiss={() => setNotice(undefined)}>{notice}</NotificationBarInfo>}
        {result === undefined ? (
          loading && <Loading label={text("lucenesuite.client.relevance.loading.page")} />
        ) : rows.length === 0 ? (
          <Callout
            type={CalloutType.QuickTip}
            placement={CalloutPlacementType.OnDesk}
            headline={text("lucenesuite.client.relevance.empty")}
            actionButton={canManage ? gradeButton(ButtonColor.Primary) : undefined}
          >
            {canManage ? text("lucenesuite.client.relevance.empty.manage") : text("lucenesuite.client.relevance.empty.view")}
          </Callout>
        ) : (
          <Stack spacing={Spacing.M}>
            {/* The baseline names the method it was measured with, so a switch is visible once its answer arrives. It sets the body text
                color: the color it would inherit on this page is the admin's alert red. */}
            <div aria-live="polite" style={{ color: "var(--color-text-default-on-light)", fontVariantNumeric: "tabular-nums", opacity: loading ? 0.6 : 1 }}>
              {baselineText(result, rankingMethods, locale)}
            </div>
            <Table
              columns={[
                column("query", text("lucenesuite.client.relevance.column.search"), 32),
                column("graded", text("lucenesuite.client.relevance.column.graded"), 14),
                column("ndcg", text("lucenesuite.client.relevance.column.ndcg"), 12),
                column("last", text("lucenesuite.client.relevance.column.last"), 16),
                { ...column("actions", text("lucenesuite.client.relevance.column.actions"), 8, 6), contentType: ColumnContentType.Component },
              ]}
              rows={rows.map(
                (row): TableRow => ({
                  identifier: row.query,
                  disabled: false,
                  cells: [
                    cell(row.query, "query"),
                    cell(gradedText(row, locale), "graded"),
                    cell(formatNdcg(row.ndcg, locale), "ndcg"),
                    cell(row.lastGraded === null ? "—" : new Date(row.lastGraded).toLocaleDateString(locale), "last"),
                    {
                      type: CellType.Component,
                      columnName: "actions",
                      component: () => (
                        <RowMenu
                          query={row.query}
                          canManage={canManage}
                          onGrade={(trigger) => openPanel(row.query, trigger)}
                          onDelete={() => {
                            setDeleteError(undefined);
                            setDeleting(row.query);
                          }}
                        />
                      ),
                    } as ComponentCell,
                  ],
                }),
              )}
            />
          </Stack>
        )}
      </Stack>
      <GradingPanel
        isVisible={panel !== undefined}
        query={panel?.query ?? ""}
        language={language}
        canManage={canManage}
        canDraft={canDraft}
        onClose={closePanel}
        onSaved={() => setReload((n) => n + 1)}
      />
      <AddTopSearchesDialog
        isOpen={topOpen}
        language={language}
        onClose={() => setTopOpen(false)}
        onAdded={(count) => {
          setTopOpen(false);
          setNotice(text("lucenesuite.client.relevance.top.added", { count }));
          setReload((n) => n + 1);
        }}
      />
      <ConfirmDialog
        isOpen={deleting !== undefined}
        headline={text("lucenesuite.client.relevance.delete.title")}
        confirmLabel={text("lucenesuite.client.relevance.delete")}
        destructive
        busy={deleteBusy}
        error={deleteError}
        // The row goes away with its grades.
        returnFocus={false}
        onConfirm={() => void confirmDelete()}
        onClose={() => setDeleting(undefined)}
      >
        {text("lucenesuite.client.relevance.delete.text", { query: deleting ?? "" })}
      </ConfirmDialog>
    </div>
  );
};

/** A row's graded results, with its unconfirmed drafts when it has some. */
const gradedText = (row: RelevanceRow, locale: string | undefined) =>
  row.drafts > 0
    ? text("lucenesuite.client.relevance.graded.drafts", { graded: formatCount(row.gradedResults, locale), count: row.drafts, drafts: formatCount(row.drafts, locale) })
    : formatCount(row.gradedResults, locale);

/** The row-action menu of a listed search, labeled with the search: Grade, and Delete grades for managers. */
const RowMenu = ({
  query,
  canManage,
  onGrade,
  onDelete,
}: {
  readonly query: string;
  readonly canManage: boolean;
  /** Opens the panel; focus returns to the menu's trigger. */
  readonly onGrade: (trigger: HTMLElement | null) => void;
  readonly onDelete: () => void;
}) => {
  const [open, setOpen] = useState(false);
  // The menu's trigger, captured when it renders.
  const trigger = useRef<RefObject<HTMLElement>>();
  return (
    <DropDownActionMenu
      open={open}
      onToggle={setOpen}
      placement={DropDownPlacement.BottomEnd}
      renderTrigger={(ref, onTriggerClick) => (
        <Button
          icon="xp-dots-vertical"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={text("lucenesuite.client.relevance.actions", { query })}
          title={text("lucenesuite.client.relevance.actions", { query })}
          buttonRef={(trigger.current = ref) as RefObject<HTMLButtonElement>}
          onClick={onTriggerClick}
        />
      )}
    >
      <MenuItem
        primaryLabel={canManage ? text("lucenesuite.client.relevance.grade.row") : text("lucenesuite.client.relevance.view.row")}
        onClick={() => {
          setOpen(false);
          onGrade(trigger.current?.current ?? null);
        }}
      />
      {canManage && (
        <MenuItem
          primaryLabel={text("lucenesuite.client.relevance.delete")}
          destructive
          onClick={() => {
            setOpen(false);
            onDelete();
          }}
        />
      )}
    </DropDownActionMenu>
  );
};
