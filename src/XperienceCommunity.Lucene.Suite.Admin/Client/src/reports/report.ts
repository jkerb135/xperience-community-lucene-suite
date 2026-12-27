// Report days are UTC calendar days kept as "yyyy-MM-dd" strings end to end: never parsed with the Date
// constructor and never produced with toISOString on a local Date, so no time zone can shift them.

import { formatCount, text } from "../text.ts";

export type Day = string;

export interface DayRange {
  readonly from: Day;
  readonly to: Day;
}

/** Which searches a report counts: every search, the page searches, or one endpoint's (mirrors the server's SearchReportsSource). */
export interface Source {
  readonly kind: "all" | "pages" | "endpoint";
  readonly endpoint?: string;
}

/**
 * Which searches a report counts by content language: every search, the searches recorded without a language, or one language's
 * (mirrors the server's SearchReportsLanguage).
 */
export interface Language {
  readonly kind: "all" | "none" | "language";
  readonly name?: string;
}

/** A content language the page offers: its code name and the name shown (mirrors the server's SearchLanguageChoice). */
export interface LanguageChoice {
  readonly name: string;
  readonly displayName: string;
}

/** A report segment the page offers: its ID, name and dates only (mirrors the server's SearchReportsSegmentChoice). */
export interface SegmentChoice {
  readonly id: number;
  readonly name: string;
  readonly enabled: boolean;
  /** The UTC day the segment started counting searches; null when it was never enabled. */
  readonly recordedSince: Day | null;
}

/**
 * A day range and the source, language and segment of the searches counted in it: the arguments every report command takes. The segment is
 * its ID as text, "0" for all searches.
 */
export interface ReportScope extends DayRange {
  readonly source: Source;
  readonly language: Language;
  readonly segment: string;
}

/** The segment choice that counts all searches. */
export const ALL_SEGMENTS = "0";

/** The segment to show for a requested or saved one: All searches unless its ID is still among the segments, or the saved value is malformed. */
export const offeredSegment = (requested: unknown, segments: readonly SegmentChoice[]): string =>
  typeof requested === "string" && segments.some((segment) => String(segment.id) === requested) ? requested : ALL_SEGMENTS;

/** The name a segment choice shows; a disabled segment is marked off, and still chosen for its history. */
export const segmentLabel = (segment: SegmentChoice): string =>
  segment.enabled ? segment.name : text("lucenesuite.client.reports.segment.off", { name: segment.name });

/** The text under the Segment choice: when the chosen segment started counting, or that it never did; null for All searches. */
export const segmentSince = (segment: SegmentChoice | undefined, locale: string | undefined): string | null =>
  segment === undefined
    ? null
    : segment.recordedSince === null
      ? text("lucenesuite.client.reports.segment.never")
      : text("lucenesuite.client.reports.segment.since", { day: dayLabel(segment.recordedSince, locale) });

/** The note shown when the range starts before the chosen segment started counting: days before then have no segment data; else null. */
export const segmentGapNote = (segment: SegmentChoice | undefined, range: DayRange, locale: string | undefined): string | null =>
  segment?.recordedSince != null && range.from < segment.recordedSince
    ? text("lucenesuite.client.reports.segment.gap", { day: dayLabel(segment.recordedSince, locale) })
    : null;

export const ALL_SEARCHES: Source = { kind: "all" };

export const PAGE_SEARCHES: Source = { kind: "pages" };

const ENDPOINT_PREFIX = "endpoint:";

/** The Select value of a source; an endpoint's is prefixed, so an endpoint named "pages" is never the Page searches choice. */
export const sourceValue = (source: Source): string => (source.kind === "endpoint" ? `${ENDPOINT_PREFIX}${source.endpoint}` : source.kind);

/** The source a Select value names. */
export const sourceFromValue = (value: string): Source =>
  value === PAGE_SEARCHES.kind ? PAGE_SEARCHES : value.startsWith(ENDPOINT_PREFIX) ? { kind: "endpoint", endpoint: value.slice(ENDPOINT_PREFIX.length) } : ALL_SEARCHES;

/**
 * The source to show for a requested or saved one: All searches when the index has no endpoint searches (the choice is hidden), the endpoint is no
 * longer among them, or the saved value is malformed. An endpoint matches ignoring case and takes the listed spelling.
 */
export const offeredSource = (requested: unknown, endpoints: readonly string[]): Source => {
  if (endpoints.length === 0 || typeof requested !== "object" || requested === null) {
    return ALL_SEARCHES;
  }
  const { kind, endpoint } = requested as Partial<Source>;
  if (kind === PAGE_SEARCHES.kind) {
    return PAGE_SEARCHES;
  }
  const listed = kind === "endpoint" && typeof endpoint === "string" ? endpoints.find((name) => name.toLowerCase() === endpoint.toLowerCase()) : undefined;
  return listed === undefined ? ALL_SEARCHES : { kind: "endpoint", endpoint: listed };
};

