import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Trans } from "react-i18next";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  CellType,
  ColumnContentType,
  LabelWithTooltip,
  NameToggleButtons,
  NotificationBarAlert,
  Spacing,
  Stack,
  Table,
  type ComponentCell,
  type StringCell,
  type TableColumn,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { QUERY_PAGE_SIZES, give, type HandoffTarget } from "./handoff.ts";
import type { RowAction } from "./insights.ts";
import { visuallyHidden } from "./dashboard.tsx";
import { ReportTile } from "./ReportTile.tsx";
import { DataBar, LoadFailed, Loading, RangeFooter, Stale, TextLink } from "./patterns.tsx";
import {
  DASH,
  barRatio,
  blockSuggestionReason,
  didYouMeanShare,
  formatRate,
  metricById,
  percentileLabel,
  suggestedLabel,
  type ReportScope,
  type Percentile,
} from "./report.ts";
import { formatCount, text } from "../text.ts";

export const SORTS = [
  {
    id: "Searches",
    get label() {
      return text("lucenesuite.client.queries.view.searches");
    },
    get title() {
      return text("lucenesuite.client.queries.view.searches.title");
    },
  },
  {
    id: "NoResults",
    get label() {
      return text("lucenesuite.client.queries.view.noresults");
    },
    get title() {
      return text("lucenesuite.client.queries.view.noresults.title");
    },
  },
  {
    id: "LowestCtr",
    get label() {
      return text("lucenesuite.client.queries.view.lowestctr");
    },
    get title() {
      return text("lucenesuite.client.queries.view.lowestctr.title");
    },
  },
  {
    id: "Slowest",
    get label() {
      return text("lucenesuite.client.queries.view.slowest");
    },
    get title() {
      return text("lucenesuite.client.queries.view.slowest.title");
    },
  },
  {
    id: "DidYouMean",
    get label() {
      return text("lucenesuite.client.queries.view.didyoumean");
    },
    get title() {
      return text("lucenesuite.client.queries.view.didyoumean.title");
    },
  },
] as const;

/** The view of queries that showed a Did you mean suggestion. */
const DID_YOU_MEAN = "DidYouMean";

export interface QueryRow {
  readonly queryText: string | null;
  readonly isBrowse: boolean;
  readonly hasPlaceholder: boolean;
  readonly searches: number;
  readonly ctr: number | null;
  readonly noResultRate: number | null;
  readonly avgClickPosition: number | null;
  readonly latencyP95: Percentile | null;
  readonly didYouMeanShownSearches: number;
  readonly didYouMeanAcceptedSearches: number;
  readonly didYouMeanHelpedSearches: number;
  /** The suggestion shown most often in the period; Did you mean view only. */
  readonly suggestedText: string | null;
  /** The other suggestions shown in the period, most shown first; Did you mean view only. */
  readonly otherSuggestedTexts: readonly string[];
}

export interface QueriesResult {
  readonly error?: string | null;
  readonly rows: QueryRow[];
  readonly other: QueryRow | null;
  readonly totalCount: number;
  readonly pageSize: number;
}

export interface QueryTableProps {
  /** The range and source every command of this component is scoped to. */
  readonly range: ReportScope;
  readonly sort: string;
  readonly page: number;
  readonly pageSize: number;
  /** Called when the user picks a view on the toggle or chooses Show all queries (Top). */
  readonly onSortChange: (sort: string) => void;
  /** Caption of the key metric whose tile set the current view, or null when the view was picked here. */
  readonly viewFrom?: string | null;
  readonly onPageChange: (page: number) => void;
  /** Called with a new page size; the caller goes back to page 1. */
  readonly onPageSizeChange: (pageSize: number) => void;
  readonly bucketBounds: readonly number[];
  readonly canManageRules: boolean;
  readonly canManageSynonyms: boolean;
  readonly queryTesterPath: string;
  readonly ruleCreatePath: string;
  readonly synonymCreatePath: string;
  /** Admin-root-relative path of the index's Add suggestion page. */
  readonly suggestionCreatePath: string;
  /** Admin-root-relative path of the index's Index settings page, linked from the Did you mean view when it is off. */
  readonly indexSettingsPath: string;
  /** Whether Did you mean is off for the index. */
  readonly didYouMeanOff: boolean;
  readonly onBlock: (query: string) => void;
  /** The content language code name the report is filtered to, which Open in query tester searches in; absent for every language. */
  readonly language?: string;
}

