import { useEffect, useId, useRef, useState, type RefObject } from "react";
import {
  ActionMenuDivider,
  Button,
  ButtonColor,
  DropDownActionMenu,
  DropDownPlacement,
  Icon,
  Input,
  MenuItem,
  Spacing,
  type IconName,
} from "@kentico/xperience-admin-components";
import { MENU_FILTER_THRESHOLD, menuTypes, type RuleType, type RuleTypeKind } from "./ruleTypes";
import { text } from "../text.ts";

/**
 * An "Add …" button that opens a menu of the registered condition or action types: icon, name and description, built-in types first,
 * then developers' types, with a filter input above them when there are many. Picking a type calls `onPick`; closing the menu without a pick
 * returns focus to the button. At its limit the button is disabled and the reason shows beside it, linked as its description.
 * @param types The registered types.
 * @param kind The kind of entry the menu adds.
 * @param label The button's text.
 * @param limit Why nothing more may be added, or null.
 * @param unavailable Why a type cannot be picked now (its item is disabled with this tooltip), or undefined when it can.
 * @param onPick Called with the picked type.
 */
export const TypeMenu = ({
  types,
  kind,
  label,
  limit,
  unavailable,
  onPick,
}: {
  readonly types: readonly RuleType[];
  readonly kind: RuleTypeKind;
  readonly label: string;
  readonly limit: string | null;
  readonly unavailable?: (type: RuleType) => string | undefined;
  readonly onPick: (type: RuleType) => void;
}) => {
  const [open, setOpen] = useState(false);
  const [filter, setFilter] = useState("");
  const picked = useRef(false);
  const root = useRef<HTMLDivElement>(null);
  const limitId = useId();
  const { builtIn, developer } = menuTypes(types, kind, filter);
  const filtered = types.filter((type) => type.kind === kind).length > MENU_FILTER_THRESHOLD;
  /** The native add button. */
  const trigger = () => root.current?.querySelector("button");

  // Button takes no aria-describedby prop; it is set on the native button.
  useEffect(() => {
    if (limit === null) {
      trigger()?.removeAttribute("aria-describedby");
    } else {
      trigger()?.setAttribute("aria-describedby", limitId);
    }
  }, [limit, limitId]);

  /** Opens or closes the menu; closing clears the filter. */
  const toggle = (next: boolean) => {
    setOpen(next);
    if (next) {
      picked.current = false;
      return;
    }
    setFilter("");
    // A pick moves focus to what it added; every other way of closing returns it to the button. The menu may report its own
    // close after a pick, so the pick is remembered until the menu opens again.
    if (!picked.current) {
      trigger()?.focus();
    }
  };

  /** A type's menu item; clicking it picks the type. */
  const item = (type: RuleType) => (
    <MenuItem
      key={type.identifier}
      large
      primaryLabel={type.displayName}
      secondaryLabel={type.description ?? undefined}
      leadingElement={{ type: "icon", element: <Icon name={type.iconName as IconName} /> }}
      disabled={unavailable?.(type) !== undefined}
      tooltipText={unavailable?.(type)}
      onClick={() => {
        picked.current = true;
        toggle(false);
        onPick(type);
      }}
    />
  );

  return (
    <div ref={root} style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
      <DropDownActionMenu
        open={open}
        onToggle={toggle}
        placement={DropDownPlacement.BottomStart}
        renderTrigger={(ref, onTriggerClick) => (
          <Button
            label={label}
            icon="xp-plus"
            color={ButtonColor.Tertiary}
            disabled={limit !== null}
            buttonRef={ref as RefObject<HTMLButtonElement>}
            onClick={onTriggerClick}
          />
        )}
      >
        {filtered && (
          <div style={{ padding: Spacing.S }}>
            <Input label={text("lucenesuite.client.rules.typemenu.filter")} value={filter} onChange={(event) => setFilter(event.target.value)} />
          </div>
        )}
        {builtIn.map(item)}
        {builtIn.length > 0 && developer.length > 0 && <ActionMenuDivider />}
        {developer.map(item)}
      </DropDownActionMenu>
      {limit !== null && (
        <span id={limitId} style={{ color: "var(--color-text-low-emphasis)" }}>
          {limit}
        </span>
      )}
    </div>
  );
};