export const ALL_LANGUAGES: Language = { kind: "all" };

export const NO_LANGUAGE: Language = { kind: "none" };

const LANGUAGE_PREFIX = "language:";

/** The hint under a search's Language choice, whose default searches every language at once. */
export const languageHint = (): string => text("lucenesuite.client.common.languagehint");

/** The Select value of a language choice; a language's is prefixed, so a language named "none" is never the No language recorded choice. */
export const languageValue = (language: Language): string => (language.kind === "language" ? `${LANGUAGE_PREFIX}${language.name}` : language.kind);

/** The language choice a Select value names. */
export const languageFromValue = (value: string): Language =>
  value === NO_LANGUAGE.kind ? NO_LANGUAGE : value.startsWith(LANGUAGE_PREFIX) ? { kind: "language", name: value.slice(LANGUAGE_PREFIX.length) } : ALL_LANGUAGES;

/**
 * Whether the page offers a language choice: only when the recorded searches split into more than one choice, counting the searches
 * recorded without a language as a choice of their own.
 * @param languages The languages with recorded searches.
 * @param hasNone Whether searches recorded without a language exist.
 */
export const offersLanguages = (languages: readonly LanguageChoice[], hasNone: boolean): boolean => languages.length + (hasNone ? 1 : 0) > 1;

/**
 * The language to show for a requested or saved one: All languages when the choice is hidden, the language is no longer recorded, No language recorded
 * is no longer a choice, or the saved value is malformed. A language matches ignoring case and takes the listed spelling.
 */
export const offeredLanguage = (requested: unknown, languages: readonly LanguageChoice[], hasNone: boolean): Language => {
  if (!offersLanguages(languages, hasNone) || typeof requested !== "object" || requested === null) {
    return ALL_LANGUAGES;
  }
  const { kind, name } = requested as Partial<Language>;
  if (kind === NO_LANGUAGE.kind) {
    return hasNone ? NO_LANGUAGE : ALL_LANGUAGES;
  }
  const listed = kind === "language" && typeof name === "string" ? languages.find((choice) => choice.name.toLowerCase() === name.toLowerCase()) : undefined;
  return listed === undefined ? ALL_LANGUAGES : { kind: "language", name: listed.name };
};

export const PRESETS = [
  {
    id: "7",
    get label() {
      return text("lucenesuite.client.reports.preset.days", { count: 7 });
    },
    days: 7,
  },
  {
    id: "30",
    get label() {
      return text("lucenesuite.client.reports.preset.days", { count: 30 });
    },
    days: 30,
  },
  {
    id: "90",
    get label() {
      return text("lucenesuite.client.reports.preset.days", { count: 90 });
    },
    days: 90,
  },
  {
    id: "365",
    get label() {
      return text("lucenesuite.client.reports.preset.months", { count: 12 });
    },
    days: 365,
  },
] as const;

export const CUSTOM = "custom";

const DAY_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;
const MS_PER_DAY = 86_400_000;

const utcMs = (day: Day): number | null => {
  const match = DAY_PATTERN.exec(day);
  if (!match) {
    return null;
  }
  const [y, m, d] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const ms = Date.UTC(y, m - 1, d);
  const check = new Date(ms);
  return check.getUTCFullYear() === y && check.getUTCMonth() === m - 1 && check.getUTCDate() === d ? ms : null;
};

const fromUtcMs = (ms: number): Day => {
  const date = new Date(ms);
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}`;
};

const pad = (n: number) => String(n).padStart(2, "0");

export const isDay = (value: string | null | undefined): value is Day => value != null && utcMs(value) !== null;

export const addDays = (day: Day, days: number): Day => fromUtcMs(utcMs(day)! + days * MS_PER_DAY);

/** Inclusive number of days in the range. */
export const lengthOf = ({ from, to }: DayRange): number => Math.round((utcMs(to)! - utcMs(from)!) / MS_PER_DAY) + 1;

/** A preset's range: the last N complete days ending yesterday, capped at maxDays. */
export const presetRange = (days: number, today: Day, maxDays: number): DayRange => {
  const to = addDays(today, -1);
  return { from: addDays(to, 1 - Math.min(days, maxDays)), to };
};

export const defaultRange = (today: Day, maxDays: number): DayRange => presetRange(30, today, maxDays);

export const previousRange = (range: DayRange): DayRange => {
  const days = lengthOf(range);
  return { from: addDays(range.from, -days), to: addDays(range.from, -1) };
};

/** A range the server accepts: valid days, from ≤ to ≤ today, at most maxDays long. */
export const isAllowed = (range: DayRange, today: Day, maxDays: number): boolean =>
  isDay(range.from) && isDay(range.to) && range.from <= range.to && range.to <= today && lengthOf(range) <= maxDays;

/** Why the server would refuse a range, as text for the user; null when it accepts the range. */
export const rangeProblem = (range: DayRange, today: Day, maxDays: number): string | null =>
  isAllowed(range, today, maxDays)
    ? null
    : range.from > range.to
      ? text("lucenesuite.client.reports.customrange.order")
      : range.to > today
        ? text("lucenesuite.client.reports.customrange.future")
        : text("lucenesuite.client.reports.customrange.long", { count: maxDays });

/** The preset a range equals, or CUSTOM. */
export const presetOf = (range: DayRange, today: Day, maxDays: number): string =>
  PRESETS.find((p) => {
    const candidate = presetRange(p.days, today, maxDays);
    return candidate.from === range.from && candidate.to === range.to;
  })?.id ?? CUSTOM;

/** The calendar day a picker shows for a Date (local fields: the picker works in local time). */
export const toDay = (date: Date): Day => `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;

