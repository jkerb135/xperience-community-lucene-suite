import type { RefObject } from "react";
import { BorderRadius, Icon, Spacing, Zindex } from "@kentico/xperience-admin-components";
import { FontSize, Shadow } from "../layout.ts";
import { text } from "../text.ts";

/**
 * The round filter button that stays at the bottom left of the window while the page scrolls, with the number of filters in use.
 * Put it last on the page, so it comes to rest under the content.
 */
export const FilterButton = ({ count, buttonRef, onClick }: { count: number; buttonRef: RefObject<HTMLButtonElement>; onClick: () => void }) => (
  <div style={{ position: "sticky", bottom: Spacing.XL, zIndex: Number(Zindex.StickyHeader), width: Spacing.XXXXL, marginTop: Spacing.XL }}>
    <button
      ref={buttonRef}
      type="button"
      aria-label={count > 0 ? text("lucenesuite.client.reports.filters.open.inuse", { number: count }) : text("lucenesuite.client.reports.filters.open")}
      title={text("lucenesuite.client.reports.filters.open")}
      onClick={onClick}
      style={{
        position: "relative",
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        width: Spacing.XXXXL,
        height: Spacing.XXXXL,
        padding: 0,
        border: 0,
        borderRadius: BorderRadius.RadiusPill,
        background: "var(--color-product)",
        color: "var(--color-text-default-on-dark)",
        boxShadow: Shadow.M,
        fontSize: FontSize.XL,
        cursor: "pointer",
      }}
    >
      <Icon name="xp-funnel" />
      {count > 0 && (
        <span
          aria-hidden="true"
          style={{
            position: "absolute",
            top: 0,
            right: 0,
            transform: "translate(25%, -25%)",
            minWidth: Spacing.L,
            padding: `0 ${Spacing.XXS}`,
            borderRadius: BorderRadius.RadiusPill,
            border: `${Spacing.Micro} solid var(--color-product)`,
            background: "var(--color-paper-background)",
            color: "var(--color-product)",
            fontSize: FontSize.S,
            fontWeight: 700,
          }}
        >
          {count}
        </span>
      )}
    </button>
  </div>
);
