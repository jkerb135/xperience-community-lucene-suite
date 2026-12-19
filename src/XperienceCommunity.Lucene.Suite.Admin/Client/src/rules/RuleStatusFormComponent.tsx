import { useEffect, useMemo, useRef, useState } from "react";
import { useFormFieldValue, usePageCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Dialog,
  FormItemWrapper,
  NotificationBarAlert,
  Spacing,
  Spinner,
  Stack,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import type { RuleStatus } from "./listing";
import { StatusText } from "./RuleListingTemplate";
import { statusArguments } from "./state";
import { text } from "../text.ts";

interface StatusResult {
  readonly status: RuleStatus;
  readonly detail: string | null;
}

interface RuleStatusFormComponentProps extends FormComponentProps<string> {
  /** Set by the server when the last save was refused because someone else changed the rule; a later successful save clears it. */
  readonly conflict?: boolean;
  /** What the index's running test does with this rule, one line per variant that changes it. */
  readonly inTest?: ReadonlyArray<string>;
}

/**
 * Display only: the status of the form's current Enabled and validity values, worked out by the server like the rules listing. Never calls onChange.
 * Asks the page's RuleStatus command: a form component command would put Save in progress on every form change.
 */
export const RuleStatusFormComponent = (props: RuleStatusFormComponentProps) => {
  const { executeCommand } = usePageCommandProvider();
  const request = useMemo(() => latestRequest(), []);
  // executeCommand's identity changes with the form values; only a change of the key below may ask again.
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  // undefined while the first answer is pending, null when the command failed.
  const [result, setResult] = useState<StatusResult | null>();
  const key = JSON.stringify(
    statusArguments({ Enabled: useFormFieldValue("Enabled"), ValidFrom: useFormFieldValue("ValidFrom"), ValidUntil: useFormFieldValue("ValidUntil") }),
  );
  const [confirming, setConfirming] = useState(false);
  const reloadButton = useRef<HTMLButtonElement>(null);

  // Button has no aria-label prop; the visible "Reload" alone does not say what is reloaded.
  useEffect(() => reloadButton.current?.setAttribute("aria-label", text("lucenesuite.client.rules.reload.name")), [props.conflict]);

  useEffect(() => {
    void (async () => {
      const { latest, value } = await request((abort) =>
        executeRef.current<StatusResult, ReturnType<typeof statusArguments>>("RuleStatus", JSON.parse(key), undefined, abort),
      );
      if (latest) {
        setResult(value?.status ? value : null);
      }
    })();
  }, [key, request]);

  return (
    <FormItemWrapper label={props.label} editMode={props.editMode}>
      {(props.inTest?.length ?? 0) > 0 && (
        <div style={{ marginBottom: Spacing.S }}>
          <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
            <Stack spacing={Spacing.XS}>
              {props.inTest!.map((line) => (
                <span key={line}>{line}</span>
              ))}
            </Stack>
          </Callout>
        </div>
      )}
      <div aria-live="polite">
        {props.conflict && (
          <div style={{ marginBottom: Spacing.S }}>
            <NotificationBarAlert
              actions={
                <Button
                  label={text("lucenesuite.client.rules.reload")}
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  buttonRef={reloadButton}
                  onClick={() => setConfirming(true)}
                />
              }
            >
              {text("lucenesuite.client.rules.conflict")}
            </NotificationBarAlert>
          </div>
        )}
      </div>
      <Dialog
        isOpen={confirming}
        headline={text("lucenesuite.client.rules.reload.headline")}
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
      <div role="status" style={{ display: "flex", alignItems: "center", gap: Spacing.S, color: "var(--color-text-low-emphasis)" }}>
        {result === undefined ? (
          <Spinner />
        ) : result === null ? (
          text("lucenesuite.client.rules.status.failed")
        ) : (
          <>
            <StatusText status={result.status} />
            {result.detail && <span>{`· ${result.detail}`}</span>}
          </>
        )}
      </div>
    </FormItemWrapper>
  );
};
