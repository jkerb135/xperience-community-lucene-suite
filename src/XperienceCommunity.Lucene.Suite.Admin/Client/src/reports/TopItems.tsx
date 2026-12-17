import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Card,
  CellType,
  ColumnContentType,
  NotificationBarAlert,
  SidePanel,
  SidePanelSize,
  SortType,
  Spacing,
  Stack,
  Table,
  Tag,
  type ComponentCell,
  type StringCell,
  type TableColumn,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state.ts";
import { returnFocus } from "../query-tester/focus.ts";
import { QUERY_PAGE_SIZES } from "./handoff.ts";
import { SectionTitle, focusOnMount } from "./dashboard.tsx";
import { DataBar, LoadFailed, Loading, RangeFooter, Stale } from "./patterns.tsx";
import { ItemActions } from "./ItemActions.tsx";
import { DASH, ITEM_SORTS, barRatio, formatPosition, itemActionReason, itemSortOf, metricById, type ReportScope } from "./report.ts";
import { formatCount, text } from "../text.ts";

export interface ItemRow {
  readonly itemGuid: string;
  /** Null when the item is no longer in the index. */
  readonly title: string | null;
  readonly contentType: string | null;
  readonly clickedSearches: number;
  readonly conversions: number;
  readonly avgClickPosition: number | null;
}

interface TopItemsResult {
  readonly error?: string | null;
  readonly rows: ItemRow[];
  readonly totalCount: number;
  readonly pageSize: number;
  readonly clickedSearches: number;
  readonly conversions: number;
}

export interface TopItemsProps {
  /** The range and source every command of this component is scoped to. */
  readonly range: ReportScope;
  readonly canManageRules: boolean;
  readonly ruleCreatePath: string;
}

type ItemActionsProps = Omit<TopItemsProps, "range">;

const CARD_ROWS = 10;
const LOW = "var(--color-text-low-emphasis)";

const column = (name: string, caption: string, maxWidth: number, minWidth: number, tooltip?: string): TableColumn => ({
  name,
  caption,
  tooltip,
  visible: true,
  minWidth,
  maxWidth,
  contentType: ColumnContentType.Text,
  sortable: itemSortOf(name) !== null,
  searchable: false,
});

const columns = () => [
  column("title", text("lucenesuite.client.items.column.item"), 32, 12),
  // The lowest minimum: the table fits a 670 px card without scrolling sideways, and this column matters least.
  column("contentType", text("lucenesuite.client.items.column.contenttype"), 16, 5),
  column("clicked", text("lucenesuite.client.items.column.clicked"), 20, 12),
  column("position", text("lucenesuite.client.items.column.position"), 12, 8, metricById("avgClickPosition").definition),
  column("conversions", text("lucenesuite.client.items.column.conversions"), 12, 8),
  column("actions", text("lucenesuite.client.common.actions"), 8, 8),
];

const cell = (value: string, columnName: string): StringCell => ({ type: CellType.String, value, columnName });

