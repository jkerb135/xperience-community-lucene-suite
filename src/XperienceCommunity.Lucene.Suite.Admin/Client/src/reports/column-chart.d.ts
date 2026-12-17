import type { ForwardRefExoticComponent } from "react";

// The installed admin components package ships ColumnChart at runtime but leaves it out of its type declarations.
// These are the props the runtime component reads. It renders into a fixed element id, so a page holds one ColumnChart.
declare module "@kentico/xperience-admin-components" {
  /** One column of a ColumnChart. */
  export interface ColumnChartData {
    /** Unique identifier of the column; also the category the chart groups by. */
    readonly columnId: string;
    /** Height of the column. */
    readonly columnValue: number;
    /** Tooltip of the column's label. */
    readonly columnLabelTooltip?: string;
  }

  /** Props of the runtime ColumnChart. */
  export interface ColumnChartProps {
    readonly data: ColumnChartData[];
    /** Label drawn above each column. */
    readonly getColumnLabel: (column: ColumnChartData) => string;
    /** Label between a column and the next one; not called for the last column. */
    readonly getBetweenColumnLabel: (column: ColumnChartData) => string;
    /** Tooltip of the label between a column and the next one. */
    readonly getBetweenColumnTooltip: (column: ColumnChartData) => string;
    /** Tooltip of a column. */
    readonly getColumnTooltip: (column: ColumnChartData) => string;
  }

  /** Kentico's funnel-style column chart (amCharts); wrap it in ChartLicense. */
  export const ColumnChart: ForwardRefExoticComponent<ColumnChartProps>;
}
