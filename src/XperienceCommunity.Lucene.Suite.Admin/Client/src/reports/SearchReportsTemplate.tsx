import { useCallback, useEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode } from "react";
import { Trans } from "react-i18next";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  CellType,
  ColumnContentType,
  Headline,
  HeadlineSize,
  NameToggleButtons,
  NotificationBarAlert,
  NotificationBarInfo,
  Pagination,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
  Table,
  TextWithLabel,
  type StringCell,
  type TableColumn,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { returnFocus } from "../query-tester/focus.ts";
import {
  CUSTOM,
  METRICS,
  PRESETS,
  appliedFilters,
  bucketLabels,
  dayLabel,
  defaultRange,
  deltaOf,
  deltaTone,
  formatMetric,
  formatMetricDelta,
  formatRate,
  insights,
  isAllowed,
  lengthOf,
  measuredSinceNote,
  metricById,
  offeredLanguage,
  offeredSegment,
  offeredSource,
  offersLanguages,
  percentileLabel,
  presetForLength,
  presetOf,
  presetRange,
  previousRange,
  rangeLabel,
  rollingAverage,
  segmentGapNote,
  segmentLabel,
  series,
  shiftRange,
  trendSummary,
  valueOf,
  type DayRange,
  type FilterChoices,
  type KpiDay,
  type KpiTotals,
  type LanguageChoice,
  type Metric,
  type Percentile,
  type ReportFilters,
  type ReportScope,
  type SegmentChoice,
} from "./report.ts";
import { ACCENT, BORDER, CARD, CARD_NOTE, DeltaText, FIGURE, StatCard, Eyebrow, SectionTitle, TONE_COLOR, focusOnMount } from "./dashboard.tsx";
import { AppliedFilters } from "./AppliedFilters.tsx";
import { BarChart } from "./BarChart.tsx";
import { CustomRange } from "./CustomRange.tsx";
import { FilterButton } from "./FilterButton.tsx";
import { FiltersPanel } from "./FiltersPanel.tsx";
import { ReportTile } from "./ReportTile.tsx";
import { TrendChart } from "./TrendChart.tsx";
import { downloadCsv } from "./csv.ts";
import { LoadFailed, Loading, PageBusy, Sparkline, Stale } from "./patterns.tsx";
import { indexFromPath, loadReportState, saveReportState } from "./handoff.ts";
import { NeedsAttention, type ActionProps } from "./NeedsAttention.tsx";
import { AiReviewPanel } from "./AiReviewPanel.tsx";
import { QueryTable, SORTS } from "./QueryTable.tsx";
import { TopItems } from "./TopItems.tsx";
import { SearchFunnel } from "./SearchFunnel.tsx";
import { FontSize, Shadow, pageStyle } from "../layout.ts";
import { formatCount, text } from "../text.ts";

interface SearchReportsProps {
  readonly today: string;
  readonly maxDays: number;
  readonly canManageRules: boolean;
  readonly canManageSynonyms: boolean;
  readonly queryTesterPath: string;
  readonly ruleCreatePath: string;
  readonly synonymCreatePath: string;
  /** Admin-root-relative path of the index's Add suggestion page. */
  readonly suggestionCreatePath: string;
  /** Admin-root-relative path of the index's Index settings page. */
  readonly indexSettingsPath: string;
  /** Whether Did you mean is off for the index (its "Offer Did you mean below (results)" is 0). */
  readonly didYouMeanOff: boolean;
  /** First day with a shown Did you mean suggestion, or null when none was recorded. */
  readonly didYouMeanSince: string | null;
  /** Endpoints with searches of the index in the retention window; empty hides the source choice. */
  readonly endpoints: readonly string[];
  /** Admin-root-relative path of the index's Blocked suggestions listing. */
  readonly blockedSuggestionsPath: string;
  /** Content languages with searches of the index in the retention window, with their display names. */
  readonly languages: readonly LanguageChoice[];
  /** Whether searches recorded without a language exist in the retention window. */
  readonly hasSearchesWithoutLanguage: boolean;
  /** Every report segment, enabled or not, ordered by name; empty hides the segment choice. */
  readonly segments: readonly SegmentChoice[];
  /** Whether Review with AI is offered (AI review on and an AI service registered); the command checks again. */
  readonly aiReview: boolean;
}

interface BlockSuggestionResult {
  readonly blocked: boolean;
  readonly alreadyBlocked: boolean;
  readonly error?: string | null;
  readonly message?: string | null;
  /** The stored entry, when blocked; Undo sends it back. */
  readonly id: number;
}

interface UnblockSuggestionResult {
  readonly unblocked: boolean;
  readonly alreadyRemoved: boolean;
  readonly error?: string | null;
  readonly message?: string | null;
}