const ItemTitle = ({ row }: { row: ItemRow }) => (
  <span style={{ display: "flex", alignItems: "center", gap: Spacing.S, width: "100%", minWidth: 0, whiteSpace: "nowrap" }}>
    <span
      title={row.title ?? row.itemGuid}
      style={{ minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", color: row.title === null ? LOW : "var(--color-text-default-on-light)" }}
    >
      {row.title ?? row.itemGuid}
    </span>
    {row.title === null && (
      <span style={{ flexShrink: 0 }}>
        <Tag label={text("lucenesuite.client.items.notindexed")} />
      </span>
    )}
  </span>
);

/**
 * One latest-request-wins page of clicked items; a failed or rejected request keeps the last result.
 * `loadedSort` is the sort of the rows in `result`, which lags `sort` while a request is pending or after it failed.
 */
const useTopItems = (range: ReportScope, sort: string, page: number, pageSize: number) => {
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [result, setResult] = useState<TopItemsResult>();
  const [loadedSort, setLoadedSort] = useState(sort);
  const [error, setError] = useState<string>();
  const [failed, setFailed] = useState(false);
  const [failures, setFailures] = useState(0);
  const [inProgress, setInProgress] = useState(false);

  const load = useCallback(async () => {
    setInProgress(true);
    const { latest, value } = await request((abort) =>
      executeCommand<TopItemsResult, ReportScope & { sort: string; page: number; pageSize: number }>("TopItems", { ...range, sort, page, pageSize }, undefined, abort),
    );
    if (!latest) {
      return;
    }
    setInProgress(false);
    setFailed(value === undefined);
    setError(value?.error ?? undefined);
    if (value !== undefined && !value.error) {
      setResult(value);
      setLoadedSort(sort);
    } else {
      setFailures((n) => n + 1);
    }
  }, [executeCommand, request, range, sort, page, pageSize]);

  useEffect(() => {
    void load();
  }, [load]);

  return { result, loadedSort, error, failed, failures, inProgress, load };
};

type ItemsState = ReturnType<typeof useTopItems>;

/**
 * The npm sortable header keeps its own sort state, which flips the direction on every click and ignores later sortModel
 * changes; it sets aria-sort from that state. The table is remounted after each click and whenever `sort` changes, so the
 * header shows `sort` in its fixed direction, and a header that had focus keeps it across the remount.
 */
const ItemTable = ({ rows, sort, onSort }: { rows: TableRow[] | undefined; sort: string; onSort: (sort: string) => void }) => {
  const table = useRef<HTMLDivElement>(null);
  const [mount, setMount] = useState(0);
  const refocus = useRef<number | null>(null);
  const shownKey = useRef("");
  const current = ITEM_SORTS.find((s) => s.id === sort) ?? ITEM_SORTS[0];
  const key = `${mount}:${sort}`;

  // Read while the old table is still in the DOM: the remount below drops focus to the body.
  if (key !== shownKey.current) {
    const headers = [...(table.current?.querySelectorAll('[role="columnheader"]') ?? [])];
    const focused = headers.indexOf(document.activeElement as Element);
    if (focused >= 0) {
      refocus.current = focused;
    }
    shownKey.current = key;
  }

  useEffect(() => {
    if (refocus.current !== null) {
      table.current?.querySelectorAll<HTMLElement>('[role="columnheader"]')[refocus.current]?.focus();
      refocus.current = null;
    }
  });

  return (
    <Table
      key={key}
      ref={table}
      columns={columns()}
      rows={rows}
      sortModel={{ sortBy: current.column, sortType: current.direction === "ascending" ? SortType.Asc : SortType.Desc }}
      onSortChange={(model) => {
        setMount((n) => n + 1);
        const next = itemSortOf(model.sortBy);
        if (next !== null) {
          onSort(next);
        }
      }}
    />
  );
};

/** Alerts, the loading indicator, the empty text and the table of one items request. */
const ItemsView = ({ state, onSort, actions }: { state: ItemsState; onSort: (sort: string) => void; actions: ItemActionsProps }) => {
  const { result, loadedSort, error, failed, inProgress, load } = state;
  const { canManageRules, ruleCreatePath } = actions;
  const { uiLocale: locale } = useGlobalization();

  // Built from the result and stable props only: rebuilt cells remount the pressed button and drop its focus.
  const rows: TableRow[] | undefined = useMemo(() => {
    // Bars are scaled to the top value shown.
    const most = Math.max(0, ...(result?.rows.map((row) => row.clickedSearches) ?? []));
    // The npm ComponentCell renders `component` as a component type, not an element.
    return result?.rows.map((row) => ({
      identifier: row.itemGuid,
      disabled: false,
      cells: [
        { type: CellType.Component, columnName: "title", component: () => <ItemTitle row={row} /> } satisfies ComponentCell,
        cell(row.contentType ?? DASH, "contentType"),
        {
          type: CellType.Component,
          columnName: "clicked",
          component: () => <DataBar value={formatCount(row.clickedSearches, locale)} ratio={barRatio(row.clickedSearches, most)} tone="product" />,
        } satisfies ComponentCell,
        cell(formatPosition(row.avgClickPosition, locale), "position"),
        cell(formatCount(row.conversions, locale), "conversions"),
        {
          type: CellType.Component,
          columnName: "actions",
          component: () => (
            <ItemActions
              itemGuid={row.itemGuid}
              name={row.title === null ? text("lucenesuite.client.items.name.guid", { guid: row.itemGuid }) : text("lucenesuite.client.items.name", { title: row.title })}
              reason={itemActionReason(row.title, canManageRules)}
              ruleCreatePath={ruleCreatePath}
            />
          ),
        } satisfies ComponentCell,
      ],
    }));
  }, [result, canManageRules, ruleCreatePath, locale]);

  return (
    <>
      {failed && <LoadFailed subject="clickedItems" stale={result !== undefined} inProgress={inProgress} onRetry={() => void load()} />}
      {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
      {inProgress && <Loading label={text("lucenesuite.client.items.loading")} announce={result !== undefined} />}
      {result === undefined ? null : result.totalCount === 0 ? (
        <p style={{ margin: 0, color: LOW }}>{text("lucenesuite.client.items.empty")}</p>
      ) : (
        <Stale.Provider value={failed || error !== undefined}>
          {/* The headers announce the order of the rows shown, not the order still being requested. */}
          <ItemTable rows={rows} sort={loadedSort} onSort={onSort} />
        </Stale.Provider>
      )}
    </>
  );
};

/** Content of the "All clicked items" panel: its own sort and paging, starting from the card's sort. */
const AllItems = ({ range, initialSort, actions }: { range: ReportScope; initialSort: string; actions: ItemActionsProps }) => {
  const [sort, setSort] = useState(initialSort);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const state = useTopItems(range, sort, page, pageSize);
  const total = state.result?.totalCount ?? 0;

  useEffect(() => {
    setPage(1);
  }, [range]);

  return (
    <Stack spacing={Spacing.M}>
      <ItemsView
        state={state}
        onSort={(next) => {
          setSort(next);
          setPage(1);
        }}
        actions={actions}
      />
      {total > 0 && (
        <RangeFooter
          page={page}
          pageSize={pageSize}
          total={total}
          noun="items"
          sizes={QUERY_PAGE_SIZES}
          sizeLabel={text("lucenesuite.client.items.perpage")}
          onPageSize={(next) => {
            setPageSize(next);
            setPage(1);
          }}
          onPage={setPage}
          resetKey={state.failures}
        />
      )}
    </Stack>
  );
};

/** "Top clicked items": the range's 10 most clicked items, sortable, with an all-items panel and pin / hide shortcuts. */
export const TopItems = ({ range, canManageRules, ruleCreatePath }: TopItemsProps) => {
  const [sort, setSort] = useState<string>(ITEM_SORTS[0].id);
  const [open, setOpen] = useState(false);
  const showAll = useRef<HTMLButtonElement>(null);
  const card = useTopItems(range, sort, 1, CARD_ROWS);
  const actions = useMemo(() => ({ canManageRules, ruleCreatePath }), [canManageRules, ruleCreatePath]);
  const result = card.result;
  const { uiLocale: locale } = useGlobalization();

  const close = () => {
    setOpen(false);
    returnFocus(() => showAll.current);
  };

  return (
    <>
      <Card
        headline={<SectionTitle eyebrow={text("lucenesuite.client.items.eyebrow")} title={text("lucenesuite.client.items.title")} />}
        description={
          result !== undefined &&
          result.totalCount > 0 &&
          text("lucenesuite.client.items.description", {
            count: result.totalCount,
            items: formatCount(result.totalCount, locale),
            clicked: formatCount(result.clickedSearches, locale),
            conversions: formatCount(result.conversions, locale),
          })
        }
        footer={
          result !== undefined &&
          result.totalCount > 0 && (
            <Button
              label={text("lucenesuite.client.items.showall")}
              icon="xp-list"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              buttonRef={showAll}
              aria-label={text("lucenesuite.client.items.all")}
              onClick={() => setOpen(true)}
            />
          )
        }
      >
        <Stack spacing={Spacing.M}>
          <ItemsView state={card} onSort={setSort} actions={actions} />
        </Stack>
      </Card>
      <SidePanel
        headline={text("lucenesuite.client.items.allpanel")}
        size={SidePanelSize.Stackable}
        isVisible={open}
        tooltips={{ close: text("lucenesuite.client.common.close") }}
        onClose={close}
      >
        {open && (
          <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
            <AllItems range={range} initialSort={sort} actions={actions} />
          </div>
        )}
      </SidePanel>
    </>
  );
};