/** A plain, unsortable text column of a report table; widths in rem. */
export const column = (name: string, caption: string, maxWidth = 16, minWidth = 8, tooltip?: string): TableColumn => ({
  name,
  caption,
  tooltip,
  visible: true,
  minWidth,
  maxWidth,
  contentType: ColumnContentType.Text,
  sortable: false,
  searchable: false,
});

/** A text cell of a report table. */
export const cell = (value: string, columnName: string): StringCell => ({ type: CellType.String, value, columnName });

// Data-bar columns: the bar track shrinks with the column, the number never does.
// No click-position column: it fits no 1280 px screen beside the others, and Fix these first reports it where it matters.
// Header tooltips reuse the key metric definitions, so a column and its tile never explain the same number differently.
const columns = () => [
  column("query", text("lucenesuite.client.queries.column.query"), 32),
  column("searches", text("lucenesuite.client.reports.metric.searches"), 20, 10, metricById("searches").definition),
  column("noResults", text("lucenesuite.client.queries.column.noresults"), 20, 11, metricById("noResultRate").definition),
  column("ctr", text("lucenesuite.client.queries.column.ctr"), 20, 9, text("lucenesuite.client.queries.column.ctr.tooltip", { definition: metricById("ctr").definition })),
  column("p95", "p95", 16, 8, text("lucenesuite.client.queries.column.p95.tooltip")),
  // Five icon buttons in one line, as in native listings.
  column("actions", text("lucenesuite.client.common.actions"), 19, 15),
];

// The Did you mean view's own columns; the other views keep theirs. The two text columns get the room; the counts stay narrow,
// so typed and suggested queries are not cut off on a 1280 px screen.
const didYouMeanColumns = () => [
  column("query", text("lucenesuite.client.queries.column.query"), 32, 12),
  column("suggested", text("lucenesuite.client.queries.column.suggested"), 32, 12),
  column("shown", text("lucenesuite.client.queries.column.shown"), 14, 8, text("lucenesuite.client.queries.column.shown.tooltip")),
  column("accepted", text("lucenesuite.client.queries.column.accepted"), 12, 10, text("lucenesuite.client.queries.column.accepted.tooltip")),
  column("helped", text("lucenesuite.client.queries.column.helped"), 12, 8, text("lucenesuite.client.queries.column.helped.tooltip")),
  column("actions", text("lucenesuite.client.common.actions"), 15, 11),
];

/** Why Create rule / Add synonym are unavailable for this row, or null. */
export const blockedReason = (row: ActionRow): string | null =>
  row.isBrowse
    ? text("lucenesuite.client.reports.block.browse")
    : row.hasPlaceholder
      ? text("lucenesuite.client.queries.placeholder")
      : null;

/**
 * Hands the query (and, for a list target, more entries; for the query tester, the language it was reported in) to the target page
 * (one-time sessionStorage handoff) and navigates there.
 */
export const openTarget = (target: HandoffTarget, path: string, query: string, terms: readonly string[] = [], language: string | null = null) => {
  give(target, path, query, undefined, undefined, terms, language);
  window.location.assign(adminHref(path, window.location.pathname));
};

/** What the row actions read of a row. */
export type ActionRow = Pick<QueryRow, "queryText" | "isBrowse" | "hasPlaceholder">;

export interface RowActionsProps {
  readonly row: ActionRow;
  readonly canManageRules: boolean;
  readonly canManageSynonyms: boolean;
  readonly queryTesterPath?: string;
  readonly ruleCreatePath: string;
  readonly synonymCreatePath: string;
  /** Admin-root-relative path of the index's Add suggestion page; shows the Add as suggestion button (query table only). */
  readonly suggestionCreatePath?: string;
  /** Shows the Block suggestion button (query table only). */
  readonly onBlock?: (query: string) => void;
  /** The text Block suggestion blocks instead of the row's query (the Did you mean view's suggested text). */
  readonly blockText?: string;
  /** A text Add synonym hands over with the query, as a second term (the Did you mean view's suggested text). */
  readonly synonymOf?: string;
  /** The actions to show, always in the table's order; all of them by default. Never derive it from request state. */
  readonly actions?: readonly RowAction[];
  /** The content language code name the report is filtered to; the query tester opens searching in it. Absent for every language. */
  readonly language?: string;
}

/**
 * Listing-style row actions: icon-only buttons in one line, each with a full accessible name.
 * A disabled button cannot take focus, so its reason is also given as hidden text.
 */
