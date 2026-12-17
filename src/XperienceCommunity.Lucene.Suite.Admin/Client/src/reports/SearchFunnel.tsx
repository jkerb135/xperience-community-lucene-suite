import { useGlobalization } from "@kentico/xperience-admin-base";
import { useContext, useMemo } from "react";
import {
  Card,
  CellType,
  ChartLicense,
  ColumnChart,
  ColumnContentType,
  Table,
  type ColumnChartData,
  type StringCell,
  type TableColumn,
} from "@kentico/xperience-admin-components";
import { SectionTitle, visuallyHidden } from "./dashboard.tsx";
import { STALE_OPACITY, Stale } from "./patterns.tsx";
import { DASH, funnelStages, type KpiTotals } from "./report.ts";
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
 * The Search funnel Card: searches that found results, got a click and converted, drawn with Kentico's ColumnChart.
 * The chart is canvas, so it is hidden from assistive technology and a visually hidden table carries the same stages.
 * Renders nothing when the period has no searches.
 */
export const SearchFunnel = ({ totals }: { totals: KpiTotals }) => {
  const stale = useContext(Stale);
  const { uiLocale: locale } = useGlobalization();
  const stages = useMemo(() => funnelStages(totals, locale), [totals, locale]);
  // The chart calls back with a column; its stage is looked up by id. Stable callbacks keep the chart from redrawing.
  const chart = useMemo(() => {
    const byId = new Map(stages.map((stage) => [stage.id, stage]));
    const stage = (c: ColumnChartData) => byId.get(c.columnId);
    return {
      data: stages.map((s): ColumnChartData => ({ columnId: s.id, columnValue: s.count, columnLabelTooltip: s.description })),
      getColumnLabel: (c: ColumnChartData) => `${stage(c)?.label ?? c.columnId}\n${formatCount(c.columnValue, locale)}`,
      getColumnTooltip: (c: ColumnChartData) =>
        text("lucenesuite.client.funnel.columntooltip", { count: c.columnValue, stage: stage(c)?.label ?? c.columnId, searches: formatCount(c.columnValue, locale) }),
      getBetweenColumnLabel: (c: ColumnChartData) => stage(c)?.toNext?.label ?? "",
      getBetweenColumnTooltip: (c: ColumnChartData) => stage(c)?.toNext?.tooltip ?? "",
    };
  }, [stages]);

  if (stages.length === 0) {
    return null;
  }

  return (
    <Card
      headline={<SectionTitle eyebrow={text("lucenesuite.client.funnel.eyebrow")} title={text("lucenesuite.client.funnel.title")} />}
      description={text("lucenesuite.client.funnel.description")}
    >
      <div aria-hidden="true" style={{ opacity: stale ? STALE_OPACITY : 1 }}>
        <ChartLicense>
          <ColumnChart {...chart} />
        </ChartLicense>
      </div>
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
