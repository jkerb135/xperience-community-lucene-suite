import { useRef, type RefObject } from "react";
import { Button, ButtonColor, ButtonSize, Spacing, Tag } from "@kentico/xperience-admin-components";
import { NO_FILTERS, appliedFilters, type FilterChoices, type ReportFilters } from "./report.ts";
import { FontSize } from "../layout.ts";
import { text } from "../text.ts";

interface AppliedFiltersProps {
  readonly choices: FilterChoices;
  readonly filters: ReportFilters;
  /** The filters left after one was taken out or all were cleared. */
  readonly onFilters: (filters: ReportFilters) => void;
  /** The round filter button, which takes the focus once no filter is left. */
  readonly filterButton: RefObject<HTMLButtonElement>;
}

/** The bar that names the filters in use, each a tag that takes it out, with Clear all; nothing while no filter is in use. */
export const AppliedFilters = ({ choices, filters, onFilters, filterButton }: AppliedFiltersProps) => {
  const bar = useRef<HTMLDivElement>(null);
  const applied = appliedFilters(filters, choices);
  if (applied.length === 0) {
    return null;
  }

  // The pressed button goes away with its filter, so the focus moves to the bar, or to the filter button once the bar is gone too.
  const apply = (next: ReportFilters) => {
    onFilters(next);
    requestAnimationFrame(() => (bar.current ?? filterButton.current)?.focus({ preventScroll: true }));
  };
  return (
    <div
      ref={bar}
      role="group"
      aria-label={text("lucenesuite.client.reports.filters.applied")}
      tabIndex={-1}
      style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S, fontSize: FontSize.M, color: "var(--color-text-default-on-light)" }}
    >
      <span>{text("lucenesuite.client.reports.filters.applied")}</span>
      <Button
        label={text("lucenesuite.client.reports.filters.clear")}
        icon="xp-times-circle"
        size={ButtonSize.S}
        color={ButtonColor.Quinary}
        onClick={() => apply(NO_FILTERS)}
      />
      {applied.map(({ id, name, value }) => (
        <Tag key={id} label={text("lucenesuite.client.reports.filters.tag", { name, value })} onRemoveClick={() => apply({ ...filters, [id]: NO_FILTERS[id] })} />
      ))}
    </div>
  );
};