/** The confirmation of the last Block suggestion; `undoId` is set while Undo is still offered. */
interface BlockNotice {
  readonly text: string;
  readonly undoId: number | null;
}

interface ReportResult {
  readonly error?: string | null;
  readonly current: KpiTotals;
  readonly previous: KpiTotals;
  readonly previousIsPartial: boolean;
  readonly firstDataDay: string | null;
  readonly completeThrough: string | null;
  readonly days: KpiDay[];
  readonly latency: {
    readonly p50: Percentile | null;
    readonly p95: Percentile | null;
    readonly p99: Percentile | null;
    readonly buckets: number[];
    readonly bucketUpperBoundsMs: number[];
  };
}

/** Days per page of the trend table: one week, newest first. */
const TREND_PAGE = 7;

const VOLUME = METRICS.filter((m) => m.kind === "count");
const QUALITY = METRICS.filter((m) => m.kind !== "count");

/**
 * Equal tile tracks: four per row (seven tiles fill rows of four and three), fewer only when a track would get narrower
 * than a tile's content needs.
 */
const TILE_GRID = `repeat(auto-fill, minmax(max(9.5rem, calc((100% - 3 * ${Spacing.L}) / 4)), 1fr))`;

/** A row of tiles. Each tile names the least width it needs; those that don't fit side by side wrap onto their own row. */
const ROW: CSSProperties = { display: "flex", flexWrap: "wrap", gap: Spacing.L };

/** A tile's place in a row: its share of the free width and the least width it needs. A grid, so the tile fills the row's height. */
const place = (share: number, least: string): CSSProperties => ({ flex: `${share} 1 ${least}`, display: "grid", minWidth: 0 });

const column = (name: string, caption: string): TableColumn => ({
  name,
  caption,
  visible: true,
  minWidth: 8,
  maxWidth: 24,
  contentType: ColumnContentType.Text,
  sortable: false,
  searchable: false,
});

const cell = (value: string, columnName: string): StringCell => ({ type: CellType.String, value, columnName });

/**
 * A KPI card; selecting it charts the metric. It shows the caption, the value, the metric's definition and, at the foot, the
 * change against the previous period (or the metric's detail line, when it has one) beside a sparkline.
 */
const MetricTile = ({ metric, selected, result, note, onSelect }: { metric: Metric; selected: boolean; result: ReportResult; note: string | null; onSelect: () => void }) => {
  const { uiLocale: locale } = useGlobalization();
  const value = valueOf(metric, result.current);
  const previous = valueOf(metric, result.previous);
  const delta = deltaOf(metric, value, previous, result.previousIsPartial);
  const tone = deltaTone(metric, delta);
  const detail = metric.detail?.(result.current, locale) ?? null;
  const quiet = selected ? "inherit" : "var(--color-text-low-emphasis)";
  return (
    <button
      type="button"
      aria-pressed={selected}
      onClick={onSelect}
      style={{
        ...CARD,
        textAlign: "left",
        font: "inherit",
        cursor: "pointer",
        ...(selected && { border: `${Spacing.Micro} solid var(--color-product)`, background: ACCENT, boxShadow: Shadow.M, color: "var(--color-text-default-on-dark)" }),
      }}
    >
      <Eyebrow color={selected ? "inherit" : undefined}>{metric.caption}</Eyebrow>
      <span style={FIGURE}>
        {formatMetric(metric, value, locale)}
      </span>
      <span style={{ ...CARD_NOTE, color: quiet }}>{metric.definition}</span>
      {/* The foot sits at the bottom of a card stretched by a taller neighbor; it wraps on a narrow card. */}
      <span style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-end", justifyContent: "space-between", gap: Spacing.S, marginTop: "auto", fontSize: FontSize.S }}>
        {detail !== null ? (
          <span style={{ color: quiet }}>{detail}</span>
        ) : (
          <DeltaText text={formatMetricDelta(metric, value, previous, result.previousIsPartial, delta, locale)} tone={tone} onAccent={selected} />
        )}
        <Sparkline values={series(result.days, metric)} color={selected ? "var(--color-text-default-on-dark)" : TONE_COLOR[tone]} />
      </span>
      {note && <span style={{ fontSize: FontSize.S, color: quiet }}>{note}</span>}
    </button>
  );
};

/**
 * One group of tiles inside the shared tile grid. The group box is not a grid box of its own (display: contents), so all
 * tiles share the grid's equal tracks; each tile takes two subgrid rows, a label row (the group label above the group's
 * first tile, empty elsewhere) and the tile, so tiles in one row line up at the same height.
 */
