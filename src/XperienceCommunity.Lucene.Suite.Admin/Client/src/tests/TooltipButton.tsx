import { useEffect, type ReactElement, type RefObject } from "react";
import { Tooltip } from "@kentico/xperience-admin-components";
import { visuallyHidden } from "../reports/dashboard";

/**
 * A button with the kit's tooltip. A disabled button's reason is also visually hidden text the button names as its description, so a keyboard
 * or screen reader user gets it too.
 * @param tooltip The tooltip, which is the reason while disabled.
 * @param reasonId Id of the hidden reason.
 */
export const TooltipButton = ({
  tooltip,
  reasonId,
  disabled,
  buttonRef,
  children,
}: {
  readonly tooltip: string;
  readonly reasonId: string;
  readonly disabled: boolean;
  readonly buttonRef: RefObject<HTMLButtonElement>;
  readonly children: ReactElement;
}) => {
  // Button takes no aria-describedby prop; it is set on the native button.
  useEffect(() => {
    if (disabled) {
      buttonRef.current?.setAttribute("aria-describedby", reasonId);
    } else {
      buttonRef.current?.removeAttribute("aria-describedby");
    }
  }, [buttonRef, disabled, reasonId]);
  return (
    <>
      {/* A disabled button gets no pointer events, so the tooltip hangs on a wrapper. */}
      <Tooltip tooltipText={tooltip}>
        <span style={{ display: "inline-flex" }}>{children}</span>
      </Tooltip>
      {disabled && (
        <span id={reasonId} style={visuallyHidden}>
          {tooltip}
        </span>
      )}
    </>
  );
};
