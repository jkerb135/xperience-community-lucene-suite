import { useContext, useEffect, useRef } from "react";
import * as am5 from "@amcharts/amcharts5";
import * as am5xy from "@amcharts/amcharts5/xy";
import am5themes_Animated from "@amcharts/amcharts5/themes/Animated";
import { BorderRadius, Spacing } from "@kentico/xperience-admin-components";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { FontSize } from "../layout.ts";

export interface Bar {
  readonly label: string;
  readonly value: number;
  /** Drawn over the bar from the baseline (a subset of value, e.g. no-result searches). */
  readonly overlay?: number;
  /** Not final yet: drawn hatched and listed in the legend. */
  readonly muted?: boolean;
}

interface BarChartProps {
  readonly bars: readonly Bar[];
  /** Screen-reader summary; the chart itself is an image. */
  readonly summary: string;
  readonly valueLabel: string;
  readonly overlayLabel?: string;
  readonly mutedLabel?: string;
  readonly formatValue: (value: number) => string;
  /** A line over the bars (e.g. a rolling average); null breaks the line. */
  readonly line?: readonly (number | null)[];
  readonly lineLabel?: string;
  /** Fractional axis steps for rates and positions (counts use whole numbers). */
  readonly fractional?: boolean;
}

// Only tokens the admin runtime defines (the kit repo has newer ones, e.g. --color-background-primary, that resolve to nothing here).
export const BAR = "var(--color-icon-highlighted)";
const MUTED = "var(--color-background-selected)";
const LINE = "var(--color-info-text)";
const OVERLAY = "var(--color-alert-icon)";

/**
 * The color a CSS custom property of the admin has at an element, as amCharts needs a real color rather than var(...). The admin
 * defines its tokens below the document root, so they are read where the chart is.
 * @param element The chart's element.
 * @param token The property, as "var(--name)".
 * @returns The color.
 */
export const tokenColor = (element: Element, token: string) => am5.color(getComputedStyle(element).getPropertyValue(token.slice(4, -1)).trim());

/**
 * A new amCharts root drawing into the element, with labels in the admin's text tokens; animated unless the user asks for
 * reduced motion. The caller disposes it.
 * @param element The chart's element.
 * @returns The root.
 */
export const chartRoot = (element: HTMLElement) => {
  const root = am5.Root.new(element);
  const style = getComputedStyle(element);
  const tokens = am5.Theme.new(root);
  tokens.rule("Label").setAll({
    fill: tokenColor(element, "var(--color-text-low-emphasis)"),
    fontSize: FontSize.M,
    fontFamily: style.fontFamily,
  });
  const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  root.setThemes(reduceMotion ? [tokens] : [am5themes_Animated.new(root), tokens]);
  return root;
};

/**
 * Column chart drawn with the free amCharts 5 (its logo stays visible, as its license requires) in admin tokens; pair it with a
 * table view for exact values, as the canvas is one image to assistive technology. A muted (not final) bar is hatched, an overlay is
 * drawn over its bar from the baseline, and the optional line shows point markers. Redraws when its data changes.
 */
