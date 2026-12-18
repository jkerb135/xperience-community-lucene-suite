import type { ReactNode } from "react";
import { Dialog, NotificationBarAlert } from "@kentico/xperience-admin-components";
import { text } from "./text.ts";

export interface ConfirmDialogProps {
  readonly isOpen: boolean;
  readonly headline: string;
  readonly confirmLabel: string;
  readonly destructive?: boolean;
  readonly disabled?: boolean;
  /** While the confirmed change runs: the dialog cannot be dismissed and its buttons wait. */
  readonly busy: boolean;
  /** Why the change failed, shown in the dialog. */
  readonly error?: string;
  /** Whether focus goes back to the opener on close; false when the opener is gone. */
  readonly returnFocus: boolean;
  readonly onConfirm: () => void;
  readonly onClose: () => void;
  readonly onAfterOpen?: () => void;
  readonly children: ReactNode;
}

/** A Kentico dialog that confirms a change: Cancel and a confirm button, with the change's error shown inside. */
export const ConfirmDialog = (props: ConfirmDialogProps) => (
  <Dialog
    isOpen={props.isOpen}
    headline={props.headline}
    headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
    isDismissable={!props.busy}
    shouldReturnFocusAfterClose={props.returnFocus}
    onAfterOpen={props.onAfterOpen}
    onClose={props.onClose}
    actionInProgress={props.busy}
    notificationBar={props.error ? <NotificationBarAlert>{props.error}</NotificationBarAlert> : undefined}
    cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: props.onClose, disabled: props.busy }}
    confirmAction={{ label: props.confirmLabel, destructive: props.destructive, inProgress: props.busy, disabled: props.disabled, onClick: props.onConfirm }}
  >
    <div style={{ color: "var(--color-text-default-on-light)" }}>{props.children}</div>
  </Dialog>
);
