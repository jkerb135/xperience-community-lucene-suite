import { useGlobalization } from "@kentico/xperience-admin-base";
import { useContext, useEffect, useMemo, useRef } from "react";
import * as am5 from "@amcharts/amcharts5";
import * as am5xy from "@amcharts/amcharts5/xy";
import { BorderRadius, Card, CellType, Spacing, ColumnContentType, Table, type StringCell, type TableColumn } from "@kentico/xperience-admin-components";
import { SectionTitle, visuallyHidden } from "./dashboard.tsx";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { DASH, funnelStages, type KpiTotals } from "./report.ts";
import { BAR, chartRoot, tokenColor } from "./TrendChart.tsx";
import { formatCount, text } from "../text.ts";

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
 * The Search funnel Card: searches that found results, got a click and converted, as one compact bar per stage with its count
 * and the share that reached it from the stage before; hovering a bar explains the step. The chart is canvas, so it is hidden
 * from assistive technology and a visually hidden table carries the same stages. Renders nothing when the period has no searches.
 */
export const SearchFunnel = ({ totals }: { totals: KpiTotals }) => {
  const stale = useContext(Stale);
  const { uiLocale: locale } = useGlobalization();
  const stages = useMemo(() => funnelStages(totals, locale), [totals, locale]);
  const container = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const element = container.current;
    if (!element || stages.length === 0) {
      return;
    }
    // "[" and "{" are amCharts markup; the texts are shown as they are.
    const escape = (value: string) => value.replace(/\[/g, "[[").replace(/\{/g, "{{");
    const rows = stages.map((stage, i) => {
      const step = stages[i - 1]?.toNext;
      const count = formatCount(stage.count, locale);
      return {
        label: stage.label,
        count: stage.count,
        end: escape(step ? `${count} · ${step.label}` : count),
        tip: escape(
          [text("lucenesuite.client.funnel.columntooltip", { count: stage.count, stage: stage.label, searches: count }), stage.description, step?.tooltip]
            .filter(Boolean)
            .join("\n"),
        ),
      };
    });

    const root = chartRoot(element);
    const chart = root.container.children.push(
      am5xy.XYChart.new(root, { panX: false, panY: false, wheelX: "none", wheelY: "none", paddingLeft: 0, paddingTop: 0, paddingBottom: 0 }),
    );
    // The first stage on top; one row per stage.
    const yRenderer = am5xy.AxisRendererY.new(root, { inversed: true, minGridDistance: 1, cellStartLocation: 0.15, cellEndLocation: 0.85 });
    yRenderer.grid.template.set("forceHidden", true);
    yRenderer.labels.template.setAll({ fill: tokenColor(element, "var(--color-text-default-on-light)"), fontWeight: "600" });
    const yAxis = chart.yAxes.push(am5xy.CategoryAxis.new(root, { categoryField: "label", renderer: yRenderer }));
    yAxis.data.setAll(rows);
    const xRenderer = am5xy.AxisRendererX.new(root, {});
    xRenderer.grid.template.set("forceHidden", true);
    xRenderer.labels.template.set("forceHidden", true);
    // Room right of the longest bar for its label.
    const xAxis = chart.xAxes.push(am5xy.ValueAxis.new(root, { min: 0, extraMax: 0.45, renderer: xRenderer }));

    const opacity = stale ? STALE_OPACITY : 1;
    const color = tokenColor(element, BAR);
    const series = chart.series.push(am5xy.ColumnSeries.new(root, { xAxis, yAxis, valueXField: "count", categoryYField: "label", fill: color, stroke: color }));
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
  }, [stages, stale, locale]);

  if (stages.length === 0) {
    return null;
  }

  return (
    <Card
      headline={<SectionTitle eyebrow={text("lucenesuite.client.funnel.eyebrow")} title={text("lucenesuite.client.funnel.title")} />}
      description={text("lucenesuite.client.funnel.description")}
    >
      <div ref={container} aria-hidden="true" style={{ width: "100%", height: `${stages.length * 2.5}rem` }} />
      <div style={visuallyHidden}>
        <Table
          columns={[
            column("stage", text("lucenesuite.client.funnel.stage")),
            column("searches", text("lucenesuite.client.reports.metric.searches")),
            column("next", text("lucenesuite.client.funnel.next")),
          ]}
          rows={stages.map((s, i) => ({
            identifier: i,
            disabled: false,
            cells: [
              cell(s.label, "stage"),
              cell(formatCount(s.count, locale), "searches"),
              cell(s.toNext ? text("lucenesuite.client.funnel.next.value", { label: s.toNext.label, tooltip: s.toNext.tooltip }) : DASH, "next"),
            ],
          }))}
        />
      </div>
    </Card>
  );
};
