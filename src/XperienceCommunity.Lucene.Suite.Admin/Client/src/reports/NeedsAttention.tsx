import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Colors,
  Link,
  NotificationBarAlert,
  NotificationBarInfo,
  Pagination,
  OptionalTooltip,
  Spacing,
  Stack,
  Table,
  Tag,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { formatCount, text } from "../text.ts";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { BORDER } from "./dashboard.tsx";
import { evidence, findingBar, fixLinks, kindInfo, summary, type InsightKind, type InsightRow, type InsightsResult } from "./insights.ts";
import { DataBar, LoadFailed, Loading, Stale } from "./patterns.tsx";
import { RowActions, cell, column, type QueriesResult, type QueryRow, type RowActionsProps } from "./QueryTable.tsx";
import { componentCell } from "../query-tester/ResultParts.tsx";
import { DASH, formatRate, type ReportScope } from "./report.ts";

/** The row-action settings shared by the findings table and the fallback list. */
export type ActionProps = Omit<RowActionsProps, "row" | "actions">;

export interface NeedsAttentionProps extends ActionProps {
  /** The range and source every command of this component is scoped to. */
  readonly range: ReportScope;
  readonly bucketBounds: readonly number[];
}

/** Findings per page, and the most no-result queries the fallback lists. */
const SHOWN = 10;
const LOW = "var(--color-text-low-emphasis)";

/** The tag color of each finding kind; the kind's name is always the tag's text, so the color never carries meaning alone. */
const KIND_COLOR: Record<InsightKind, Colors> = {
  ContentGap: Colors.BackgroundTagRose,
  RelevanceMiss: Colors.BackgroundTagYellow,
  BuriedAnswer: Colors.BackgroundTagSkyBlue,
  SlowQuery: Colors.BackgroundTagWarmGrey,
  Regression: Colors.BackgroundTagKenticoOrange,
};

const findingColumns = () => [
  column("query", text("lucenesuite.client.queries.column.query"), 18, 8),
  column("issue", text("lucenesuite.client.insights.column.issue"), 14, 12),
  column("affected", text("lucenesuite.client.insights.column.affected"), 12, 9, text("lucenesuite.client.insights.column.affected.tooltip")),
  column("details", text("lucenesuite.client.insights.column.details"), 32, 18),
  column("applies", text("lucenesuite.client.insights.column.applies"), 18, 8),
  column("actions", text("lucenesuite.client.common.actions"), 12, 9),
];

