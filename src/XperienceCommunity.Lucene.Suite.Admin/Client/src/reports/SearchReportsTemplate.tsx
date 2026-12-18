import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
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
  Card,
  CellType,
  ColumnContentType,
  DateTimeRangeInput,
  FormItemWrapper,
  Headline,
  HeadlineSize,
  Icon,
  MenuItem,
  NameToggleButtons,
  NotificationBarAlert,
  NotificationBarInfo,
  Pagination,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
  Switch,
  SwitchSize,
  Table,
  TextWithLabel,
  Tooltip,
  TooltipPlacement,
  type StringCell,
  type TableColumn,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { returnFocus } from "../query-tester/focus.ts";
import {
  ALL_LANGUAGES,
  ALL_SEARCHES,
  ALL_SEGMENTS,
  CUSTOM,
  NO_LANGUAGE,
  METRICS,
  PAGE_SEARCHES,
  PRESETS,
  addDays,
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
  languageFromValue,
  languageValue,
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
  segmentSince,
  series,
  shiftRange,
  sourceFromValue,
  sourceValue,
  trendSummary,
  toDay,
  toPickerDate,
  valueOf,
  type DayRange,
  type KpiDay,
  type KpiTotals,
  type Language,
  type LanguageChoice,
  type Metric,
  type Percentile,
  type ReportScope,
  type SegmentChoice,
  type Source,
} from "./report.ts";
import { ACCENT, BORDER, DeltaText, Eyebrow, SectionTitle, TONE_COLOR, focusOnMount, visuallyHidden } from "./dashboard.tsx";
import { BarChart } from "./TrendChart.tsx";
import { LoadFailed, Loading, PageBusy, Sparkline, Stale } from "./patterns.tsx";
import { indexFromPath, loadReportState, saveReportState } from "./handoff.ts";
import { AllInsights, NeedsAttention, type ActionProps } from "./NeedsAttention.tsx";
import { AiReviewPanel } from "./AiReviewPanel.tsx";
import type { InsightsResult } from "./insights.ts";
import { QueryTable, SORTS } from "./QueryTable.tsx";
import { TopItems } from "./TopItems.tsx";
import { SearchFunnel } from "./SearchFunnel.tsx";
import { pageStyle } from "../layout.ts";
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
const TILE_GRID = `repeat(auto-fill, minmax(max(9.5rem, calc((100% - 3 * ${Spacing.S}) / 4)), 1fr))`;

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
 * A compact KPI tile; selecting it charts the metric. A metric's detail line, when it has one, replaces the delta.
 * The definition is the tile's description for screen readers and a tooltip on the info icon, shown while the icon is
 * hovered or the tile has keyboard focus; the icon itself is decorative, so the button holds no second control.
 */