/** Local midnight of a day, for the picker's value. */
export const toPickerDate = (day: Day): Date => {
  const ms = utcMs(day)!;
  const utc = new Date(ms);
  return new Date(utc.getUTCFullYear(), utc.getUTCMonth(), utc.getUTCDate());
};

/** A report day as the admin locale writes it, read in UTC so the day never shifts; `short` leaves out the year. */
export const dayLabel = (day: Day, locale: string | undefined, short = false): string =>
  new Intl.DateTimeFormat(locale, short ? { timeZone: "UTC", day: "numeric", month: "short" } : { timeZone: "UTC", day: "numeric", month: "short", year: "numeric" }).format(
    utcMs(day)!,
  );

/** A date range as "from – to" in the admin locale. */
export const rangeLabel = (range: DayRange, locale: string | undefined): string =>
  text("lucenesuite.client.reports.daterange", { from: dayLabel(range.from, locale), to: dayLabel(range.to, locale) });

export const DASH = "—";

const MINUS = "−";

const signed = (value: number, text: string) => (value > 0 ? `+${text}` : value < 0 ? `${MINUS}${text}` : `±${text}`);

/** A rate as a percentage with one decimal in the admin locale; a dash when there is none. */
export const formatRate = (value: number | null | undefined, locale: string | undefined): string =>
  value == null ? DASH : new Intl.NumberFormat(locale, { style: "percent", minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(value);

/** An average position with one decimal in the admin locale; a dash when there is none. */
export const formatPosition = (value: number | null | undefined, locale: string | undefined): string =>
  value == null ? DASH : new Intl.NumberFormat(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(value);

/** The size of a change with one decimal in the admin locale, without its sign. */
const oneDecimal = (value: number, locale: string | undefined) =>
  new Intl.NumberFormat(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(Math.abs(value));

/** The delta text when the previous period is only partly kept. */
const noComparison = () => text("lucenesuite.client.reports.delta.nocomparison");

/** The delta text when the previous period has no value. */
const noPrevious = () => text("lucenesuite.client.reports.delta.noprevious");

/** A signed change against the previous period, as in "+3.0 pp vs previous period". */
const vsPrevious = (change: string) => text("lucenesuite.client.reports.delta.vsprevious", { change });

/** Counts: relative change from the server ("+15.0 % vs previous period"). */
export const countDelta = (delta: number | null | undefined, partial: boolean, locale: string | undefined): string =>
  partial ? noComparison() : delta == null ? noPrevious() : vsPrevious(signed(round1(delta * 100), `${oneDecimal(delta * 100, locale)} %`));

/** Rates: change in percentage points ("+3.0 pp"), never a relative change of a rate. */
export const rateDelta = (current: number | null | undefined, previous: number | null | undefined, partial: boolean, locale: string | undefined): string => {
  if (partial) {
    return noComparison();
  }
  if (current == null || previous == null) {
    return noPrevious();
  }
  return vsPrevious(pointsText((current - previous) * 100, locale));
};

/** A signed difference in percentage points with one decimal, as in "+2.1 pp"; a dash when there is none. */
export const pointsText = (points: number | null | undefined, locale: string | undefined): string =>
  points == null ? DASH : signed(round1(points), text("lucenesuite.client.reports.delta.points", { points: oneDecimal(points, locale) }));

/** A signed difference in positions with one decimal, as in "−0.3"; a dash when there is none. */
export const positionsText = (change: number | null | undefined, locale: string | undefined): string =>
  change == null ? DASH : signed(round1(change), oneDecimal(change, locale));

/** Average click position: absolute change in positions. */
export const positionDelta = (current: number | null | undefined, previous: number | null | undefined, partial: boolean, locale: string | undefined): string => {
  if (partial) {
    return noComparison();
  }
  if (current == null || previous == null) {
    return noPrevious();
  }
  return vsPrevious(positionsText(current - previous, locale));
};

const round1 = (value: number) => Math.round(value * 10) / 10;

export interface Percentile {
  readonly ms: number | null;
  readonly isOverflow: boolean;
}

/** A duration in the admin locale: whole milliseconds below a second, else seconds with one decimal. */
export const formatMs = (ms: number, locale: string | undefined): string =>
  ms < 1000 ? `${formatCount(ms, locale)} ms` : `${new Intl.NumberFormat(locale, { maximumFractionDigits: 1 }).format(ms / 1000)} s`;

/** A latency percentile as its bucket bound ("≤ 250 ms"), the overflow text past the last bound, or a dash when unknown. */
export const percentileLabel = (percentile: Percentile | null | undefined, bounds: readonly number[], locale: string | undefined): string =>
  percentile == null
    ? DASH
    : percentile.isOverflow || percentile.ms == null
      ? text("lucenesuite.client.reports.percentile.over", { time: formatMs(bounds[bounds.length - 1], locale) })
      : `≤ ${formatMs(percentile.ms, locale)}`;

/** The latency histogram's bucket labels: one per bound, then the overflow bucket. */
export const bucketLabels = (bounds: readonly number[], locale: string | undefined): string[] => [
  ...bounds.map((bound) => `≤ ${formatMs(bound, locale)}`),
  `> ${formatMs(bounds[bounds.length - 1], locale)}`,
];

/** One report day with every daily KPI count (mirrors the server's SearchReportsDay). */
export interface KpiDay {
  readonly day: Day;
  readonly searches: number;
  readonly zeroResultSearches: number;
  readonly clickedSearches: number;
  readonly convertedSearches: number;
  readonly clicks: number;
  readonly clickPositionSum: number;
  readonly sessionDays: number;
  /** Searches that showed a Did you mean suggestion. */
  readonly didYouMeanShownSearches: number;
  /** Searches whose suggestion the visitor followed. */
  readonly didYouMeanAcceptedSearches: number;
  /** Accepted searches whose suggested search found results. */
  readonly didYouMeanHelpedSearches: number;
  readonly isComplete: boolean;
}

/** Range totals of the same counts (the overview's current or previous period). */
export type KpiTotals = Omit<KpiDay, "day" | "isComplete">;

export type MetricKind = "count" | "rate" | "position";

export interface Metric {
  readonly id: string;
  readonly caption: string;
  readonly definition: string;
  /** The accessible name of the button that opens the metric's period breakdown. */
  readonly breakdown: string;
  readonly kind: MetricKind;
  /** Whether a higher value is the good direction. */
  readonly higherIsBetter: boolean;
  readonly numerator: (t: KpiTotals) => number;
  /** Absent for counts; a rate is null when its denominator is 0. */
  readonly denominator?: (t: KpiTotals) => number;
  /** A line shown on the tile in place of the delta, or null to show the delta; absent for most metrics. */
  readonly detail?: (t: KpiTotals, locale: string | undefined) => string | null;
  /** The metric was first recorded after an upgrade: its tooltip names the first measured day when the period starts earlier. */
  readonly measuredSince?: true;
  /** The Search terms view that lists the queries behind this metric; absent when no view matches it. */
  readonly view?: string;
}

/** Below this many shown searches, the Did you mean tile shows its counts instead of a delta. */
export const DID_YOU_MEAN_SMALL_TILE = 30;

/** The Did you mean tile's count line: "No suggestions shown", "{helped} of {shown} searches" under the threshold, else null (the delta is shown). */
export const didYouMeanDetail = (t: KpiTotals, locale: string | undefined): string | null =>
  t.didYouMeanShownSearches === 0
    ? text("lucenesuite.client.reports.didyoumean.noneshown")
    : t.didYouMeanShownSearches < DID_YOU_MEAN_SMALL_TILE
      ? text("lucenesuite.client.reports.didyoumean.helpedofshown", {
          helped: formatCount(t.didYouMeanHelpedSearches, locale),
          shown: formatCount(t.didYouMeanShownSearches, locale),
        })
      : null;

/** The tooltip note of a metric recorded only since `since`: set when the range starts before that day, else null. */
export const measuredSinceNote = (since: Day | null | undefined, range: DayRange, locale: string | undefined): string | null =>
  since != null && range.from < since ? text("lucenesuite.client.reports.measuredsince", { day: dayLabel(since, locale) }) : null;

export const METRICS: readonly Metric[] = [
  {
    id: "searches",
    get caption() {
      return text("lucenesuite.client.reports.metric.searches");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.searches.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.searches.breakdown");
    },
    kind: "count",
    higherIsBetter: true,
    numerator: (t) => t.searches,
    view: "Searches",
  },
  {
    id: "noResultRate",
    get caption() {
      return text("lucenesuite.client.reports.metric.noresultrate");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.noresultrate.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.noresultrate.breakdown");
    },
    kind: "rate",
    higherIsBetter: false,
    numerator: (t) => t.zeroResultSearches,
    denominator: (t) => t.searches,
    view: "NoResults",
  },
  {
    id: "ctr",
    get caption() {
      return text("lucenesuite.client.reports.metric.ctr");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.ctr.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.ctr.breakdown");
    },
    kind: "rate",
    higherIsBetter: true,
    numerator: (t) => t.clickedSearches,
    denominator: (t) => t.searches,
    view: "LowestCtr",
  },
  {
    id: "conversionRate",
    get caption() {
      return text("lucenesuite.client.reports.metric.conversionrate");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.conversionrate.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.conversionrate.breakdown");
    },
    kind: "rate",
    higherIsBetter: true,
    numerator: (t) => t.convertedSearches,
    denominator: (t) => t.searches,
  },
  {
    id: "avgClickPosition",
    get caption() {
      return text("lucenesuite.client.reports.metric.avgclickposition");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.avgclickposition.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.avgclickposition.breakdown");
    },
    kind: "position",
    higherIsBetter: false,
    numerator: (t) => t.clickPositionSum,
    denominator: (t) => t.clicks,
  },
  {
    id: "didYouMeanHelped",
    get caption() {
      return text("lucenesuite.client.reports.metric.didyoumeanhelped");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.didyoumeanhelped.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.didyoumeanhelped.breakdown");
    },
    kind: "rate",
    higherIsBetter: true,
    numerator: (t) => t.didYouMeanHelpedSearches,
    denominator: (t) => t.didYouMeanShownSearches,
    detail: didYouMeanDetail,
    measuredSince: true,
    view: "DidYouMean",
  },
  {
    id: "sessionDays",
    get caption() {
      return text("lucenesuite.client.reports.metric.sessiondays");
    },
    get definition() {
      return text("lucenesuite.client.reports.metric.sessiondays.definition");
    },
    get breakdown() {
      return text("lucenesuite.client.reports.metric.sessiondays.breakdown");
    },
    kind: "count",
    higherIsBetter: true,
    numerator: (t) => t.sessionDays,
    view: "Searches",
  },
];

export const DEFAULT_METRIC = METRICS[0];

/** The metric with this id, else Searches (stored state may be stale or tampered with). */
export const metricById = (id: string | null | undefined): Metric => METRICS.find((m) => m.id === id) ?? DEFAULT_METRIC;

/** The metric's value for a day or a range; null when a rate's denominator is 0. */
export const valueOf = (metric: Metric, totals: KpiTotals): number | null => {
  if (!metric.denominator) {
    return metric.numerator(totals);
  }
  const denominator = metric.denominator(totals);
  return denominator === 0 ? null : metric.numerator(totals) / denominator;
};

export const series = (days: readonly KpiDay[], metric: Metric): (number | null)[] => days.map((day) => valueOf(metric, day));

/** Trailing average over up to `window` values, skipping nulls; null until a value exists in the window. */
export const rollingAverage = (values: readonly (number | null)[], window = 7): (number | null)[] =>
  values.map((_, i) => {
    const present = values.slice(Math.max(0, i - window + 1), i + 1).filter((v): v is number => v != null);
    return present.length === 0 ? null : present.reduce((a, b) => a + b, 0) / present.length;
  });

/** Change from previous to current: relative for counts, absolute for rates and positions; null without a comparison. */
export const deltaOf = (metric: Metric, current: number | null, previous: number | null, partial: boolean): number | null => {
  if (partial || current == null || previous == null) {
    return null;
  }
  if (metric.kind === "count") {
    return previous === 0 ? null : (current - previous) / previous;
  }
  return current - previous;
};

export type Tone = "good" | "bad" | "neutral";

/** Good/bad by the metric's direction, not by sign: a falling no-result rate is good. A change that rounds to 0 is neutral. */
export const deltaTone = (metric: Metric, delta: number | null): Tone => {
  if (delta == null || round1(delta * (metric.kind === "position" ? 1 : 100)) === 0) {
    return "neutral";
  }
  return delta > 0 === metric.higherIsBetter ? "good" : "bad";
};

/** The metric's value formatted for display. */
export const formatMetric = (metric: Metric, value: number | null, locale: string | undefined): string =>
  value == null
    ? DASH
    : metric.kind === "count"
      ? formatCount(Math.round(value), locale)
      : metric.kind === "rate"
        ? formatRate(value, locale)
        : formatPosition(value, locale);

/** The delta text in the metric's units: relative % for counts, pp for rates, positions for position. */
export const formatMetricDelta = (metric: Metric, current: number | null, previous: number | null, partial: boolean, delta: number | null, locale: string | undefined): string =>
  metric.kind === "count"
    ? countDelta(delta, partial, locale)
    : metric.kind === "rate"
      ? rateDelta(current, previous, partial, locale)
      : positionDelta(current, previous, partial, locale);

export interface DayValue {
  readonly day: Day;
  readonly value: number;
}

export interface Insights {
  readonly value: number | null;
  readonly previous: number | null;
  readonly delta: number | null;
  readonly tone: Tone;
  readonly dailyAverage: number | null;
  /** Complete days only; null when no complete day has a value. */
  readonly peak: DayValue | null;
  readonly lowest: DayValue | null;
  readonly activeDays: number;
  readonly totalDays: number;
  /** The latest complete day against the 7-day rolling average ending on it. */
  readonly latest: (DayValue & { readonly average: number }) | null;
  readonly noResultShare: number | null;
}

export const insights = (days: readonly KpiDay[], metric: Metric, current: KpiTotals, previous: KpiTotals, partial: boolean): Insights => {
  const values = series(days, metric);
  const rolling = rollingAverage(values);
  const value = valueOf(metric, current);
  const before = valueOf(metric, previous);
  const delta = deltaOf(metric, value, before, partial);
  const present = values.filter((v): v is number => v != null);
  const sum = present.reduce((a, b) => a + b, 0);
  const complete = days.flatMap((day, i) => (day.isComplete && values[i] != null ? [{ day: day.day, value: values[i] as number, i }] : []));
  const pick = (better: (a: number, b: number) => boolean) =>
    complete.reduce<(typeof complete)[number] | null>((best, x) => (best === null || better(x.value, best.value) ? x : best), null);
  const peak = pick((a, b) => a > b);
  const lowest = pick((a, b) => a < b);
  const last = complete.length > 0 ? complete[complete.length - 1] : null;
  const lastAverage = last ? rolling[last.i] : null;
  return {
    value,
    previous: before,
    delta,
    tone: deltaTone(metric, delta),
    // Counts average over every day of the range; rates over the days that have a value.
    dailyAverage: metric.kind === "count" ? (days.length > 0 ? sum / days.length : null) : present.length > 0 ? sum / present.length : null,
    peak: peak && { day: peak.day, value: peak.value },
    lowest: lowest && { day: lowest.day, value: lowest.value },
    activeDays: days.filter((day) => day.searches > 0).length,
    totalDays: days.length,
    latest: last && lastAverage != null ? { day: last.day, value: last.value, average: lastAverage } : null,
    noResultShare: current.searches === 0 ? null : current.zeroResultSearches / current.searches,
  };
};

/**
 * The same-length range one period earlier (-1) or later (+1), or null when it would leave what the server keeps
 * (after today, or starting before the oldest retained day today − maxDays + 1).
 */
export const shiftRange = (range: DayRange, direction: -1 | 1, today: Day, maxDays: number): DayRange | null => {
  const days = lengthOf(range) * direction;
  const shifted = { from: addDays(range.from, days), to: addDays(range.to, days) };
  return isAllowed(shifted, today, maxDays) && shifted.from >= addDays(today, 1 - maxDays) ? shifted : null;
};

/** The preset a stepped range still belongs to: its length matches the preset's (stepping keeps "7 days" selected). */
export const presetForLength = (range: DayRange, preset: string | undefined, maxDays: number): string | null => {
  const match = PRESETS.find((p) => p.id === preset);
  return match && Math.min(match.days, maxDays) === lengthOf(range) ? match.id : null;
};

/** Why a query row's Block suggestion button is unavailable, or null. */
export const blockSuggestionReason = (row: { readonly isBrowse: boolean; readonly hasPlaceholder: boolean }, canManageSynonyms: boolean): string | null =>
  row.isBrowse
    ? text("lucenesuite.client.reports.block.browse")
    : row.hasPlaceholder
      ? text("lucenesuite.client.reports.block.placeholder")
      : canManageSynonyms
        ? null
        : text("lucenesuite.client.common.requires.managesynonyms");

/** Below this many shown searches, a Did you mean view row shows its accepted and helped counts instead of rates over bars. */
export const DID_YOU_MEAN_SMALL_ROW = 10;

/** A Did you mean view rate cell: "{part} of {shown}" without a bar (null ratio) on small rows, else the rate and its bar ratio. */
export const didYouMeanShare = (part: number, shown: number, locale: string | undefined): { readonly text: string; readonly ratio: number | null } =>
  shown < DID_YOU_MEAN_SMALL_ROW
    ? { text: text("lucenesuite.client.reports.didyoumean.share", { part: formatCount(part, locale), shown: formatCount(shown, locale) }), ratio: null }
    : { text: formatRate(part / shown, locale), ratio: part / shown };

/** A Did you mean view Suggested cell: the top text, " +{n} more" and a tooltip listing the others when there are any. */
export const suggestedLabel = (suggestion: string | null, others: readonly string[]): { readonly label: string; readonly tooltip: string | null } =>
  others.length === 0
    ? { label: suggestion ?? DASH, tooltip: null }
    : {
        label: text("lucenesuite.client.reports.didyoumean.more", { suggestion: suggestion ?? DASH, count: others.length }),
        tooltip: text("lucenesuite.client.reports.didyoumean.others", { others: others.join(", ") }),
      };

/** A data bar's filled share, 0–1: value / max, clamped; null, NaN, negative values or a max that is not positive give 0. */
export const barRatio = (value: number | null | undefined, max = 1): number =>
  value == null || !(value > 0) || !(max > 0) ? 0 : Math.min(1, value / max);

/** The clicked-items sorts: the table column, the server's sort name and its fixed direction. */
export const ITEM_SORTS = [
  { id: "ClickedSearches", column: "clicked", direction: "descending" },
  { id: "Conversions", column: "conversions", direction: "descending" },
  { id: "AvgPosition", column: "position", direction: "ascending" },
] as const;

/** The sort a header click on `column` asks for; null for a column that does not sort. */
export const itemSortOf = (column: string): string | null => ITEM_SORTS.find((s) => s.column === column)?.id ?? null;

/**
 * The text summary of the trend chart, read in place of the bars.
 * @param peak The highest final day and its value, or null when no day is final yet.
 * @param notFinal How many shown days have not been rolled up yet; said only when there are any.
 */
export const trendSummary = (caption: string, range: string, total: string, peak: { day: string; value: string } | null, notFinal: number): string =>
  [
    peak
      ? text("lucenesuite.client.reports.trend.summary.peak", { caption, range, total, day: peak.day, value: peak.value })
      : text("lucenesuite.client.reports.trend.summary", { caption, range, total }),
    notFinal > 0 ? text("lucenesuite.client.reports.trend.notfinal", { count: notFinal }) : null,
    text("lucenesuite.client.reports.trend.tablehint"),
  ]
    .filter(Boolean)
    .join(" ");

/** A part of the reports that loads on its own, and the alert texts when it fails: the first alone, the second while its last loaded data stays on screen. */
const LOAD_FAILED = {
  report: ["lucenesuite.client.reports.loadfailed.report", "lucenesuite.client.reports.loadfailed.report.stale"],
  searchTerms: ["lucenesuite.client.reports.loadfailed.searchterms", "lucenesuite.client.reports.loadfailed.searchterms.stale"],
  noResultQueries: ["lucenesuite.client.reports.loadfailed.noresultqueries", "lucenesuite.client.reports.loadfailed.noresultqueries.stale"],
  findings: ["lucenesuite.client.reports.loadfailed.findings", "lucenesuite.client.reports.loadfailed.findings.stale"],
  clickedItems: ["lucenesuite.client.reports.loadfailed.clickeditems", "lucenesuite.client.reports.loadfailed.clickeditems.stale"],
  testResults: ["lucenesuite.client.tests.results.loadfailed", "lucenesuite.client.tests.results.loadfailed.stale"],
} as const;

/** A part of the reports that can fail to load on its own. */
export type LoadSubject = keyof typeof LOAD_FAILED;

/**
 * The alert text when a part of the reports could not be loaded, e.g. ("searchTerms", true) →
 * "The search terms could not be loaded. The last loaded search terms are shown."
 * @param subject What failed to load.
 * @param stale Whether earlier data is still on screen; without it the second sentence is left out.
 */
export const loadFailedText = (subject: LoadSubject, stale: boolean): string => text(LOAD_FAILED[subject][stale ? 1 : 0]);

/** Why "Pin in a new rule" and "Hide in a new rule" are unavailable for an item (null title: no longer indexed), or null. */
export const itemActionReason = (title: string | null, canManageRules: boolean): string | null =>
  title === null ? text("lucenesuite.client.reports.item.notindexed") : canManageRules ? null : text("lucenesuite.client.common.requires.managerules");

const round2 = (n: number) => Math.round(n * 100) / 100;

/**
 * Point lists ("x,y x,y …") of a width×height sparkline, one per run of non-null values, so nulls leave gaps.
 * The range is scaled to the height with a 2px inset; a flat series sits in the middle, a single value in the centre.
 */
export const sparkPoints = (values: readonly (number | null)[], width: number, height: number): string[] => {
  const present = values.filter((v): v is number => v != null);
  if (present.length === 0) {
    return [];
  }
  const min = Math.min(...present);
  const span = Math.max(...present) - min;
  const x = (i: number) => (values.length === 1 ? width / 2 : 1 + (i / (values.length - 1)) * (width - 2));
  const y = (v: number) => (span === 0 ? height / 2 : height - 2 - ((v - min) / span) * (height - 4));
  const runs: string[][] = [[]];
  values.forEach((v, i) => {
    if (v == null) {
      runs.push([]);
    } else {
      runs[runs.length - 1].push(`${round2(x(i))},${round2(y(v))}`);
    }
  });
  return runs.filter((run) => run.length > 0).map((run) => run.join(" "));
};

/** One column of the Search funnel. */
export interface FunnelStage {
  readonly id: string;
  readonly label: string;
  readonly count: number;
  /** What the column counts. */
  readonly description: string;
  /** The label between this column and the next, and its tooltip; absent on the last column. */
  readonly toNext?: { readonly label: string; readonly tooltip: string };
}

/** `part` of `whole` as a rate, or null when `whole` is 0, so no share is ever computed from nothing. */
const shareOf = (part: number, whole: number): number | null => (whole > 0 ? Math.max(0, part) / whole : null);

/**
 * The Search funnel of a period: Searches → With results → Clicked, plus Converted when the period has a conversion; empty
 * when it has no searches. The first two transitions state the share kept from the previous stage. Converted is not a
 * subset of Clicked (a conversion is attributed to its search with or without a click), so the last transition states the
 * share of all searches.
 */
export const funnelStages = (t: KpiTotals, locale: string | undefined): FunnelStage[] => {
  if (t.searches <= 0) {
    return [];
  }
  const count = (value: number) => formatCount(value, locale);
  const withResults = Math.max(0, t.searches - t.zeroResultSearches);
  const converted = t.convertedSearches > 0;
  const stages: FunnelStage[] = [
    {
      id: "searches",
      label: text("lucenesuite.client.reports.funnel.searches"),
      count: t.searches,
      description: text("lucenesuite.client.reports.metric.searches.definition"),
      toNext: {
        label: text("lucenesuite.client.reports.funnel.foundresults", { rate: formatRate(shareOf(withResults, t.searches), locale) }),
        tooltip: text("lucenesuite.client.reports.funnel.foundresults.tooltip", { part: count(t.searches - withResults), searches: count(t.searches) }),
      },
    },
    {
      id: "withResults",
      label: text("lucenesuite.client.reports.funnel.withresults"),
      count: withResults,
      description: text("lucenesuite.client.reports.funnel.withresults.description"),
      toNext: {
        label:
          withResults > 0
            ? text("lucenesuite.client.reports.funnel.clickedaresult", { rate: formatRate(shareOf(t.clickedSearches, withResults), locale) })
            : text("lucenesuite.client.reports.funnel.noresultstoclick"),
        tooltip: text("lucenesuite.client.reports.funnel.clickedaresult.tooltip", { part: count(Math.max(0, withResults - t.clickedSearches)), searches: count(withResults) }),
      },
    },
    {
      id: "clicked",
      label: text("lucenesuite.client.reports.funnel.clicked"),
      count: t.clickedSearches,
      description: text("lucenesuite.client.reports.funnel.clicked.description"),
      toNext: converted
        ? {
            label: text("lucenesuite.client.reports.funnel.converted.rate", { rate: formatRate(shareOf(t.convertedSearches, t.searches), locale) }),
            tooltip: text("lucenesuite.client.reports.funnel.converted.tooltip", { part: count(t.convertedSearches), searches: count(t.searches) }),
          }
        : undefined,
    },
  ];
  if (converted) {
    stages.push({
      id: "converted",
      label: text("lucenesuite.client.reports.funnel.converted"),
      count: t.convertedSearches,
      description: text("lucenesuite.client.reports.funnel.converted.description"),
    });
  }
  return stages;
};

/** What the report counts: the searches of one source, segment and language, or all of them. */
export type ReportFilters = Pick<ReportScope, "source" | "segment" | "language">;

/** Every search: no filter in use. */
export const NO_FILTERS: ReportFilters = { source: ALL_SEARCHES, segment: ALL_SEGMENTS, language: ALL_LANGUAGES };

/** The values each filter offers. */
export interface FilterChoices {
  readonly endpoints: readonly string[];
  readonly segments: readonly SegmentChoice[];
  readonly languages: readonly LanguageChoice[];
  readonly hasSearchesWithoutLanguage: boolean;
}

/** The filters in use, in the panel's order, with the name of each and of its value; "All" is not in use. */
export const appliedFilters = ({ source, segment, language }: ReportFilters, choices: FilterChoices): { id: keyof ReportFilters; name: string; value: string }[] => {
  const chosen = choices.segments.find((choice) => String(choice.id) === segment);
  return [
    ...(source.kind === "all"
      ? []
      : [{ id: "source" as const, name: text("lucenesuite.client.reports.source"), value: source.kind === "endpoint" ? (source.endpoint ?? "") : text("lucenesuite.client.reports.source.pages") }]),
    ...(chosen ? [{ id: "segment" as const, name: text("lucenesuite.client.reports.segment"), value: segmentLabel(chosen) }] : []),
    ...(language.kind === "all"
      ? []
      : [
          {
            id: "language" as const,
            name: text("lucenesuite.client.common.language"),
            value:
              language.kind === "none"
                ? text("lucenesuite.client.reports.language.none")
                : (choices.languages.find((choice) => choice.name === language.name)?.displayName ?? language.name ?? ""),
          },
        ]),
  ];
};