/** One table line that ends in an ellipsis when it does not fit; the whole text then shows as a tooltip. */
const ONE_LINE = { display: "block", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" } as const;

/** What the finding saw, on one line. */
const Details = ({ row, bounds }: { row: InsightRow; bounds: readonly number[] }) => {
  const { uiLocale: locale } = useGlobalization();
  const line = evidence(row, bounds, locale);
  return (
    <OptionalTooltip text={line}>
      <span style={ONE_LINE}>{line}</span>
    </OptionalTooltip>
  );
};

/** The rules and synonyms that already apply to the query, each linked to its editor, or a dash when none do. */
const Applies = ({ row }: { row: InsightRow }) => {
  const links = fixLinks(row);
  return links.length === 0 ? (
    <span style={{ color: LOW }}>{DASH}</span>
  ) : (
    <span style={{ ...ONE_LINE, display: "flex", gap: Spacing.S }}>
      {links.map((link) => (
        <Link key={link.key} href={adminHref(link.editUrl, window.location.pathname)} text={link.label} />
      ))}
    </span>
  );
};

/**
 * Findings as a table, one line per finding: the query, its kind as a tag, the share of its searches the finding is about, what was
 * seen, the rules and synonyms that already apply, and the kind's actions.
 */
export const FindingList = ({ rows, label, bounds, actions }: { rows: readonly InsightRow[]; label: string; bounds: readonly number[]; actions: ActionProps }) => {
  const { uiLocale: locale } = useGlobalization();
  // The parent passes a new actions object on every render; read through a ref so the cells keep their identity (and focus).
  const latestActions = useRef(actions);
  latestActions.current = actions;
  // The npm ComponentCell renders `component` as a component type: each is built from the row's data only, inside the memo.
  const tableRows = useMemo(
    (): TableRow[] =>
      rows.map((row, i) => {
        const info = kindInfo(row.kind);
        const bar = findingBar(row, locale);
        return {
          identifier: i,
          disabled: false,
          cells: [
            cell(row.queryText, "query"),
            componentCell("issue", () => <Tag label={info.label} tooltipText={info.explanation} background={{ color: KIND_COLOR[row.kind] }} />),
            componentCell("affected", () => <DataBar value={bar.label} ratio={bar.ratio} tone={bar.tone} />),
            componentCell("details", () => <Details row={row} bounds={bounds} />),
            componentCell("applies", () => <Applies row={row} />),
            componentCell("actions", () => (
              <RowActions row={{ queryText: row.queryText, isBrowse: false, hasPlaceholder: row.hasPlaceholder }} actions={info.actions} {...latestActions.current} />
            )),
          ],
        };
      }),
    [rows, locale, bounds],
  );
  return (
    <section aria-label={label}>
      <Table columns={findingColumns()} rows={tableRows} />
    </section>
  );
};

const InsightSummary = ({ result }: { result: InsightsResult }) => {
  const { uiLocale: locale } = useGlobalization();
  return (
    <Stack spacing={Spacing.S}>
      <span style={{ color: LOW }}>{summary(result, locale)}</span>
      {result.annotationsFailed && <NotificationBarInfo>{text("lucenesuite.client.insights.annotationsfailed")}</NotificationBarInfo>}
    </Stack>
  );
};

/** Fallback when nothing passes the insight thresholds: the surfaced queries with the most no-result searches, as before insights. */
const NoResultQueries = ({ range, actions }: { range: ReportScope; actions: ActionProps }) => {
  const { executeCommand } = usePageCommandProvider();
  const { uiLocale: locale } = useGlobalization();
  const [request] = useState(latestRequest);
  const [rows, setRows] = useState<QueryRow[]>();
  const [failed, setFailed] = useState(false);
  const [inProgress, setInProgress] = useState(false);

  const load = useCallback(async () => {
    setInProgress(true);
    const { latest, value } = await request((abort) =>
      executeCommand<QueriesResult, ReportScope & { sort: string; page: number }>("Queries", { ...range, sort: "NoResults", page: 1 }, undefined, abort),
    );
    if (!latest) {
      return;
    }
    setInProgress(false);
    setFailed(value === undefined || Boolean(value.error));
    if (value !== undefined && !value.error) {
      setRows(value.rows.filter((row) => !row.isBrowse && (row.noResultRate ?? 0) > 0).slice(0, SHOWN));
    }
  }, [executeCommand, request, range]);

  useEffect(() => {
    void load();
  }, [load]);

  if (failed) {
    return <LoadFailed subject="noResultQueries" stale={false} inProgress={inProgress} onRetry={() => void load()} />;
  }
  if (rows === undefined) {
    return <Loading label={text("lucenesuite.client.insights.noresults.loading")} announce={false} />;
  }
  if (rows.length === 0) {
    return <p style={{ margin: 0, color: LOW }}>{text("lucenesuite.client.insights.nothing")}</p>;
  }
  return (
    <Stack spacing={Spacing.S}>
      <p style={{ margin: 0, color: LOW }}>{text("lucenesuite.client.insights.noresults.intro")}</p>
      <ol aria-label={text("lucenesuite.client.insights.noresults")} style={{ listStyle: "none", margin: 0, padding: 0 }}>
        {rows.map((row, i) => {
          const query = row.queryText ?? "";
          return (
            <li key={query} style={{ borderTop: i === 0 ? undefined : BORDER, padding: `${Spacing.S} 0` }}>
              <Stack spacing={Spacing.XS}>
                <span style={{ fontWeight: 600, color: "var(--color-text-default-on-light)", overflowWrap: "anywhere" }}>{query}</span>
                <span style={{ fontSize: "smaller", color: LOW }}>
                  {text("lucenesuite.client.insights.noresults.row", { count: row.searches, searches: formatCount(row.searches, locale), rate: formatRate(row.noResultRate, locale) })}
                </span>
                <RowActions
                  row={row}
                  canManageRules={actions.canManageRules}
                  canManageSynonyms={actions.canManageSynonyms}
                  queryTesterPath={actions.queryTesterPath}
                  ruleCreatePath={actions.ruleCreatePath}
                  synonymCreatePath={actions.synonymCreatePath}
                  language={actions.language}
                />
              </Stack>
            </li>
          );
        })}
      </ol>
    </Stack>
  );
};

/** The insight findings as a paged table, each one click from its fixes; falls back to the queries without results when there are none. */
export const NeedsAttention = (props: NeedsAttentionProps) => {
  const { range, bucketBounds, ...actions } = props;
  // The last loaded findings; a failed or rejected reload keeps them on screen.
  const [insights, setInsights] = useState<InsightsResult>();
  const [page, setPage] = useState(1);
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  // A failed request (no answer) offers Retry; a rejected one shows the server's text.
  const [failed, setFailed] = useState(false);
  const [rejection, setRejection] = useState<string>();
  const [inProgress, setInProgress] = useState(false);

  const load = useCallback(async () => {
    setInProgress(true);
    const { latest, value } = await request((abort) => executeCommand<InsightsResult, ReportScope>("Insights", range, undefined, abort));
    if (!latest) {
      return;
    }
    setInProgress(false);
    setFailed(value === undefined);
    setRejection(value?.error ?? undefined);
    // A failed or rejected request keeps the last findings.
    if (value !== undefined && !value.error) {
      setInsights(value);
      setPage(1);
    }
  }, [executeCommand, request, range]);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <Stale.Provider value={failed || rejection !== undefined}>
      <Stack spacing={Spacing.M}>
        {failed && <LoadFailed subject="findings" stale={insights !== undefined} inProgress={inProgress} onRetry={() => void load()} />}
        {rejection && <NotificationBarAlert>{rejection}</NotificationBarAlert>}
        {inProgress && <Loading label={text("lucenesuite.client.insights.loading")} announce={insights !== undefined} />}
        {insights === undefined ? null : insights.findings.length === 0 ? (
          <NoResultQueries range={range} actions={actions} />
        ) : (
          <>
            <InsightSummary result={insights} />
            <FindingList
              rows={insights.findings.slice((page - 1) * SHOWN, page * SHOWN)}
              label={text("lucenesuite.client.insights.top")}
              bounds={bucketBounds}
              actions={actions}
            />
            {insights.findings.length > SHOWN && (
              <Pagination selectedPage={page} totalPages={Math.ceil(insights.findings.length / SHOWN)} onPageChange={setPage} />
            )}
          </>
        )}
      </Stack>
    </Stale.Provider>
  );
};