const MetricGroup = ({ label, name, metrics, children }: { label: string; name: string; metrics: readonly Metric[]; children: (metric: Metric) => ReactNode }) => (
  <div role="group" aria-label={name} style={{ display: "contents" }}>
    {metrics.map((m, i) => (
      <div key={m.id} style={{ display: "grid", gridRow: "span 2", gridTemplateRows: "subgrid", minWidth: 0 }}>
        <span style={{ alignSelf: "end" }}>{i === 0 && <Eyebrow>{label}</Eyebrow>}</span>
        {children(m)}
      </div>
    ))}
  </div>
);

const Fact = ({ label, value, detail }: { label: string; value: string; detail: ReactNode }) => (
  <div style={{ border: BORDER, borderRadius: BorderRadius.RadiusM, padding: Spacing.L, display: "flex", flexDirection: "column", gap: Spacing.XXS }}>
    <Eyebrow>{label}</Eyebrow>
    <span style={{ fontSize: FontSize.XL, fontWeight: 700, color: "var(--color-text-default-on-light)" }}>{value}</span>
    <span style={{ fontSize: "smaller", color: "var(--color-text-low-emphasis)" }}>{detail}</span>
  </div>
);

export const SearchReportsTemplate = (props: SearchReportsProps) => {
  const { today, maxDays } = props;
  const { uiLocale: locale } = useGlobalization();
  const [index] = useState(() => indexFromPath(window.location.pathname));
  // The page restores its last state for this index (e.g. after a row action), never from the URL.
  const [saved] = useState(() => {
    const state = loadReportState(index);
    return state && isAllowed(state, today, maxDays) && SORTS.some((s) => s.id === state.sort) ? state : null;
  });
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [range, setRange] = useState<DayRange>(() => (saved ? { from: saved.from, to: saved.to } : defaultRange(today, maxDays)));
  // A stepped range keeps its preset ("7 days" one week back is still a 7-day view).
  const [preset, setPreset] = useState(() =>
    saved?.preset === CUSTOM ? CUSTOM : (presetForLength(range, saved?.preset, maxDays) ?? presetOf(range, today, maxDays)),
  );
  const [sort, setSort] = useState<string>(() => saved?.sort ?? SORTS[0].id);
  const [page, setPage] = useState(() => saved?.page ?? 1);
  const [pageSize, setPageSize] = useState<number>(() => saved?.pageSize ?? 25);
  const [metric, setMetric] = useState<Metric>(() => metricById(saved?.metric));
  // A saved endpoint or language without searches in the retention window, or a deleted segment, falls back to all searches.
  const [filters, setFilters] = useState<ReportFilters>(() => ({
    source: offeredSource(saved?.source, props.endpoints),
    language: offeredLanguage(saved?.language, props.languages, props.hasSearchesWithoutLanguage),
    segment: offeredSegment(saved?.segment, props.segments),
  }));
  // The Filters panel's working copy; undefined while the panel is closed.
  const [draft, setDraft] = useState<ReportFilters>();
  // One object per range and filters: the report's sections reload when it changes.
  const scope = useMemo<ReportScope>(() => ({ ...range, ...filters }), [range, filters]);
  // The caption of the tile that switched Search terms to its view, until the view is changed another way.
  const [viewFrom, setViewFrom] = useState<string | null>(null);
  const [result, setResult] = useState<ReportResult>();
  const [error, setError] = useState<string>();
  const [failed, setFailed] = useState(false);
  const [inProgress, setInProgress] = useState(false);
  const [trendPage, setTrendPage] = useState(1);
  const [panel, setPanel] = useState<"breakdown" | "aiReview">();
  // A ref, not state: re-rendering the table while a request runs would remount the pressed button and drop focus.
  const blocking = useRef(false);
  const [blockError, setBlockError] = useState<string>();
  const [blockNotice, setBlockNotice] = useState<BlockNotice>();
  const [undoing, setUndoing] = useState(false);
  const breakdownButton = useRef<HTMLButtonElement>(null);
  const aiReviewButton = useRef<HTMLButtonElement>(null);
  const filterButton = useRef<HTMLButtonElement>(null);

  const load = useCallback(
    async (target: ReportScope) => {
      setInProgress(true);
      const { latest, value } = await request((abort) => executeCommand<ReportResult, ReportScope>("Report", target, undefined, abort));
      if (!latest) {
        return;
      }
      setInProgress(false);
      setFailed(value === undefined);
      setError(value?.error ?? undefined);
      // A failed or rejected request keeps the last good report on screen.
      if (value !== undefined && !value.error) {
        setResult(value);
      }
    },
    [executeCommand, request],
  );

  // The outcome is shown in the page's alert region: a confirmation with Undo, or the error. Focus stays on the row's button.
  // Resolves to null when the text is blocked (now or already), or the error, for the AI review's confirmation dialog.
  const block = useCallback(
    async (query: string): Promise<string | null> => {
      if (blocking.current) {
        return text("lucenesuite.client.reports.block.failed", { query });
      }
      blocking.current = true;
      setBlockError(undefined);
      let value: BlockSuggestionResult | undefined;
      try {
        value = await executeCommand<BlockSuggestionResult, { query: string }>("BlockSuggestion", { query });
      } catch {
        value = undefined;
      }
      blocking.current = false;
      const failure = value === undefined ? text("lucenesuite.client.reports.block.failed", { query }) : (value.error ?? null);
      setBlockError(failure ?? undefined);
      if (value !== undefined && !value.error && value.message) {
        // Undo is offered only for an entry this block created, never for one that already existed.
        setBlockNotice({ text: value.message, undoId: value.blocked ? value.id : null });
      }
      return failure;
    },
    [executeCommand],
  );

  // Deletes the entry the last block created; the same single-flight guard as block.
  const undoBlock = useCallback(
    async (id: number) => {
      if (blocking.current) {
        return;
      }
      blocking.current = true;
      setUndoing(true);
      setBlockError(undefined);
      let value: UnblockSuggestionResult | undefined;
      try {
        value = await executeCommand<UnblockSuggestionResult, { id: number }>("UnblockSuggestion", { id });
      } catch {
        value = undefined;
      }
      blocking.current = false;
      setUndoing(false);
      if (value === undefined || value.error) {
        setBlockError(value?.error ?? text("lucenesuite.client.reports.block.undofailed"));
        return;
      }
      setBlockNotice({ text: value.message ?? "", undoId: null });
    },
    [executeCommand],
  );

  useEffect(() => {
    saveReportState(index, { from: range.from, to: range.to, preset, sort, page, metric: metric.id, pageSize, ...filters });
  }, [index, range, preset, sort, page, metric, pageSize, filters]);

  useEffect(() => {
    void load(scope);
  }, [load, scope]);

  useEffect(() => {
    setTrendPage(1);
  }, [scope, metric]);

  const choosePreset = (id: string) => {
    setPreset(id);
    const match = PRESETS.find((p) => p.id === id);
    if (match) {
      setRange(presetRange(match.days, today, maxDays));
      setPage(1);
    }
  };

  const chooseCustom = (picked: DayRange) => {
    setRange(picked);
    setPage(1);
  };

  const chooseFilters = (next: ReportFilters) => {
    setFilters(next);
    setPage(1);
  };

  const closeFilters = (apply: boolean) => {
    if (apply && draft) {
      chooseFilters(draft);
    }
    setDraft(undefined);
    returnFocus(() => filterButton.current);
  };

  const step = (direction: -1 | 1) => {
    const next = shiftRange(range, direction, today, maxDays);
    if (next) {
      setRange(next);
      setPage(1);
    }
  };

  // A tile charts its metric and, when a view lists the queries behind it, switches Search terms to that view.
  const selectMetric = (m: Metric) => {
    setMetric(m);
    if (m.view !== undefined && SORTS.some((s) => s.id === m.view)) {
      setSort(m.view);
      setPage(1);
      setViewFrom(m.caption);
    }
  };

  const closePanel = () => {
    const opener = panel === "aiReview" ? aiReviewButton : breakdownButton;
    setPanel(undefined);
    returnFocus(() => opener.current);
  };

  const choices: FilterChoices = props;
  const hasFilters = props.endpoints.length > 0 || props.segments.length > 0 || offersLanguages(props.languages, props.hasSearchesWithoutLanguage);
  const chosenSegment = props.segments.find((choice) => String(choice.id) === filters.segment);
  const segmentNote = segmentGapNote(chosenSegment, range, locale);
  // A failed or rejected request leaves the last report on screen: its graphics fade, its text keeps full contrast.
  const stale = failed || error !== undefined;
  const previous = previousRange(range);
  const current = result?.current;
  const partial = result?.previousIsPartial ?? false;
  const notFinal = result?.days.filter((day) => !day.isComplete).length ?? 0;
  const bounds = result?.latency.bucketUpperBoundsMs ?? [];
  const values = result ? series(result.days, metric) : [];
  const rolling = rollingAverage(values);
  const facts = result && insights(result.days, metric, result.current, result.previous, partial);
  const format = (value: number | null) => formatMetric(metric, value, locale);
  const csvName = (tile: string) => `${index}-${tile}-${range.from}-${range.to}.csv`;
  const actions: ActionProps = {
    canManageRules: props.canManageRules,
    canManageSynonyms: props.canManageSynonyms,
    queryTesterPath: props.queryTesterPath,
    ruleCreatePath: props.ruleCreatePath,
    synonymCreatePath: props.synonymCreatePath,
    onBlock: block,
    // Open in query tester searches the language the report is filtered to; the query tester checks it against the index's languages.
    language: filters.language.kind === "language" ? filters.language.name : undefined,
  };
  const tile = (m: Metric) =>
    result && (
      <MetricTile
        key={m.id}
        metric={m}
        selected={m.id === metric.id}
        result={result}
        note={m.measuredSince ? measuredSinceNote(props.didYouMeanSince, range, locale) : null}
        onSelect={() => selectMetric(m)}
      />
    );

  return (
    <div style={{ ...pageStyle, paddingBottom: Spacing.XL }}>
      <Stack spacing={Spacing.XL}>
        <div role="heading" aria-level={1}>
          <Headline size={HeadlineSize.M}>{text("lucenesuite.client.reports.title")}</Headline>
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
          <NameToggleButtons
            selectedItemId={preset}
            items={[...PRESETS.map((p) => ({ id: p.id, label: p.label })), { id: CUSTOM, label: text("lucenesuite.client.reports.custom") }]}
            onChange={choosePreset}
          />
          <div style={{ display: "flex", alignItems: "center", gap: Spacing.XS }}>
            <Button
              icon="xp-chevron-left"
              size={ButtonSize.S}
              color={ButtonColor.Quinary}
              borderless
              aria-label={text("lucenesuite.client.reports.previousdays", { count: lengthOf(range) })}
              title={text("lucenesuite.client.reports.previousdays", { count: lengthOf(range) })}
              disabled={shiftRange(range, -1, today, maxDays) === null}
              onClick={() => step(-1)}
            />
            <span aria-live="polite" style={{ color: "var(--color-text-default-on-light)" }}>
              <Trans
                i18nKey="lucenesuite.client.reports.rangecompared"
                values={{ range: rangeLabel(range, locale), previous: rangeLabel(previous, locale) }}
                components={{ muted: <span style={{ color: "var(--color-text-low-emphasis)" }} /> }}
              />
            </span>
            <Button
              icon="xp-chevron-right"
              size={ButtonSize.S}
              color={ButtonColor.Quinary}
              borderless
              aria-label={text("lucenesuite.client.reports.nextdays", { count: lengthOf(range) })}
              title={text("lucenesuite.client.reports.nextdays", { count: lengthOf(range) })}
              disabled={shiftRange(range, 1, today, maxDays) === null}
              onClick={() => step(1)}
            />
          </div>
          {preset === CUSTOM && <CustomRange range={range} today={today} maxDays={maxDays} onRange={chooseCustom} />}
          {inProgress && result !== undefined && <Loading label={text("lucenesuite.client.reports.loading")} />}
          {props.aiReview && (
            <div style={{ marginLeft: "auto" }}>
              <Button
                label={text("lucenesuite.client.aireview.open")}
                icon="xp-magic-edit"
                color={ButtonColor.Secondary}
                buttonRef={aiReviewButton}
                onClick={() => setPanel("aiReview")}
              />
            </div>
          )}
        </div>
        <AppliedFilters choices={choices} filters={filters} onFilters={chooseFilters} filterButton={filterButton} />
        {segmentNote && (
          <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnDesk}>
            {segmentNote}
          </Callout>
        )}
        {failed && <LoadFailed subject="report" stale={result !== undefined} inProgress={inProgress} onRetry={() => void load(scope)} />}
        {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
        {error && result !== undefined && <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.reports.stale")}</span>}
        {blockError && <NotificationBarAlert>{blockError}</NotificationBarAlert>}
        {blockNotice && (
          <div role="status">
            <NotificationBarInfo
              onDismiss={() => setBlockNotice(undefined)}
              actions={
                <div style={{ display: "flex", alignItems: "center", gap: Spacing.M, marginLeft: Spacing.M }}>
                  {blockNotice.undoId !== null && (
                    <Button
                      label={text("lucenesuite.client.common.undo")}
                      size={ButtonSize.S}
                      color={ButtonColor.Secondary}
                      disabled={undoing}
                      inProgress={undoing}
                      onClick={() => blockNotice.undoId !== null && void undoBlock(blockNotice.undoId)}
                    />
                  )}
                  {/* Kentico's Link keeps its purple on the bar's blue, which is too faint to read. */}
                  <a href={adminHref(props.blockedSuggestionsPath, window.location.pathname)} style={{ color: "var(--color-text-default-on-dark)", textDecoration: "underline" }}>
                    {text("lucenesuite.client.reports.blockedsuggestions")}
                  </a>
                </div>
              }
            >
              {blockNotice.text}
            </NotificationBarInfo>
          </div>
        )}
        {result === undefined && !failed && !error && <Loading label={text("lucenesuite.client.reports.loading")} />}
        {result !== undefined && current !== undefined && facts && (
          <PageBusy.Provider value={inProgress}>
          <Stale.Provider value={stale}>
            {partial && (
              <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnDesk} headline={text("lucenesuite.client.reports.delta.nocomparison")}>
                {result.firstDataDay
                  ? text("lucenesuite.client.reports.partial.since", { day: dayLabel(result.firstDataDay, locale) })
                  : text("lucenesuite.client.reports.partial")}
              </Callout>
            )}
            {notFinal > 0 && (
              <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnDesk} headline={text("lucenesuite.client.reports.notfinal")}>
                {result.completeThrough
                  ? text("lucenesuite.client.reports.notfinal.after", { day: dayLabel(result.completeThrough, locale) })
                  : text("lucenesuite.client.reports.notfinal.none")}
              </Callout>
            )}
            {current.searches === 0 ? (
              // Not while stale: an empty report on screen then belongs to an earlier period.
              !stale && (
                <Callout
                  type={CalloutType.QuickTip}
                  placement={CalloutPlacementType.OnDesk}
                  headline={text("lucenesuite.client.reports.empty")}
                  actionButton={
                    <Button
                      label={text("lucenesuite.client.reports.empty.tester")}
                      color={ButtonColor.Secondary}
                      onClick={() => window.location.assign(adminHref(props.queryTesterPath, window.location.pathname))}
                    />
                  }
                >
                  {text("lucenesuite.client.reports.empty.text")}
                </Callout>
              )
            ) : (
              <>
                <Stack spacing={Spacing.M}>
                  <div>
                    <SectionTitle title={text("lucenesuite.client.reports.keymetrics")} size={HeadlineSize.S} />
                    <span style={{ fontSize: FontSize.S, color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.reports.keymetrics.description")}</span>
                  </div>
                  <div style={{ display: "grid", gridTemplateColumns: TILE_GRID, columnGap: Spacing.L, rowGap: Spacing.XS }}>
                    <MetricGroup label={text("lucenesuite.client.reports.volume")} name={text("lucenesuite.client.reports.volume.group")} metrics={VOLUME}>
                      {tile}
                    </MetricGroup>
                    <MetricGroup label={text("lucenesuite.client.reports.quality")} name={text("lucenesuite.client.reports.quality.group")} metrics={QUALITY}>
                      {tile}
                    </MetricGroup>
                  </div>
                </Stack>
                <div style={ROW}>
                  <div style={place(2, "32rem")}>
                    <ReportTile
                      title={text("lucenesuite.client.reports.trend.title", { metric: metric.caption })}
                      description={metric.definition}
                      tools={
                        <Button
                          label={text("lucenesuite.client.reports.showbreakdown")}
                          icon="xp-list"
                          size={ButtonSize.S}
                          color={ButtonColor.Secondary}
                          buttonRef={breakdownButton}
                          aria-label={metric.breakdown}
                          onClick={() => setPanel("breakdown")}
                        />
                      }
                      onExport={() =>
                        downloadCsv(csvName(metric.id), [
                          [
                            text("lucenesuite.client.reports.trend.day"),
                            metric.caption,
                            text("lucenesuite.client.reports.trend.average"),
                            text("lucenesuite.client.reports.trend.final"),
                          ],
                          ...result.days.map((day, i) => [
                            day.day,
                            values[i],
                            rolling[i],
                            day.isComplete ? text("lucenesuite.client.reports.trend.final.yes") : text("lucenesuite.client.reports.trend.final.notyet"),
                          ]),
                        ])
                      }
                      table={() => (
                      <Stack spacing={Spacing.M}>
                        <Table
                          columns={[
                            column("day", text("lucenesuite.client.reports.trend.day")),
                            column("value", metric.caption),
                            column("average", text("lucenesuite.client.reports.trend.average")),
                            column("final", text("lucenesuite.client.reports.trend.final")),
                          ]}
                          rows={result.days
                            .map((day, i) => ({ day, i }))
                            .reverse()
                            .slice((trendPage - 1) * TREND_PAGE, trendPage * TREND_PAGE)
                            .map(
                              ({ day, i }): TableRow => ({
                                identifier: i,
                                disabled: false,
                                cells: [
                                  cell(dayLabel(day.day, locale), "day"),
                                  cell(format(values[i]), "value"),
                                  cell(format(rolling[i]), "average"),
                                  cell(day.isComplete ? text("lucenesuite.client.reports.trend.final.yes") : text("lucenesuite.client.reports.trend.final.notyet"), "final"),
                                ],
                              }),
                            )}
                        />
                        {result.days.length > TREND_PAGE && (
                          <Pagination selectedPage={trendPage} totalPages={Math.ceil(result.days.length / TREND_PAGE)} onPageChange={setTrendPage} />
                        )}
                      </Stack>
                      )}
                    >
                      <TrendChart
                        points={result.days.map((day, i) => ({ day: day.day, label: dayLabel(day.day, locale, true), value: values[i], average: rolling[i], partial: !day.isComplete }))}
                        fractional={metric.kind !== "count"}
                        summary={trendSummary(metric.caption, rangeLabel(range, locale), format(facts.value), facts.peak ? { day: dayLabel(facts.peak.day, locale), value: format(facts.peak.value) } : null, notFinal)}
                        valueLabel={metric.caption}
                        averageLabel={text("lucenesuite.client.reports.trend.rollingaverage")}
                        partialLabel={text("lucenesuite.client.reports.trend.notfinalyet")}
                        formatValue={(v) => format(v)}
                      />
                    </ReportTile>
                  </div>
                  <div style={place(1, "20rem")}>
                    <SearchFunnel totals={current} fileName={csvName("funnel")} />
                  </div>
                </div>
                <ReportTile title={text("lucenesuite.client.reports.attention.title")}>
                  <NeedsAttention
                    range={scope}
                    bucketBounds={bounds}
                    {...actions}
                  />
                </ReportTile>
                <QueryTable
                  range={scope}
                  sort={sort}
                  page={page}
                  pageSize={pageSize}
                  onSortChange={(next) => {
                    setSort(next);
                    setPage(1);
                    setViewFrom(null);
                  }}
                  viewFrom={viewFrom}
                  onPageChange={setPage}
                  onPageSizeChange={(next) => {
                    setPageSize(next);
                    setPage(1);
                  }}
                  bucketBounds={bounds}
                  canManageRules={props.canManageRules}
                  canManageSynonyms={props.canManageSynonyms}
                  queryTesterPath={props.queryTesterPath}
                  ruleCreatePath={props.ruleCreatePath}
                  synonymCreatePath={props.synonymCreatePath}
                  suggestionCreatePath={props.suggestionCreatePath}
                  indexSettingsPath={props.indexSettingsPath}
                  didYouMeanOff={props.didYouMeanOff}
                  onBlock={block}
                  language={actions.language}
                />
                <div style={ROW}>
                  <div style={place(1, "22rem")}>
                    <ReportTile
                      title={text("lucenesuite.client.reports.responsetime")}
                      description={text("lucenesuite.client.reports.latency.description", { range: rangeLabel(range, locale) })}
                      onExport={() =>
                        downloadCsv(csvName("response-time"), [
                          [text("lucenesuite.client.reports.responsetime"), text("lucenesuite.client.reports.metric.searches")],
                          ...bucketLabels(bounds, locale).map((label, i) => [label, result.latency.buckets[i] ?? 0]),
                        ])
                      }
                      table={() => (
                        <Table
                          columns={[column("bucket", text("lucenesuite.client.reports.responsetime")), column("searches", text("lucenesuite.client.reports.metric.searches"))]}
                          rows={bucketLabels(bounds, locale).map(
                            (label, i): TableRow => ({
                              identifier: i,
                              disabled: false,
                              cells: [cell(label, "bucket"), cell(formatCount(result.latency.buckets[i] ?? 0, locale), "searches")],
                            }),
                          )}
                        />
                      )}
                    >
                      <Stack spacing={Spacing.L}>
                        <div style={{ display: "grid", gridTemplateColumns: "repeat(3, minmax(0, 1fr))", gap: Spacing.S }}>
                          <StatCard caption={text("lucenesuite.client.reports.median")} value={percentileLabel(result.latency.p50, bounds, locale)} description={text("lucenesuite.client.reports.median.description")} />
                          <StatCard caption="p95" value={percentileLabel(result.latency.p95, bounds, locale)} description={text("lucenesuite.client.reports.p95.description")} />
                          <StatCard caption="p99" value={percentileLabel(result.latency.p99, bounds, locale)} description={text("lucenesuite.client.reports.p99.description")} />
                        </div>
                        <BarChart
                          bars={bucketLabels(bounds, locale).map((label, i) => ({ label, value: result.latency.buckets[i] ?? 0 }))}
                          summary={text("lucenesuite.client.reports.latency.summary", {
                            median: percentileLabel(result.latency.p50, bounds, locale),
                            p95: percentileLabel(result.latency.p95, bounds, locale),
                          })}
                          valueLabel={text("lucenesuite.client.reports.metric.searches")}
                          formatValue={(value) => formatCount(value, locale)}
                        />
                      </Stack>
                    </ReportTile>
                  </div>
                  <div style={place(2, "42rem")}>
                    <TopItems range={scope} canManageRules={props.canManageRules} ruleCreatePath={props.ruleCreatePath} />
                  </div>
                </div>
                <SidePanel
                  headline={text("lucenesuite.client.reports.breakdown.title", { metric: metric.caption })}
                  size={SidePanelSize.Stackable}
                  isVisible={panel === "breakdown"}
                  tooltips={{ close: text("lucenesuite.client.common.close") }}
                  onClose={closePanel}
                >
                  {panel === "breakdown" && (
                    <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
                      <Stack spacing={Spacing.XL}>
                        <Stack spacing={Spacing.M}>
                          <SectionTitle eyebrow={text("lucenesuite.client.reports.breakdown.glance")} title={rangeLabel(range, locale)} level={3} size={HeadlineSize.S} />
                          <Fact
                            label={metric.kind === "count" ? text("lucenesuite.client.reports.breakdown.total") : text("lucenesuite.client.reports.breakdown.period")}
                            value={format(facts.value)}
                            detail={metric.definition}
                          />
                          <Fact
                            label={text("lucenesuite.client.reports.breakdown.previous")}
                            value={format(facts.previous)}
                            detail={<DeltaText text={formatMetricDelta(metric, facts.value, facts.previous, partial, facts.delta, locale)} tone={facts.tone} />}
                          />
                          <Fact
                            label={text("lucenesuite.client.reports.breakdown.average")}
                            value={format(facts.dailyAverage)}
                            detail={
                              metric.kind === "count"
                                ? text("lucenesuite.client.reports.breakdown.alldays", { count: facts.totalDays })
                                : text("lucenesuite.client.reports.breakdown.searchdays")
                            }
                          />
                        </Stack>
                        <Stack spacing={Spacing.M}>
                          <SectionTitle
                            eyebrow={text("lucenesuite.client.reports.breakdown.extremes")}
                            title={text("lucenesuite.client.reports.breakdown.finalonly")}
                            level={3}
                            size={HeadlineSize.S}
                          />
                          <Fact
                            label={text("lucenesuite.client.reports.breakdown.highest")}
                            value={format(facts.peak?.value ?? null)}
                            detail={facts.peak ? dayLabel(facts.peak.day, locale) : text("lucenesuite.client.reports.breakdown.nofinalday")}
                          />
                          <Fact
                            label={text("lucenesuite.client.reports.breakdown.lowest")}
                            value={format(facts.lowest?.value ?? null)}
                            detail={facts.lowest ? dayLabel(facts.lowest.day, locale) : text("lucenesuite.client.reports.breakdown.nofinalday")}
                          />
                        </Stack>
                        <div
                          style={{
                            background: "var(--color-info-background-low-emphasis)",
                            border: `${Spacing.Micro} dashed var(--color-background-selected)`,
                            borderRadius: BorderRadius.RadiusM,
                            padding: Spacing.L,
                          }}
                        >
                          <Stack spacing={Spacing.S}>
                            <SectionTitle
                              eyebrow={text("lucenesuite.client.reports.breakdown.patterns")}
                              title={text("lucenesuite.client.reports.breakdown.standsout")}
                              level={3}
                              size={HeadlineSize.S}
                            />
                            <TextWithLabel
                              label={text("lucenesuite.client.reports.breakdown.activedays")}
                              value={text("lucenesuite.client.reports.breakdown.activedays.value", { active: facts.activeDays, total: facts.totalDays })}
                            />
                            <TextWithLabel
                              label={text("lucenesuite.client.reports.breakdown.latest")}
                              value={
                                facts.latest
                                  ? text("lucenesuite.client.reports.breakdown.latest.value", {
                                      value: format(facts.latest.value),
                                      average: format(facts.latest.average),
                                      day: dayLabel(facts.latest.day, locale),
                                    })
                                  : text("lucenesuite.client.reports.breakdown.nofinalday")
                              }
                            />
                            <TextWithLabel label={text("lucenesuite.client.reports.breakdown.noresults")} value={formatRate(facts.noResultShare, locale)} />
                          </Stack>
                        </div>
                      </Stack>
                    </div>
                  )}
                </SidePanel>
              </>
            )}
          </Stale.Provider>
          </PageBusy.Provider>
        )}
        {props.aiReview && (
          <AiReviewPanel
            isVisible={panel === "aiReview"}
            onClose={closePanel}
            scope={scope}
            rangeText={rangeLabel(range, locale)}
            segmentText={chosenSegment ? segmentLabel(chosenSegment) : null}
            actions={actions}
            onBlock={block}
          />
        )}
        <FiltersPanel choices={choices} draft={draft} locale={locale} onChange={setDraft} onClose={closeFilters} />
      </Stack>
      {hasFilters && <FilterButton count={appliedFilters(filters, choices).length} buttonRef={filterButton} onClick={() => setDraft(filters)} />}
    </div>
  );
};
