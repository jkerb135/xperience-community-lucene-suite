import { useState, type ReactNode } from "react";
import { BorderRadius, Button, ButtonColor, ButtonSize, HeadlineSize, Paper, PaperElevation, Spacing } from "@kentico/xperience-admin-components";
import { SectionTitle } from "./dashboard.tsx";
import { FontSize, LineHeight } from "../layout.ts";
import { text } from "../text.ts";

interface ReportTileProps {
  readonly title: string;
  /** A line above the title. */
  readonly eyebrow?: string;
  /** A line under the title: what the tile shows. */
  readonly description?: ReactNode;
  /** The tile's own actions, before the table and CSV buttons. */
  readonly tools?: ReactNode;
  /** The same data as a table; offers the button that switches between the chart and the table. */
  readonly table?: () => ReactNode;
  /** Downloads the tile's data; offers the CSV button. */
  readonly onExport?: () => void;
  readonly footer?: ReactNode;
  readonly children: ReactNode;
}

/** A tile of the reports page: a title with small tool buttons beside it, over a chart, table or list. It fills the height of its row. */
export const ReportTile = ({ title, eyebrow, description, tools, table, onExport, footer, children }: ReportTileProps) => {
  const [asTable, setAsTable] = useState(false);
  const toggle = asTable ? text("lucenesuite.client.reports.showaschart") : text("lucenesuite.client.reports.showastable");
  const download = text("lucenesuite.client.reports.exportcsv");
  return (
    <Paper elevation={PaperElevation.S} borderRadius={BorderRadius.RadiusL} fullHeight>
      <div style={{ display: "flex", flexDirection: "column", gap: Spacing.L, padding: Spacing.L }}>
        <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", gap: Spacing.S }}>
          <div style={{ minWidth: 0 }}>
            <SectionTitle eyebrow={eyebrow} title={title} size={HeadlineSize.S} />
            {description && <div style={{ fontSize: FontSize.S, lineHeight: LineHeight.L, color: "var(--color-text-low-emphasis)" }}>{description}</div>}
          </div>
          {(tools || table || onExport) && (
            <div style={{ display: "flex", flexShrink: 0, alignItems: "center", gap: Spacing.XS }}>
              {tools}
              {table && (
                <Button
                  icon={asTable ? "xp-graph" : "xp-table"}
                  size={ButtonSize.S}
                  color={ButtonColor.Quinary}
                  borderless
                  aria-label={`${toggle}: ${title}`}
                  title={toggle}
                  onClick={() => setAsTable(!asTable)}
                />
              )}
              {onExport && (
                <Button icon="xp-arrow-down-line" size={ButtonSize.S} color={ButtonColor.Quinary} borderless aria-label={`${download}: ${title}`} title={download} onClick={onExport} />
              )}
            </div>
          )}
        </div>
        {asTable && table ? table() : children}
        {footer}
      </div>
    </Paper>
  );
};
