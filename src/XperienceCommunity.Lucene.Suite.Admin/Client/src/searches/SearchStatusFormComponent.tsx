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
import { text } from "../text.ts";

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
              actions={
                <Button
                  label={text("lucenesuite.client.rules.reload")}
                  aria-label={text("lucenesuite.client.searches.reload.name")}
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  buttonRef={reloadButton}
                  onClick={() => setConfirming(true)}
                />
              }
            >
              {text("lucenesuite.client.searches.conflict")}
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
        headline={text("lucenesuite.client.searches.reload.headline")}
        headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
        isDismissable
        shouldReturnFocusAfterClose
        onClose={() => setConfirming(false)}
        onAfterClose={() => reloadButton.current?.focus()}
        cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setConfirming(false) }}
        confirmAction={{ label: text("lucenesuite.client.rules.reload"), onClick: () => window.location.reload() }}
      >
        {text("lucenesuite.client.rules.reload.text")}
      </Dialog>
    </div>
  );
};