export const RowActions = ({
  row,
  canManageRules,
  canManageSynonyms,
  queryTesterPath,
  ruleCreatePath,
  synonymCreatePath,
  suggestionCreatePath,
  onBlock,
  blockText,
  synonymOf,
  actions,
  language,
}: RowActionsProps) => {
  const query = row.queryText ?? "";
  const shows = (action: RowAction) => actions === undefined || actions.includes(action);
  const blocked = blockedReason(row);
  const ruleReason = shows("rule") ? (blocked ?? (canManageRules ? null : text("lucenesuite.client.common.requires.managerules"))) : null;
  const synonymReason = shows("synonym") ? (blocked ?? (canManageSynonyms ? null : text("lucenesuite.client.common.requires.managesynonyms"))) : null;
  const showSuggest = suggestionCreatePath !== undefined && shows("suggest");
  // A suggestion from a report is the row's text as recorded; the browse row and removed values never make one.
  const suggestReason = showSuggest ? blockSuggestionReason(row, canManageSynonyms) : null;
  const showBlock = onBlock !== undefined && shows("block");
  // A suggested text is never the browse row and never contains a placeholder: only the permission gates it.
  const blockReason = showBlock ? blockSuggestionReason(blockText === undefined ? row : { isBrowse: false, hasPlaceholder: false }, canManageSynonyms) : null;
  const browse = row.isBrowse;
  return (
    <div style={{ display: "flex", flexWrap: "nowrap", alignItems: "center", gap: Spacing.XXS }}>
      {queryTesterPath !== undefined && shows("tester") && (
        <Button
          icon="xp-magnifier"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={browse ? text("lucenesuite.client.queries.action.tester.browse") : text("lucenesuite.client.queries.action.tester.name", { query })}
          title={text("lucenesuite.client.queries.action.tester")}
          onClick={() => openTarget("queryTester", queryTesterPath, query, [], language ?? null)}
        />
      )}
      {shows("rule") && (
        <Button
          icon="xp-plus-circle"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={browse ? text("lucenesuite.client.queries.action.rule.browse") : text("lucenesuite.client.queries.action.rule.name", { query })}
          title={ruleReason ?? text("lucenesuite.client.queries.action.rule")}
          disabled={ruleReason !== null}
          onClick={() => openTarget("ruleCreate", ruleCreatePath, query)}
        />
      )}
      {shows("synonym") && (
        <Button
          icon="xp-arrows-h"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={
            synonymOf !== undefined
              ? browse
                ? text("lucenesuite.client.queries.action.synonymof.browse", { synonym: synonymOf })
                : text("lucenesuite.client.queries.action.synonymof.name", { query, synonym: synonymOf })
              : browse
                ? text("lucenesuite.client.queries.action.synonym.browse")
                : text("lucenesuite.client.queries.action.synonym.name", { query })
          }
          title={synonymReason ?? text("lucenesuite.client.queries.action.synonym")}
          disabled={synonymReason !== null}
          onClick={() => openTarget("synonymCreate", synonymCreatePath, query, synonymOf === undefined ? [] : [synonymOf])}
        />
      )}
      {showSuggest && (
        <Button
          icon="xp-light-bulb"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={browse ? text("lucenesuite.client.queries.action.suggest.browse") : text("lucenesuite.client.queries.action.suggest.name", { query })}
          title={suggestReason ?? text("lucenesuite.client.queries.action.suggest")}
          disabled={suggestReason !== null}
          onClick={() => openTarget("suggestionCreate", suggestionCreatePath, query)}
        />
      )}
      {showBlock && (
        <Button
          icon="xp-ban-sign"
          size={ButtonSize.S}
          color={ButtonColor.Quinary}
          borderless
          aria-label={
            blockText === undefined && browse
              ? text("lucenesuite.client.queries.action.block.browse")
              : text("lucenesuite.client.queries.action.block.name", { query: blockText ?? query })
          }
          title={blockReason ?? text("lucenesuite.client.queries.action.block")}
          disabled={blockReason !== null}
          onClick={() => onBlock?.(blockText ?? query)}
        />
      )}
      {(ruleReason || synonymReason || suggestReason || blockReason) && (
        <span style={visuallyHidden}>
          {[
            ruleReason && text("lucenesuite.client.queries.unavailable.rule", { reason: ruleReason }),
            synonymReason && text("lucenesuite.client.queries.unavailable.synonym", { reason: synonymReason }),
            suggestReason && text("lucenesuite.client.queries.unavailable.suggest", { reason: suggestReason }),
            blockReason && text("lucenesuite.client.queries.unavailable.block", { reason: blockReason }),
          ]
            .filter(Boolean)
            .join(" ")}
        </span>
      )}
    </div>
  );
};

