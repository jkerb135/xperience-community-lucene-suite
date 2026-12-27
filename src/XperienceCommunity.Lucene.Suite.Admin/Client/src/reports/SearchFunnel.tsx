import { useGlobalization } from "@kentico/xperience-admin-base";
import { useContext, useEffect, useMemo, useRef } from "react";
import * as am5percent from "@amcharts/amcharts5/percent";
import { BorderRadius, CellType, Spacing, ColumnContentType, Table, type StringCell, type TableColumn } from "@kentico/xperience-admin-components";
import { downloadCsv } from "./csv.ts";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { ReportTile } from "./ReportTile.tsx";
import { DASH, funnelStages, type KpiTotals } from "./report.ts";
import { PALETTE, chartRoot, plain, tokenColor } from "./TrendChart.tsx";
import { FontSize } from "../layout.ts";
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
 * The funnel's canvas, hidden from assistive technology. It is a component of its own so that it draws again whenever the tile switches back from its table.
 * It keeps a least width because amCharts leaves its logo out of a chart narrower than 150 px, and the free license requires the logo.
 * @param draw Draws into the element and returns what disposes the drawing.
 * @param shown What the drawing shows; a change draws it again.
 */
const Drawing = ({ draw, shown }: { draw: (element: HTMLDivElement) => () => void; shown: string }) => {
  const container = useRef<HTMLDivElement>(null);
  useEffect(() => (container.current ? draw(container.current) : undefined), [shown]);
  return <div ref={container} aria-hidden="true" style={{ flex: "1 1 50%", minWidth: "10rem", height: "14rem" }} />;
};

/**
 * The Search funnel tile: searches that found results, got a click and converted, as a funnel beside a list with each step's count and the
 * share that reached it. The list carries everything the chart shows, so the canvas is hidden from assistive technology. Renders nothing
 * when the period has no searches.
 */
export const SearchFunnel = ({ totals, fileName }: { totals: KpiTotals; fileName: string }) => {
  const stale = useContext(Stale);
  const { uiLocale: locale } = useGlobalization();
  const stages = useMemo(() => funnelStages(totals, locale), [totals, locale]);

  const draw = (element: HTMLDivElement) => {
    const root = chartRoot(element);
    const chart = root.container.children.push(am5percent.SlicedChart.new(root, { paddingTop: 0, paddingBottom: 0, paddingLeft: 0, paddingRight: 0 }));
    const series = chart.series.push(
      am5percent.FunnelSeries.new(root, { valueField: "count", categoryField: "label", orientation: "vertical", bottomRatio: 1, opacity: stale ? STALE_OPACITY : 1 }),
    );
    series.labels.template.set("forceHidden", true);
    series.ticks.template.set("forceHidden", true);
    series.links.template.set("height", parseFloat(Spacing.XS));
    series.slices.template.setAll({ templateField: "sliceSettings", tooltipText: "{tip}" });
    series.data.setAll(
      stages.map((stage, i) => ({
        label: stage.label,
        count: stage.count,
        tip: plain(
          [
            text("lucenesuite.client.funnel.columntooltip", { count: stage.count, stage: stage.label, searches: formatCount(stage.count, locale) }),
            stage.description,
            stages[i - 1]?.toNext?.tooltip,
          ]
            .filter(Boolean)
            .join("\n"),
        ),
        sliceSettings: { fill: tokenColor(element, PALETTE[i]), stroke: tokenColor(element, PALETTE[i]) },
      })),
    );
    return () => root.dispose();
  };

  if (stages.length === 0) {
    return null;
  }

  return (
    <ReportTile
      title={text("lucenesuite.client.funnel.title")}
      description={text("lucenesuite.client.funnel.description")}
      table={() => (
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
      )}
      onExport={() =>
        downloadCsv(fileName, [
          [text("lucenesuite.client.funnel.stage"), text("lucenesuite.client.reports.metric.searches")],
          ...stages.map((stage) => [stage.label, stage.count]),
        ])
      }
    >
      <div style={{ display: "flex", alignItems: "stretch", gap: Spacing.L }}>
        <Drawing draw={draw} shown={JSON.stringify([stages, stale])} />
        <ol style={{ flex: "1 1 50%", display: "flex", flexDirection: "column", justifyContent: "space-between", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
          {stages.map((stage, i) => (
            <li key={stage.id} style={{ display: "flex", gap: Spacing.S, color: "var(--color-text-default-on-light)", fontSize: FontSize.M }}>
              <span aria-hidden="true" style={{ flexShrink: 0, width: Spacing.M, height: Spacing.M, marginTop: Spacing.XS, borderRadius: BorderRadius.RadiusS, background: PALETTE[i] }} />
              <span>
                {stage.label} <strong style={{ fontVariantNumeric: "tabular-nums" }}>{formatCount(stage.count, locale)}</strong>
                {stages[i - 1]?.toNext && <span style={{ display: "block", fontSize: FontSize.S, color: "var(--color-text-low-emphasis)" }}>{stages[i - 1].toNext?.label}</span>}
              </span>
            </li>
          ))}
        </ol>
      </div>
    </ReportTile>
  );
};
