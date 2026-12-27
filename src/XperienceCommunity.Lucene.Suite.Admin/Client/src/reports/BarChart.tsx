import { useContext, useEffect, useRef } from "react";
import * as am5 from "@amcharts/amcharts5";
import * as am5xy from "@amcharts/amcharts5/xy";
import { BorderRadius, Spacing } from "@kentico/xperience-admin-components";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { PALETTE, chartRoot, plain, tokenColor } from "./TrendChart.tsx";

interface BarChartProps {
  /** One bar per entry, the first on top. */
  readonly bars: readonly { readonly label: string; readonly value: number }[];
  /** Screen-reader summary; the chart itself is an image. */
  readonly summary: string;
  /** What the values count, for the hover text. */
  readonly valueLabel: string;
  readonly formatValue: (value: number) => string;
}

/**
 * Horizontal bars with the value at the end of each, drawn with the free amCharts 5 in admin tokens; pair it with a table view, as the
 * canvas is one image to assistive technology. Redraws when its data changes.
 */
export const BarChart = ({ bars, summary, valueLabel, formatValue }: BarChartProps) => {
  const container = useRef<HTMLDivElement>(null);
  const opacity = useContext(Stale) ? STALE_OPACITY : 1;
  // Callers build the bars afresh on every render, so the chart redraws only when what it shows changes.
  const shown = JSON.stringify([bars.map((bar) => [bar.label, bar.value, formatValue(bar.value)]), valueLabel, opacity]);

  useEffect(() => {
    const element = container.current;
    if (!element) {
      return;
    }
    const rows = bars.map((bar) => ({ ...bar, end: plain(formatValue(bar.value)), tip: plain(`${bar.label}\n${valueLabel}: ${formatValue(bar.value)}`) }));
    const root = chartRoot(element);
    // The space under the bars holds the amCharts logo, which would cover the last label.
    const chart = root.container.children.push(
      am5xy.XYChart.new(root, { panX: false, panY: false, wheelX: "none", wheelY: "none", paddingLeft: 0, paddingTop: 0, paddingBottom: parseFloat(Spacing.XXL) }),
    );
    const yRenderer = am5xy.AxisRendererY.new(root, { inversed: true, minGridDistance: 1, cellStartLocation: 0.15, cellEndLocation: 0.85 });
    yRenderer.grid.template.set("forceHidden", true);
    const yAxis = chart.yAxes.push(am5xy.CategoryAxis.new(root, { categoryField: "label", renderer: yRenderer }));
    yAxis.data.setAll(rows);
    const xRenderer = am5xy.AxisRendererX.new(root, {});
    xRenderer.grid.template.set("forceHidden", true);
    xRenderer.labels.template.set("forceHidden", true);
    // Room right of the longest bar for its value.
    const xAxis = chart.xAxes.push(am5xy.ValueAxis.new(root, { min: 0, extraMax: 0.2, renderer: xRenderer }));

    const color = tokenColor(element, PALETTE[0]);
    const series = chart.series.push(am5xy.ColumnSeries.new(root, { xAxis, yAxis, valueXField: "value", categoryYField: "label", fill: color, stroke: color }));
    const radius = parseFloat(BorderRadius.RadiusS);
    series.columns.template.setAll({ height: am5.percent(100), cornerRadiusTR: radius, cornerRadiusBR: radius, strokeOpacity: 0, opacity, tooltipText: "{tip}" });
    series.bullets.push(() =>
      am5.Bullet.new(root, {
        locationX: 1,
        sprite: am5.Label.new(root, { text: "{end}", populateText: true, centerY: am5.p50, paddingLeft: parseFloat(Spacing.S), fill: tokenColor(element, "var(--color-text-default-on-light)") }),
      }),
    );
    series.data.setAll(rows);
    return () => root.dispose();
    // `shown` stands for everything the chart draws.
  }, [shown]);

  return <div ref={container} role="img" aria-label={summary} style={{ width: "100%", height: `calc(${bars.length * 1.75}rem + ${Spacing.XXL})` }} />;
};
