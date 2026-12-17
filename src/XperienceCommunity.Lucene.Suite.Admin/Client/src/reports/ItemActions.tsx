import { Button, ButtonColor, ButtonSize, Spacing } from "@kentico/xperience-admin-components";
import { adminHref } from "../query-tester/state.ts";
import { visuallyHidden } from "./dashboard.tsx";
import { give } from "./handoff.ts";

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
  const pinText = forQuery ? "Pin for this query" : "Pin in a new rule";
  const hideText = forQuery ? "Hide for this query" : "Hide in a new rule";
  const target = !forQuery ? "in a new rule" : query.trim() === "" ? "for this query" : `for "${query.trim()}"`;
  const button = (icon: "xp-pin" | "xp-eye-slash", text: string, verb: string, handoff: "rulePin" | "ruleHide") => (
    <Button
      icon={icon}
      label={labeled ? text : undefined}
      size={ButtonSize.S}
      color={labeled ? ButtonColor.Secondary : ButtonColor.Quinary}
      borderless={!labeled}
      aria-label={`${verb} ${name} ${target}`}
      title={reason ?? text}
      disabled={reason !== null}
      onClick={() => openItemRule(handoff, props)}
    />
  );
  return (
    // Inside a table row that opens on click, a button click must not open the row as well.
    <div onClick={(event) => event.stopPropagation()} style={{ display: "flex", flexWrap: labeled ? "wrap" : "nowrap", alignItems: "center", gap: labeled ? Spacing.S : Spacing.XXS }}>
      {button("xp-pin", pinText, "Pin", "rulePin")}
      {button("xp-eye-slash", hideText, "Hide", "ruleHide")}
      {reason && <span style={labeled ? { color: "var(--color-text-low-emphasis)" } : visuallyHidden}>{`Pin and hide unavailable: ${reason}.`}</span>}
    </div>
  );
};