const MetricTile = ({ metric, selected, result, note, onSelect }: { metric: Metric; selected: boolean; result: ReportResult; note: string | null; onSelect: () => void }) => {
  const { uiLocale: locale } = useGlobalization();
  const value = valueOf(metric, result.current);
  const previous = valueOf(metric, result.previous);
  const delta = deltaOf(metric, value, previous, result.previousIsPartial);
  const tone = deltaTone(metric, delta);
  const detail = metric.detail?.(result.current, locale) ?? null;
  // The definition describes the tile instead of naming it, so the name stays caption, value and change.
  const descriptionId = useId();
  const [hovered, setHovered] = useState(false);
  const [keyboardFocus, setKeyboardFocus] = useState(false);
  return (
    <>
    <button
      type="button"
      aria-pressed={selected}
      aria-describedby={descriptionId}
      onClick={onSelect}
      onFocus={(e) => setKeyboardFocus(e.currentTarget.matches(":focus-visible"))}
      onBlur={() => setKeyboardFocus(false)}
      style={{
        display: "flex",
        flexDirection: "column",
        gap: Spacing.XXS,
        textAlign: "left",
        padding: Spacing.M,
        borderRadius: BorderRadius.RadiusM,
        border: selected ? `${Spacing.Micro} solid transparent` : BORDER,
        background: selected ? ACCENT : "var(--color-paper-background)",
        color: selected ? "var(--color-text-default-on-dark)" : "var(--color-text-default-on-light)",
        font: "inherit",
        cursor: "pointer",
      }}
    >
      <span style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: Spacing.XS }}>
        <Eyebrow color={selected ? "inherit" : undefined}>{metric.caption}</Eyebrow>
        <Tooltip tooltipText={metric.definition} placement={TooltipPlacement.Top} visible={hovered || keyboardFocus}>
          <span aria-hidden="true" style={{ display: "flex", flexShrink: 0 }} onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
            <Icon name="xp-i-circle" />
          </span>
        </Tooltip>
      </span>
      {/* Wraps on a narrow tile; the sparkline then stays at the right. */}
      <span style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-end", justifyContent: "space-between", gap: Spacing.S }}>
        <span style={{ display: "flex", flexDirection: "column", minWidth: 0 }}>
          <span style={{ fontSize: "x-large", fontWeight: 700, fontVariantNumeric: "tabular-nums" }}>{formatMetric(metric, value, locale)}</span>
          <span style={{ fontSize: "smaller" }}>
            {detail !== null ? (
              <span style={{ color: selected ? "inherit" : "var(--color-text-low-emphasis)" }}>{detail}</span>
            ) : (
              <DeltaText text={formatMetricDelta(metric, value, previous, result.previousIsPartial, delta, locale)} tone={tone} onAccent={selected} />
            )}
          </span>
        </span>
        <span style={{ marginLeft: "auto" }}>
          <Sparkline values={series(result.days, metric)} color={selected ? "var(--color-text-default-on-dark)" : TONE_COLOR[tone]} />
        </span>
      </span>
      {note && <span style={{ fontSize: "smaller", color: selected ? "inherit" : "var(--color-text-low-emphasis)" }}>{note}</span>}
    </button>
    <span id={descriptionId} style={visuallyHidden}>
      {metric.definition}
    </span>
    </>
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
    <span style={{ fontSize: "x-large", fontWeight: 700, color: "var(--color-text-default-on-light)" }}>{value}</span>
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
  // A saved endpoint that no longer has searches in the retention window falls back to All searches.
  const [source, setSource] = useState<Source>(() => offeredSource(saved?.source, props.endpoints));
  // Kept like the source: a saved language no longer recorded in the retention window falls back to All languages.
  const [language, setLanguage] = useState<Language>(() => offeredLanguage(saved?.language, props.languages, props.hasSearchesWithoutLanguage));
  // Kept like the source: a saved segment that was deleted falls back to All searches.
  const [segment, setSegment] = useState(() => offeredSegment(saved?.segment, props.segments));
  // One object per range, source, language and segment: the report's sections reload when it changes.
  const scope = useMemo<ReportScope>(() => ({ ...range, source, language, segment }), [range, source, language, segment]);
  // The caption of the tile that switched Search terms to its view, until the view is changed another way.
  const [viewFrom, setViewFrom] = useState<string | null>(null);
  const [result, setResult] = useState<ReportResult>();
  const [error, setError] = useState<string>();
  const [failed, setFailed] = useState(false);
  const [inProgress, setInProgress] = useState(false);
  const [trendTable, setTrendTable] = useState(false);
  const [trendPage, setTrendPage] = useState(1);
  const [latencyTable, setLatencyTable] = useState(false);
  const [panel, setPanel] = useState<"breakdown" | "latency" | "insights" | "aiReview">();
  const [insightResult, setInsightResult] = useState<InsightsResult>();
  // A ref, not state: re-rendering the table while a request runs would remount the pressed button and drop focus.
  const blocking = useRef(false);
  const [blockError, setBlockError] = useState<string>();
  const [blockNotice, setBlockNotice] = useState<BlockNotice>();
  const [undoing, setUndoing] = useState(false);
  const breakdownButton = useRef<HTMLButtonElement>(null);
  const latencyButton = useRef<HTMLButtonElement>(null);
  const insightsButton = useRef<HTMLButtonElement>(null);
  const aiReviewButton = useRef<HTMLButtonElement>(null);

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
    saveReportState(index, { from: range.from, to: range.to, preset, sort, page, metric: metric.id, pageSize, source, language, segment });
  }, [index, range, preset, sort, page, metric, pageSize, source, language, segment]);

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

  const chooseCustom = (value: { from: Date; to: Date } | null) => {
    if (!value) {
      return;
    }
    const picked = { from: toDay(value.from), to: toDay(value.to) };
    if (isAllowed(picked, today, maxDays)) {
      setRange(picked);
      setPage(1);
    }
  };

  const chooseSource = (value: string | undefined) => {
    if (value) {
      setSource(sourceFromValue(value));
      setPage(1);
    }
  };

  const chooseLanguage = (value: string | undefined) => {
    if (value) {
      setLanguage(languageFromValue(value));
      setPage(1);
    }
  };

  const chooseSegment = (value: string | undefined) => {
    if (value) {
      setSegment(value);
      setPage(1);
    }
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
    const opener = panel === "latency" ? latencyButton : panel === "insights" ? insightsButton : panel === "aiReview" ? aiReviewButton : breakdownButton;
    setPanel(undefined);
    returnFocus(() => opener.current);
  };

  const minDay = addDays(today, 1 - maxDays);
  const chosenSegment = props.segments.find((choice) => String(choice.id) === segment);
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
  const actions: ActionProps = {
    canManageRules: props.canManageRules,
    canManageSynonyms: props.canManageSynonyms,
    queryTesterPath: props.queryTesterPath,
    ruleCreatePath: props.ruleCreatePath,
    synonymCreatePath: props.synonymCreatePath,
    onBlock: block,
    // Open in query tester searches the language the report is filtered to; the query tester checks it against the index's languages.
    language: language.kind === "language" ? language.name : undefined,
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
    <div style={pageStyle}>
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
          {/* The filters align to the top, so their labels stay on one line when one of them shows explanation text below it. */}
          <div style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-start", gap: Spacing.M }}>
            {props.endpoints.length > 0 && (
              <div style={{ minWidth: "14rem" }}>
                <Select label={text("lucenesuite.client.reports.source")} value={sourceValue(source)} onChange={chooseSource}>
                  <MenuItem primaryLabel={text("lucenesuite.client.reports.source.all")} value={sourceValue(ALL_SEARCHES)} selected={source.kind === "all"} />
                  <MenuItem primaryLabel={text("lucenesuite.client.reports.source.pages")} value={sourceValue(PAGE_SEARCHES)} selected={source.kind === "pages"} />
                  {props.endpoints.map((endpoint) => (
                    <MenuItem
                      key={endpoint}
                      primaryLabel={endpoint}
                      value={sourceValue({ kind: "endpoint", endpoint })}
                      selected={source.kind === "endpoint" && source.endpoint === endpoint}
                    />
                  ))}
                </Select>
              </div>
            )}
            {props.segments.length > 0 && (
              <div style={{ minWidth: "14rem" }}>
                <Select
                  label={text("lucenesuite.client.reports.segment")}
                  value={segment}
                  onChange={chooseSegment}
                  explanationText={segmentSince(chosenSegment, locale) ?? undefined}
                >
                  <MenuItem primaryLabel={text("lucenesuite.client.reports.segment.all")} value={ALL_SEGMENTS} selected={segment === ALL_SEGMENTS} />
                  {props.segments.map((choice) => (
                    <MenuItem key={choice.id} primaryLabel={segmentLabel(choice)} value={String(choice.id)} selected={segment === String(choice.id)} />
                  ))}
                </Select>
              </div>
            )}
            {offersLanguages(props.languages, props.hasSearchesWithoutLanguage) && (
              <div style={{ minWidth: "14rem" }}>
                <Select label={text("lucenesuite.client.common.language")} value={languageValue(language)} onChange={chooseLanguage}>
                  <MenuItem primaryLabel={text("lucenesuite.client.common.language.all")} value={languageValue(ALL_LANGUAGES)} selected={language.kind === "all"} />
                  {props.languages.map((choice) => (
                    <MenuItem
                      key={choice.name}
                      primaryLabel={choice.displayName}
                      value={languageValue({ kind: "language", name: choice.name })}
                      selected={language.kind === "language" && language.name === choice.name}
                    />
                  ))}
                  {props.hasSearchesWithoutLanguage && (
                    <MenuItem primaryLabel={text("lucenesuite.client.reports.language.none")} value={languageValue(NO_LANGUAGE)} selected={language.kind === "none"} />
                  )}
                </Select>
              </div>
            )}
          </div>
          {inProgress && result !== undefined && <Loading label={text("lucenesuite.client.reports.loading")} />}
          {props.aiReview && (
            <Button
              label={text("lucenesuite.client.aireview.open")}
              icon="xp-magic-edit"
              color={ButtonColor.Secondary}
              buttonRef={aiReviewButton}
              onClick={() => setPanel("aiReview")}
            />
          )}
        </div>
        {preset === CUSTOM && (
          <FormItemWrapper label={text("lucenesuite.client.reports.customrange")}>
            <DateTimeRangeInput
              value={{ from: toPickerDate(range.from), to: toPickerDate(range.to) }}
              minDate={toPickerDate(minDay)}
              maxDate={toPickerDate(today)}
              onChange={chooseCustom}
            />
          </FormItemWrapper>
        )}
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
                <Card
                  headline={<SectionTitle title={text("lucenesuite.client.reports.keymetrics")} />}
                  description={text("lucenesuite.client.reports.keymetrics.description")}
                >
                  <div style={{ display: "grid", gridTemplateColumns: TILE_GRID, columnGap: Spacing.S, rowGap: Spacing.XS }}>
                    <MetricGroup label={text("lucenesuite.client.reports.volume")} name={text("lucenesuite.client.reports.volume.group")} metrics={VOLUME}>
                      {tile}
                    </MetricGroup>
                    <MetricGroup label={text("lucenesuite.client.reports.quality")} name={text("lucenesuite.client.reports.quality.group")} metrics={QUALITY}>
                      {tile}
                    </MetricGroup>
                  </div>
                </Card>
                <Card
                  headline={<SectionTitle eyebrow={text("lucenesuite.client.reports.trend")} title={text("lucenesuite.client.reports.trend.title", { metric: metric.caption })} />}
                  description={metric.definition}
                >
                  <Stack spacing={Spacing.L}>
                    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", justifyContent: "space-between", gap: Spacing.M }}>
                      <Switch label={text("lucenesuite.client.reports.showastable")} size={SwitchSize.M} value={trendTable} onChange={setTrendTable} />
                      <Button
                        label={text("lucenesuite.client.reports.showbreakdown")}
                        icon="xp-list"
                        size={ButtonSize.S}
                        color={ButtonColor.Secondary}
                        buttonRef={breakdownButton}
                        aria-label={metric.breakdown}
                        onClick={() => setPanel("breakdown")}
                      />
                    </div>
                    {trendTable ? (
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
                    ) : (
                      <BarChart
                        bars={result.days.map((day, i) => ({ label: dayLabel(day.day, locale, true), value: values[i] ?? 0, muted: !day.isComplete }))}
                        line={rolling}
                        lineLabel={text("lucenesuite.client.reports.trend.rollingaverage")}
                        fractional={metric.kind !== "count"}
                        summary={trendSummary(metric.caption, rangeLabel(range, locale), format(facts.value), facts.peak ? { day: dayLabel(facts.peak.day, locale), value: format(facts.peak.value) } : null, notFinal)}
                        valueLabel={metric.caption}
                        mutedLabel={text("lucenesuite.client.reports.trend.notfinalyet")}
                        formatValue={(v) => format(v)}
                      />
                    )}
                  </Stack>
                </Card>
                <SearchFunnel totals={current} />
                <Card headline={<SectionTitle eyebrow={text("lucenesuite.client.reports.attention")} title={text("lucenesuite.client.reports.attention.title")} />}>
                  <NeedsAttention
                    range={scope}
                    bucketBounds={bounds}
                    insights={insightResult}
                    onInsights={setInsightResult}
                    onShowAll={() => setPanel("insights")}
                    showAllButton={insightsButton}
                    {...actions}
                  />
                </Card>
                <Card
                  headline={<SectionTitle eyebrow={text("lucenesuite.client.reports.performance")} title={text("lucenesuite.client.reports.responsetime")} />}
                  footer={
                    <Button
                      label={text("lucenesuite.client.reports.responsetime.details")}
                      icon="xp-graph"
                      size={ButtonSize.S}
                      color={ButtonColor.Tertiary}
                      buttonRef={latencyButton}
                      onClick={() => setPanel("latency")}
                    />
                  }
                >
                  <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.XL }}>
                    <TextWithLabel label={text("lucenesuite.client.reports.median")} value={percentileLabel(result.latency.p50, bounds, locale)} />
                    <TextWithLabel label="p95" value={percentileLabel(result.latency.p95, bounds, locale)} />
                    <TextWithLabel label="p99" value={percentileLabel(result.latency.p99, bounds, locale)} />
                  </div>
                </Card>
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
                <TopItems range={scope} canManageRules={props.canManageRules} ruleCreatePath={props.ruleCreatePath} />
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
                <SidePanel
                  headline={text("lucenesuite.client.reports.responsetime")}
                  size={SidePanelSize.Stackable}
                  isVisible={panel === "latency"}
                  tooltips={{ close: text("lucenesuite.client.common.close") }}
                  onClose={closePanel}
                >
                  {panel === "latency" && (
                    <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
                      <Stack spacing={Spacing.M}>
                        <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.reports.latency.description", { range: rangeLabel(range, locale) })}</span>
                        <Switch label={text("lucenesuite.client.reports.showastable")} size={SwitchSize.M} value={latencyTable} onChange={setLatencyTable} />
                        {latencyTable ? (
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
                        ) : (
                          <BarChart
                            bars={bucketLabels(bounds, locale).map((label, i) => ({ label, value: result.latency.buckets[i] ?? 0 }))}
                            summary={text("lucenesuite.client.reports.latency.summary", {
                              median: percentileLabel(result.latency.p50, bounds, locale),
                              p95: percentileLabel(result.latency.p95, bounds, locale),
                            })}
                            valueLabel={text("lucenesuite.client.reports.metric.searches")}
                            formatValue={(value) => formatCount(value, locale)}
                          />
                        )}
                      </Stack>
                    </div>
                  )}
                </SidePanel>
                <SidePanel
                  headline={text("lucenesuite.client.reports.allinsights")}
                  size={SidePanelSize.Stackable}
                  isVisible={panel === "insights"}
                  tooltips={{ close: text("lucenesuite.client.common.close") }}
                  onClose={closePanel}
                >
                  {panel === "insights" && insightResult && (
                    <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
                      <AllInsights result={insightResult} bounds={bounds} actions={actions} />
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
      </Stack>
    </div>
  );
};
