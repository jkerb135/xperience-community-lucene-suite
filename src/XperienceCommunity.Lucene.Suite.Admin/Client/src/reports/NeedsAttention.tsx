import { useCallback, useEffect, useId, useState, type RefObject } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Headline,
  HeadlineSize,
  Link,
  NotificationBarAlert,
  NotificationBarInfo,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { formatCount, text } from "../text.ts";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { BORDER, Eyebrow } from "./dashboard.tsx";
import { evidence, findingBar, fixLinks, groupByKind, kindInfo, summary, topFindings, type InsightRow, type InsightsResult } from "./insights.ts";
import { DataBar, LoadFailed, Loading, Stale } from "./patterns.tsx";
import { RowActions, type QueriesResult, type QueryRow, type RowActionsProps } from "./QueryTable.tsx";
import { formatRate, type ReportScope } from "./report.ts";

/** The row-action settings shared by the card, the panel and the fallback list. */
export type ActionProps = Omit<RowActionsProps, "row" | "actions">;

export interface NeedsAttentionProps extends ActionProps {
  /** The range and source every command of this component is scoped to. */
  readonly range: ReportScope;
  readonly bucketBounds: readonly number[];
  /** The last loaded findings; owned by the template so the all-insights panel shows the same data. */
  readonly insights: InsightsResult | undefined;
  readonly onInsights: (result: InsightsResult) => void;
  readonly onShowAll: () => void;
  readonly showAllButton: RefObject<HTMLButtonElement>;
}

const SHOWN = 5;
const LOW = "var(--color-text-low-emphasis)";

/** Finding items with their kind, evidence, existing fixes and the kind's actions; ids are unique per list instance. */
export const FindingList = ({ rows, label, bounds, actions }: { rows: readonly InsightRow[]; label: string; bounds: readonly number[]; actions: ActionProps }) => {
  const id = useId();
  const { uiLocale: locale } = useGlobalization();
  return (
    <ol aria-label={label} style={{ listStyle: "none", margin: 0, padding: 0 }}>
      {rows.map((row, i) => {
        const info = kindInfo(row.kind);
        const links = fixLinks(row);
        const bar = findingBar(row, locale);
        const queryId = `${id}-${i}`;
        return (
          <li key={`${row.kind}-${row.queryText}`} aria-labelledby={queryId} style={{ borderTop: i === 0 ? undefined : BORDER, padding: `${Spacing.S} 0` }}>
            <Stack spacing={Spacing.XS}>
              <Eyebrow>{info.label}</Eyebrow>
              <div style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between", gap: Spacing.S }}>
                <span id={queryId} style={{ minWidth: 0, fontWeight: 600, color: "var(--color-text-default-on-light)", overflowWrap: "anywhere" }}>
                  {row.queryText}
                </span>
                <span style={{ flexShrink: 0, fontSize: "smaller", color: LOW, fontVariantNumeric: "tabular-nums" }}>
                  {text("lucenesuite.client.insights.searches", { count: row.searches, searches: formatCount(row.searches, locale) })}
                </span>
              </div>
              <DataBar value={bar.label} ratio={bar.ratio} tone={bar.tone} width={160} />
              <span style={{ fontSize: "smaller", color: LOW }}>{evidence(row, bounds, locale)}</span>
              {links.length > 0 && (
                <div style={{ display: "flex", flexWrap: "wrap", alignItems: "baseline", columnGap: Spacing.S, fontSize: "smaller", color: LOW }}>
                  <span>{text("lucenesuite.client.insights.applies")}</span>
                  {links.map((link) => (
                    <Link key={link.key} href={adminHref(link.editUrl, window.location.pathname)} text={link.label} />
                  ))}
                </div>
              )}
              <RowActions row={{ queryText: row.queryText, isBrowse: false, hasPlaceholder: row.hasPlaceholder }} actions={info.actions} {...actions} />
            </Stack>
          </li>
        );
      })}
    </ol>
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

/** Every returned finding, grouped by kind (content of the all-insights side panel). */
export const AllInsights = ({ result, bounds, actions }: { result: InsightsResult; bounds: readonly number[]; actions: ActionProps }) => {
  const { uiLocale: locale } = useGlobalization();
  return (
    <Stack spacing={Spacing.XL}>
      <InsightSummary result={result} />
      {groupByKind(result.findings).map((group) => {
        const info = kindInfo(group.kind);
        return (
          <Stack key={group.kind} spacing={Spacing.S}>
            <div role="heading" aria-level={3}>
              <Headline size={HeadlineSize.S}>{text("lucenesuite.client.common.labelcount", { label: info.label, number: formatCount(group.rows.length, locale) })}</Headline>
            </div>
            <p style={{ margin: 0, color: LOW }}>{info.explanation}</p>
            <FindingList rows={group.rows} label={info.label} bounds={bounds} actions={actions} />
          </Stack>
        );
      })}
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

/** The top insight findings, each one click from its fixes; falls back to the queries without results when there are none. */
export const NeedsAttention = (props: NeedsAttentionProps) => {
  const { range, bucketBounds, insights, onInsights, onShowAll, showAllButton, ...actions } = props;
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
      onInsights(value);
    }
  }, [executeCommand, request, range, onInsights]);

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
            <FindingList rows={topFindings(insights.findings, SHOWN)} label={text("lucenesuite.client.insights.top")} bounds={bucketBounds} actions={actions} />
            {(insights.findings.length > SHOWN || insights.omitted > 0) && (
              <div>
                <Button
                  label={text("lucenesuite.client.insights.showall")}
                  icon="xp-list"
                  size={ButtonSize.S}
                  color={ButtonColor.Tertiary}
                  buttonRef={showAllButton}
                  onClick={onShowAll}
                />
              </div>
            )}
          </>
        )}
      </Stack>
    </Stale.Provider>
  );
};