export const BarChart = ({ bars, summary, valueLabel, overlayLabel, mutedLabel, formatValue, line, lineLabel, fractional }: BarChartProps) => {
  const container = useRef<HTMLDivElement>(null);
  const hasMuted = bars.some((bar) => bar.muted);
  // After a failed request the bars and line fade; axis text keeps its contrast.
  const opacity = useContext(Stale) ? STALE_OPACITY : 1;
  // Callers build bars and the formatter afresh on every render, so the chart redraws only when what it shows changes.
  const format = useRef(formatValue);
  format.current = formatValue;
  const labels = useRef({ valueLabel, overlayLabel, lineLabel });
  labels.current = { valueLabel, overlayLabel, lineLabel };
  const shown = JSON.stringify([bars, line, fractional, opacity]);

  useEffect(() => {
    if (!container.current) {
      return;
    }
    const element = container.current;
    const resolve = (token: string) => tokenColor(element, token);
    const root = chartRoot(element);

    const chart = root.container.children.push(am5xy.XYChart.new(root, { panX: false, panY: false, wheelX: "none", wheelY: "none", paddingLeft: 0 }));
    const xRenderer = am5xy.AxisRendererX.new(root, { minGridDistance: 40 });
    xRenderer.grid.template.set("forceHidden", true);
    const xAxis = chart.xAxes.push(am5xy.CategoryAxis.new(root, { categoryField: "label", renderer: xRenderer }));
    const yRenderer = am5xy.AxisRendererY.new(root, {});
    yRenderer.grid.template.setAll({ stroke: resolve("var(--color-border-default)"), strokeOpacity: 0.6, strokeDasharray: [4, 4] });
    // Axis numbers in the caller's format (counts, rates, milliseconds), so they read like the table and the tiles.
    yRenderer.labels.template.adapters.add("text", (text, target) => {
      const value = target.dataItem?.get("value" as never) as number | undefined;
      return value === undefined ? text : format.current(value);
    });
    const yAxis = chart.yAxes.push(am5xy.ValueAxis.new(root, { min: 0, strictMinMax: false, maxPrecision: fractional ? 2 : 0, renderer: yRenderer }));

    const data = bars.map((bar, i) => ({ label: bar.label, value: bar.value, overlay: bar.overlay ?? null, muted: !!bar.muted, line: line?.[i] ?? null }));
    xAxis.data.setAll(data);

    // Hover text: the category, the series and its value in the caller's format; "[" is escaped as amCharts reads it as markup.
    const escape = (value: string) => value.replace(/\[/g, "[[");
    const hover = (target: am5.Sprite, field: "value" | "overlay" | "line", name: string | undefined) => {
      const row = target.dataItem?.dataContext as Record<string, unknown> | undefined;
      const value = row?.[field];
      return row && typeof value === "number" ? escape(`${row.label}\n${name ?? ""}: ${format.current(value)}`) : "";
    };
    const radius = parseFloat(BorderRadius.RadiusS);
    const columns = (field: "value" | "overlay", color: string, name: () => string | undefined) => {
      const series = chart.series.push(
        am5xy.ColumnSeries.new(root, { xAxis, yAxis, valueYField: field, categoryXField: "label", clustered: false, fill: resolve(color), stroke: resolve(color) }),
      );
      series.columns.template.setAll({ width: am5.percent(70), cornerRadiusTL: radius, cornerRadiusTR: radius, strokeOpacity: 0, opacity, tooltipText: " " });
      series.columns.template.adapters.add("tooltipText", (_, target) => hover(target, field, name()));
      return series;
    };
    const values = columns("value", BAR, () => labels.current.valueLabel);
    const hatch = am5.LinePattern.new(root, { color: resolve(BAR), colorOpacity: 1, fill: resolve(MUTED), fillOpacity: 1, rotation: 45, strokeWidth: 2, gap: 4 });
    values.columns.template.adapters.add("fillPattern", (pattern, target) => ((target.dataItem?.dataContext as { muted?: boolean })?.muted ? hatch : pattern));
    values.data.setAll(data);
    if (bars.some((bar) => bar.overlay)) {
      columns("overlay", OVERLAY, () => labels.current.overlayLabel).data.setAll(data);
    }

    if (line) {
      const lineSeries = chart.series.push(
        am5xy.LineSeries.new(root, { xAxis, yAxis, valueYField: "line", categoryXField: "label", stroke: resolve(LINE), fill: resolve(LINE) }),
      );
      lineSeries.strokes.template.setAll({ strokeWidth: 3, opacity });
      lineSeries.bullets.push(() => {
        const point = am5.Circle.new(root, { radius: 4, fill: resolve("var(--color-paper-background)"), stroke: resolve(LINE), strokeWidth: 2, opacity, tooltipText: " " });
        point.adapters.add("tooltipText", (_, target) => hover(target, "line", labels.current.lineLabel));
        return am5.Bullet.new(root, { sprite: point });
      });
      lineSeries.data.setAll(data);
    }
    return () => root.dispose();
    // `shown` stands for bars, line, fractional and opacity.
  }, [shown]);

  return (
    <div>
      <div ref={container} role="img" aria-label={summary} style={{ width: "100%", height: "14rem" }} />
      <ul aria-hidden="true" style={{ display: "flex", gap: Spacing.L, listStyle: "none", margin: 0, padding: 0, color: "var(--color-text-default-on-light)", fontSize: FontSize.S }}>
        <LegendItem fill={BAR} label={valueLabel} />
        {overlayLabel && <LegendItem fill={OVERLAY} label={overlayLabel} />}
        {hasMuted && mutedLabel && <LegendItem fill={MUTED} label={mutedLabel} hatched />}
        {line && lineLabel && <LegendItem fill={LINE} label={lineLabel} />}
      </ul>
    </div>
  );
};

const LegendItem = ({ fill, label, hatched }: { fill: string; label: string; hatched?: boolean }) => (
  <li style={{ display: "flex", alignItems: "center", gap: Spacing.XS }}>
    <span
      style={{
        display: "inline-block",
        width: Spacing.M,
        height: Spacing.M,
        background: hatched ? `repeating-linear-gradient(45deg, ${BAR} 0 2px, ${MUTED} 2px 5px)` : fill,
      }}
    />
    {label}
  </li>
);
