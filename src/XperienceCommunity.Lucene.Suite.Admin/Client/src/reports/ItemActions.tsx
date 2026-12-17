import { Button, ButtonColor, ButtonSize, Spacing } from "@kentico/xperience-admin-components";
import { adminHref } from "../query-tester/state.ts";
import { visuallyHidden } from "./dashboard.tsx";
import { give } from "./handoff.ts";
import { text } from "../text.ts";

export interface ItemActionsProps {
  readonly itemGuid: string;
  /** How the buttons name the item to screen readers, e.g. `"Maple bowl"` or `item 0a1b…`. */
  readonly name: string;
  /** Why Pin and Hide are unavailable; null when they are available. */
  readonly reason: string | null;
  /** Admin-root-relative path of the index's Create rule page. */
  readonly ruleCreatePath: string;
  /** The query the new rule fires for, which becomes its condition; absent when the rule starts without one. */
  readonly query?: string;
  /** Buttons with text, for a panel footer; icon-only buttons in a table row otherwise. */
  readonly labeled?: boolean;
}

/**
 * Opens Create rule with the item pinned or hidden, and with the query as its condition when there is one
 * (one-time handoffs for that page, in this tab).
 */
const openItemRule = (target: "rulePin" | "ruleHide", { itemGuid, ruleCreatePath, query }: ItemActionsProps) => {
  give(target, ruleCreatePath, itemGuid);
  if (query !== undefined) {
    give("ruleCondition", ruleCreatePath, query.trim());
  }
  window.location.assign(adminHref(ruleCreatePath, window.location.pathname));
};

/**
 * Pin and Hide buttons that start a new rule for one item. A disabled button cannot take focus, so its reason is also given
 * as text: hidden in a table row, whose page shows it once, and visible next to labeled buttons.
 */
export const ItemActions = (props: ItemActionsProps) => {
  const { name, reason, query, labeled } = props;
  const forQuery = query !== undefined;
  const trimmed = query?.trim() ?? "";
  const pinText = forQuery ? text("lucenesuite.client.items.pin.forquery") : text("lucenesuite.client.items.pin.newrule");
  const hideText = forQuery ? text("lucenesuite.client.items.hide.forquery") : text("lucenesuite.client.items.hide.newrule");
  // The accessible names say which item and where the rule goes: a new rule, this query, or the query by its text.
  const pinName = !forQuery
    ? text("lucenesuite.client.items.pin.newrule.name", { name })
    : trimmed === ""
      ? text("lucenesuite.client.items.pin.thisquery.name", { name })
      : text("lucenesuite.client.items.pin.query.name", { name, query: trimmed });
  const hideName = !forQuery
    ? text("lucenesuite.client.items.hide.newrule.name", { name })
    : trimmed === ""
      ? text("lucenesuite.client.items.hide.thisquery.name", { name })
      : text("lucenesuite.client.items.hide.query.name", { name, query: trimmed });
  const button = (icon: "xp-pin" | "xp-eye-slash", label: string, accessibleName: string, handoff: "rulePin" | "ruleHide") => (
    <Button
      icon={icon}
      label={labeled ? label : undefined}
      size={ButtonSize.S}
      color={labeled ? ButtonColor.Secondary : ButtonColor.Quinary}
      borderless={!labeled}
      aria-label={accessibleName}
      title={reason ?? label}
      disabled={reason !== null}
      onClick={() => openItemRule(handoff, props)}
    />
  );
  return (
    // Inside a table row that opens on click, a button click must not open the row as well.
    <div onClick={(event) => event.stopPropagation()} style={{ display: "flex", flexWrap: labeled ? "wrap" : "nowrap", alignItems: "center", gap: labeled ? Spacing.S : Spacing.XXS }}>
      {button("xp-pin", pinText, pinName, "rulePin")}
      {button("xp-eye-slash", hideText, hideName, "ruleHide")}
      {reason && <span style={labeled ? { color: "var(--color-text-low-emphasis)" } : visuallyHidden}>{text("lucenesuite.client.items.unavailable", { reason })}</span>}
    </div>
  );
};
