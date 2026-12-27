import { useContext, useEffect, useRef } from "react";
import * as am5 from "@amcharts/amcharts5";
import * as am5xy from "@amcharts/amcharts5/xy";
import am5themes_Animated from "@amcharts/amcharts5/themes/Animated";
import { Spacing } from "@kentico/xperience-admin-components";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { FontSize } from "../layout.ts";

/** A day of the trend; null values leave a gap in their line. */
export interface TrendPoint {
  /** The day as yyyy-MM-dd; unique, unlike its label, which has no year. */
  readonly day: string;
  readonly label: string;
  readonly value: number | null;
  readonly average: number | null;
  /** Not final yet: its part of the line is dashed. */
  readonly partial: boolean;
}

interface TrendChartProps {
  readonly points: readonly TrendPoint[];
  /** Screen-reader summary; the chart itself is an image. */
  readonly summary: string;
  readonly valueLabel: string;
  readonly averageLabel: string;
  readonly partialLabel: string;
  readonly formatValue: (value: number) => string;
  /** Fractional axis steps for rates and positions (counts use whole numbers). */
  readonly fractional: boolean;
}

/** Series colors in order, from the semantic tokens the admin runtime defines; the design system has no chart palette. */
export const PALETTE = ["var(--color-product)", "var(--color-info-text)", "var(--color-success-text)", "var(--color-warning-background-high-emphasis)"] as const;

/** Most points drawn with a marker each; a longer line would be all markers. */
const MARKED_POINTS = 62;

/** Text as amCharts shows it literally: "[" and "{" are its markup. */
export const plain = (value: string) => value.replace(/\[/g, "[[").replace(/\{/g, "{{");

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
 * A line of daily values with its rolling average, drawn with the free amCharts 5 (its logo stays visible, as its license requires) in
 * admin tokens; pair it with a table view for exact values, as the canvas is one image to assistive technology. Moving over the chart
 * shows the day's numbers; the part that is not final yet is dashed. Redraws when its data changes.
 */
export const TrendChart = ({ points, summary, valueLabel, averageLabel, partialLabel, formatValue, fractional }: TrendChartProps) => {
  const container = useRef<HTMLDivElement>(null);
  // After a failed request the lines fade; axis text keeps its contrast.
  const opacity = useContext(Stale) ? STALE_OPACITY : 1;
  // Callers build the points and the formatter afresh on every render, so the chart redraws only when what it shows changes.
  const format = useRef(formatValue);
  format.current = formatValue;
  const shown = JSON.stringify([points, valueLabel, averageLabel, fractional, opacity]);

  useEffect(() => {
    const element = container.current;
    if (!element) {
      return;
    }
    const root = chartRoot(element);
    const chart = root.container.children.push(am5xy.XYChart.new(root, { panX: false, panY: false, wheelX: "none", wheelY: "none", paddingLeft: 0 }));
    const xRenderer = am5xy.AxisRendererX.new(root, { minGridDistance: 60 });
    xRenderer.grid.template.set("forceHidden", true);
    const labels = new Map(points.map((point) => [point.day, point.label]));
    xRenderer.labels.template.adapters.add("text", (label, target) => labels.get((target.dataItem?.dataContext as TrendPoint | undefined)?.day ?? "") ?? label);
    const xAxis = chart.xAxes.push(am5xy.CategoryAxis.new(root, { categoryField: "day", renderer: xRenderer }));
    xAxis.data.setAll([...points]);
    const yRenderer = am5xy.AxisRendererY.new(root, {});
    yRenderer.grid.template.setAll({ stroke: tokenColor(element, "var(--color-border-default)"), strokeOpacity: 0.6, strokeDasharray: [4, 4] });
    // Axis numbers in the caller's format (counts, rates, positions), so they read like the table and the tiles.
    yRenderer.labels.template.adapters.add("text", (label, target) => {
      const value = target.dataItem?.get("value" as never) as number | undefined;
      return value === undefined ? label : format.current(value);
    });
    const yAxis = chart.yAxes.push(am5xy.ValueAxis.new(root, { min: 0, maxPrecision: fractional ? 2 : 0, renderer: yRenderer }));

    // A segment's stroke settings apply from its point onward, so the last final day starts the dashed part.
    const firstPartial = points.findIndex((point) => point.partial);
    const dashedFrom = firstPartial < 0 ? -1 : Math.max(0, firstPartial - 1);
    const draw = (field: "value" | "average", name: string, token: string) => {
      const color = tokenColor(element, token);
      const series = chart.series.push(
        am5xy.LineSeries.new(root, { name, xAxis, yAxis, valueYField: field, categoryXField: "day", stroke: color, fill: color, connect: false, opacity }),
      );
      series.strokes.template.setAll({ strokeWidth: 2, templateField: "strokeSettings" });
      const tooltip = am5.Tooltip.new(root, {});
      tooltip.label.adapters.add("text", (_, target) => {
        const point = target.dataItem?.dataContext as TrendPoint | undefined;
        const value = point?.[field];
        return point && value != null ? plain(`${point.label}\n${name}: ${format.current(value)}`) : "";
      });
      series.set("tooltip", tooltip);
      if (field === "value") {
        series.bullets.push((_, __, dataItem) => {
          const index = points.findIndex((point) => point.day === (dataItem.dataContext as TrendPoint).day);
          // A day between two gaps has no line, so it keeps its marker in a long period too.
          const alone = points[index - 1]?.value == null && points[index + 1]?.value == null;
          return points.length <= MARKED_POINTS || alone
            ? am5.Bullet.new(root, { sprite: am5.Circle.new(root, { radius: 3, fill: tokenColor(element, "var(--color-paper-background)"), stroke: color, strokeWidth: 2 }) })
            : undefined;
        });
      }
      series.data.setAll(points.map((point, i) => ({ ...point, strokeSettings: i === dashedFrom ? { strokeDasharray: [4, 3] } : undefined })));
    };
    draw("average", averageLabel, PALETTE[1]);
    draw("value", valueLabel, PALETTE[0]);
    const cursor = chart.set("cursor", am5xy.XYCursor.new(root, { behavior: "none" }));
    cursor.lineY.set("visible", false);
    return () => root.dispose();
    // `shown` stands for everything the chart draws.
  }, [shown]);

  return (
    <div>
      <div ref={container} role="img" aria-label={summary} style={{ width: "100%", height: "14rem" }} />
      <ul aria-hidden="true" style={{ display: "flex", flexWrap: "wrap", gap: Spacing.L, listStyle: "none", margin: 0, padding: 0, color: "var(--color-text-low-emphasis)", fontSize: FontSize.S }}>
        <LegendLine color={PALETTE[0]} label={valueLabel} />
        <LegendLine color={PALETTE[1]} label={averageLabel} />
        {points.some((point) => point.partial) && <LegendLine color={PALETTE[0]} label={partialLabel} dashed />}
      </ul>
    </div>
  );
};

/** A legend entry: a short piece of the line and its name. */
const LegendLine = ({ color, label, dashed }: { color: string; label: string; dashed?: boolean }) => (
  <li style={{ display: "flex", alignItems: "center", gap: Spacing.XS }}>
    <span style={{ display: "inline-block", width: Spacing.L, borderTop: `${Spacing.XXS} ${dashed ? "dashed" : "solid"} ${color}` }} />
    {label}
  </li>
);
