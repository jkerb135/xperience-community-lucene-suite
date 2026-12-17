import { useRef, useState } from "react";
import type { FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Dialog,
  NotificationBarAlert,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";

interface SearchStatusProps extends FormComponentProps<string> {
  /** The shadowed, not-served and unreadable messages, in order (SearchNotice). */
  readonly notices: ReadonlyArray<{ readonly type: "warning" | "error"; readonly text: string }>;
  /** Set by the server when the last save was refused because someone else changed the search. */
  readonly conflict?: boolean;
}

/**
 * Display only, above the form: a warning Callout (shadowed by code), an error bar per problem that stops visitors getting the search, and
 * the rule editor's stale-save notice with its Reload dialog. Never calls onChange.
 */
export const SearchStatusFormComponent = (props: SearchStatusProps) => {
  const [confirming, setConfirming] = useState(false);
  const reloadButton = useRef<HTMLButtonElement>(null);

  const notices = props.notices ?? [];
  return (
    <div>
      {/* Stays mounted so the stale-save notice is announced when a refused save brings it. */}
      <div aria-live="polite">
        {props.conflict && (
          <div style={{ marginBottom: Spacing.M }}>
            <NotificationBarAlert
              actions={<Button label="Reload" aria-label="Reload the search" size={ButtonSize.S} color={ButtonColor.Secondary} buttonRef={reloadButton} onClick={() => setConfirming(true)} />}
            >
              This search was changed by someone else.
            </NotificationBarAlert>
          </div>
        )}
      </div>
      {notices.length > 0 && (
        <Stack spacing={Spacing.M}>
          {notices.map((notice, i) =>
            notice.type === "warning" ? (
              <Callout key={i} type={CalloutType.FriendlyWarning} placement={CalloutPlacementType.OnPaper}>
                {notice.text}
              </Callout>
            ) : (
              // The npm Callout has no error type; problems that stop visitors getting the search use the error bar.
              <NotificationBarAlert key={i}>{notice.text}</NotificationBarAlert>
            ),
          )}
        </Stack>
      )}
      <Dialog
        isOpen={confirming}
        headline="Reload the search?"
        headerCloseButton={{ tooltipText: "Close" }}
        isDismissable
        shouldReturnFocusAfterClose
        onClose={() => setConfirming(false)}
        onAfterClose={() => reloadButton.current?.focus()}
        cancelAction={{ label: "Cancel", onClick: () => setConfirming(false) }}
        confirmAction={{ label: "Reload", onClick: () => window.location.reload() }}
      >
        Your unsaved changes are lost.
      </Dialog>
    </div>
  );
};