/** A Did you mean view rate cell: a good-tone bar, or "x of y" without a bar on small rows. */
const shareCell = (columnName: string, part: number, shown: number, locale: string): StringCell | ComponentCell => {
  const share = didYouMeanShare(part, shown, locale);
  return share.ratio === null ? cell(share.text, columnName) : barCell(columnName, share.text, share.ratio, "good");
};

/** A Did you mean view Suggested cell: plain text, or the label with a tooltip listing the other suggestions. */
const suggestedCell = (row: QueryRow): StringCell | ComponentCell => {
  const { label, tooltip } = suggestedLabel(row.suggestedText, row.otherSuggestedTexts);
  return tooltip === null
    ? cell(label, "suggested")
    : { type: CellType.Component, columnName: "suggested", component: () => <LabelWithTooltip label={label} tooltipText={tooltip} /> };
};

/** A data-bar cell; the component type depends on the row data only, never on request state. */
const barCell = (columnName: string, value: string, ratio: number, tone: "product" | "bad" | "good"): ComponentCell => ({
  type: CellType.Component,
  columnName,
  component: () => <DataBar value={value} ratio={ratio} tone={tone} />,
});

export const QueryTable = (props: QueryTableProps) => {
  const { range, sort, page, pageSize, onSortChange, onPageChange, onPageSizeChange, bucketBounds } = props;
  const { executeCommand } = usePageCommandProvider();
  const { uiLocale: locale } = useGlobalization();
  const [request] = useState(latestRequest);
  const [result, setResult] = useState<QueriesResult>();
  const [error, setError] = useState<string>();
  const [failed, setFailed] = useState(false);
  const [inProgress, setInProgress] = useState(false);
  const toggle = useRef<HTMLDivElement>(null);

  // The view the loaded rows belong to: the sort prop changes before its rows arrive.
  const [view, setView] = useState(sort);
  const didYouMean = view === DID_YOU_MEAN;

  const load = useCallback(async () => {
    setInProgress(true);
    const { latest, value } = await request((abort) =>
      executeCommand<QueriesResult, ReportScope & { sort: string; page: number; pageSize: number }>("Queries", { ...range, sort, page, pageSize }, undefined, abort),
    );
    if (!latest) {
      return;
    }
    setInProgress(false);
    setFailed(value === undefined);
    setError(value?.error ?? undefined);
    if (value !== undefined && !value.error) {
      setResult(value);
      setView(sort);
    }
  }, [executeCommand, request, range, sort, page, pageSize]);

  useEffect(() => {
    void load();
  }, [load]);

  // The button removes itself with its line, so focus moves to the Top view it selected instead of falling to the page.
  const showAll = () => {
    onSortChange(SORTS[0].id);
    requestAnimationFrame(() => toggle.current?.querySelector("button")?.focus());
  };

  // The npm ComponentCell renders `component` as a component type, not an element.
  // In the Did you mean view, Block suggestion blocks the suggested text; a row without one has no Block suggestion. Add as suggestion is offered
  // only for the typed queries of the other views.
  const actionsFor = (row: QueryRow, suggestions: boolean): ComponentCell => ({
    type: CellType.Component,
    columnName: "actions",
    component: () => (
      <RowActions
        row={row}
        canManageRules={props.canManageRules}
        canManageSynonyms={props.canManageSynonyms}
        queryTesterPath={props.queryTesterPath}
        ruleCreatePath={props.ruleCreatePath}
        synonymCreatePath={props.synonymCreatePath}
        suggestionCreatePath={suggestions ? undefined : props.suggestionCreatePath}
        language={props.language}
        onBlock={suggestions && row.suggestedText === null ? undefined : props.onBlock}
        blockText={suggestions ? (row.suggestedText ?? undefined) : undefined}
        synonymOf={suggestions ? (row.suggestedText ?? undefined) : undefined}
      />
    ),
  });

  const rows: TableRow[] | undefined = useMemo(() => {
    // Searches and Shown bars are scaled to the largest value on this page.
    const most = Math.max(0, ...(result?.rows.map((row) => (didYouMean ? row.didYouMeanShownSearches : row.searches)) ?? []));
    return result?.rows.map((row, i) => ({
      identifier: i,
      disabled: false,
      cells: didYouMean
        ? [
            cell(row.queryText ?? DASH, "query"),
            suggestedCell(row),
            barCell("shown", formatCount(row.didYouMeanShownSearches, locale), barRatio(row.didYouMeanShownSearches, most), "product"),
            shareCell("accepted", row.didYouMeanAcceptedSearches, row.didYouMeanShownSearches, locale),
            shareCell("helped", row.didYouMeanHelpedSearches, row.didYouMeanShownSearches, locale),
            actionsFor(row, true),
          ]
        : [
            cell(row.isBrowse ? text("lucenesuite.client.queries.browse") : (row.queryText ?? DASH), "query"),
            barCell("searches", formatCount(row.searches, locale), barRatio(row.searches, most), "product"),
            barCell("noResults", formatRate(row.noResultRate, locale), barRatio(row.noResultRate), "bad"),
            barCell("ctr", formatRate(row.ctr, locale), barRatio(row.ctr), "good"),
            cell(percentileLabel(row.latencyP95, bucketBounds, locale), "p95"),
            actionsFor(row, false),
          ],
    }));
  },
  // actionsFor only reads the props below.
  [result, didYouMean, bucketBounds, locale, props.canManageRules, props.canManageSynonyms, props.queryTesterPath, props.ruleCreatePath, props.synonymCreatePath, props.suggestionCreatePath, props.language, props.onBlock]);

  const empty =
    view === "NoResults" ? (
      text("lucenesuite.client.queries.empty.noresults")
    ) : !didYouMean ? (
      text("lucenesuite.client.queries.empty")
    ) : props.didYouMeanOff ? (
      <Trans i18nKey="lucenesuite.client.queries.empty.didyoumeanoff" components={{ settings: <TextLink href={adminHref(props.indexSettingsPath, window.location.pathname)} /> }} />
    ) : (
      text("lucenesuite.client.queries.empty.didyoumean")
    );

  // The title follows the loaded view, so it always matches the columns below, also while another view loads or after it fails.
  return (
    <ReportTile
      eyebrow={text("lucenesuite.client.queries.title")}
      title={SORTS.find((s) => s.id === view)?.title ?? SORTS[0].title}
      footer={
        result !== undefined &&
        result.totalCount > 0 && (
          <RangeFooter
            page={page}
            pageSize={pageSize}
            total={result.totalCount}
            noun="queries"
            sizes={QUERY_PAGE_SIZES}
            sizeLabel={text("lucenesuite.client.common.rowsperpage")}
            onPageSize={onPageSizeChange}
            onPage={onPageChange}
          />
        )
      }
    >
      <Stack spacing={Spacing.M}>
        <div ref={toggle}>
          <NameToggleButtons selectedItemId={sort} items={SORTS.map((s) => ({ id: s.id, label: s.label }))} onChange={onSortChange} />
        </div>
        {props.viewFrom && (
          <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
            <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.queries.viewfrom", { metric: props.viewFrom })}</span>
            <Button label={text("lucenesuite.client.queries.showall")} size={ButtonSize.S} color={ButtonColor.Tertiary} onClick={showAll} />
          </div>
        )}
        {failed && <LoadFailed subject="searchTerms" stale={result !== undefined} inProgress={inProgress} onRetry={() => void load()} />}
        {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
        {inProgress && <Loading label={text("lucenesuite.client.queries.loading")} announce={result !== undefined} />}
        {result !== undefined && result.rows.length === 0 ? (
          <p style={{ margin: 0, color: "var(--color-text-default-on-light)" }}>{empty}</p>
        ) : (
          <Stale.Provider value={failed || error !== undefined}>
            <Table columns={didYouMean ? didYouMeanColumns() : columns()} rows={result === undefined ? undefined : rows} />
          </Stale.Provider>
        )}
        {result?.other && didYouMean && result.other.didYouMeanShownSearches > 0 && (
          <LabelWithTooltip
            label={text("lucenesuite.client.queries.other.didyoumean", { count: result.other.didYouMeanShownSearches, searches: formatCount(result.other.didYouMeanShownSearches, locale) })}
            tooltipText={text("lucenesuite.client.queries.other.tooltip")}
          />
        )}
        {result?.other && !didYouMean && (
          <LabelWithTooltip
            label={text("lucenesuite.client.queries.other", { count: result.other.searches, searches: formatCount(result.other.searches, locale) })}
            tooltipText={text("lucenesuite.client.queries.other.tooltip")}
          />
        )}
      </Stack>
    </ReportTile>
  );
};
