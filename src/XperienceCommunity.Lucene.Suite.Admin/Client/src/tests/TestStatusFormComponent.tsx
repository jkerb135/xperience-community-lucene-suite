import { useEffect, useId, useRef, useState } from "react";
import { useGlobalization, type FormComponentProps } from "@kentico/xperience-admin-base";
import { useLocation, useNavigate } from "react-router-dom";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Dialog,
  NotificationBarAlert,
  SimpleStatusDefault,
  SimpleStatusSuccess,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { adminHref } from "../query-tester/state.ts";
import { usePageCommand } from "../rules/shared";
import { text } from "../text.ts";
import { requiresText } from "./results.ts";

/** Props the server sends to the status bar (TestStatusClientProperties); a test not saved yet has no status. */
interface TestStatusProps extends FormComponentProps<string> {
  readonly testStatus?: "Draft" | "Running" | "Stopped" | "Applied" | null;
  readonly statusLabel?: string | null;
  readonly dates?: string | null;
  /** "Stopped without applying a variant." or the applied variant's line. */
  readonly ended?: string | null;
  /** Why the saved test can't start, or why a running test splits nobody. */
  readonly alert?: string | null;
  readonly testName?: string | null;
  /** The Start dialog's text, with the split and the cookie level. */
  readonly startText?: string | null;
  readonly version?: string | null;
  readonly resultsPath?: string | null;
  readonly canManage?: boolean;
  /** The variants change index settings or the ranking method and the user lacks Manage index settings; only disables Start. */
  readonly lacksIndexSettings?: boolean;
  /** The variants turn rules off or on and the user lacks Manage rules; only disables Start. */
  readonly lacksRules?: boolean;
  /** The Delete dialog's headline and text. */
  readonly deleteTitle?: string;
  readonly deleteText?: string;
  /** Set by the server when the last save was refused because someone else changed the test. */
  readonly conflict?: boolean;
}

/** Why Start or Stop did not happen (TestCommandResult); a success reloads the page instead. */
interface TestCommandResult {
  readonly alert?: string | null;
  readonly otherName?: string | null;
  readonly otherPath?: string | null;
  readonly reload?: boolean;
}

type Confirming = "start" | "stop" | "delete" | "reload" | null;

/**
 * Display only, at the top of the test form: the status with its dates, Start test or Stop test with their confirmations, Open results, the
 * saved test's problems and the answers of Start and Stop, and the stale-save notice with its Reload dialog. Never calls onChange.
 */
export const TestStatusFormComponent = (props: TestStatusProps) => {
  const run = usePageCommand();
  const navigate = useNavigate();
  const location = useLocation();
  const [confirming, setConfirming] = useState<Confirming>(null);
  const [busy, setBusy] = useState(false);
  const [answer, setAnswer] = useState<TestCommandResult | null>(null);
  const opener = useRef<HTMLButtonElement | null>(null);
  const startButton = useRef<HTMLButtonElement>(null);
  const stopButton = useRef<HTMLButtonElement>(null);
  const deleteButton = useRef<HTMLButtonElement>(null);
  const reloadButton = useRef<HTMLButtonElement>(null);
  const reasonId = useId();
  const { uiLocale: locale } = useGlobalization();
  // Start also needs the permissions the variants' changes need, as Apply does; Stop and Delete need only Manage A/B tests.
  const startMissing = [
    !props.canManage && text("lucenesuite.client.tests.permission.managetests"),
    props.lacksIndexSettings && text("lucenesuite.client.tests.permission.manageindexsettings"),
    props.lacksRules && text("lucenesuite.client.tests.permission.managerules"),
  ].filter((name): name is string => typeof name === "string");
  const reason =
    props.testStatus === "Draft" && startMissing.length > 0
      ? requiresText(startMissing, locale)
      : props.testStatus !== "Draft" && !props.canManage
        ? text("lucenesuite.client.common.requires.managetests")
        : null;

  // Button takes no aria-describedby prop; the disabled reason is linked on the native button.
  useEffect(() => {
    for (const button of [startButton.current, stopButton.current, deleteButton.current]) {
      if (reason === null || (button === deleteButton.current && props.canManage)) {
        button?.removeAttribute("aria-describedby");
      } else {
        button?.setAttribute("aria-describedby", reasonId);
      }
    }
  }, [reason, props.testStatus, reasonId]);

  if (!props.testStatus) {
    return null;
  }

  const open = (kind: Confirming, button: HTMLButtonElement | null) => {
    opener.current = button;
    setConfirming(kind);
  };
  const go = (path: string) => navigate(adminHref(path, location.pathname));
  const command = async (name: "StartTest" | "StopTest" | "DeleteTest") => {
    setBusy(true);
    try {
      // A success navigates to the reloaded page; anything else answers in the bar.
      const result = await run<TestCommandResult, { version: string | null | undefined }>(name, { version: props.version });
      setAnswer(result?.alert ? result : null);
    } finally {
      setBusy(false);
      setConfirming(null);
    }
  };

  const name = props.testName ?? "";
  const Status = props.testStatus === "Running" || props.testStatus === "Applied" ? SimpleStatusSuccess : SimpleStatusDefault;
  const reload = (
    <Button
      label={text("lucenesuite.client.rules.reload")}
      aria-label={text("lucenesuite.client.tests.reload.name")}
      size={ButtonSize.S}
      color={ButtonColor.Secondary}
      buttonRef={reloadButton}
      onClick={() => open("reload", reloadButton.current)}
    />
  );

  // The default text color, so plain lines never take the form's inherited (error) color.
  return (
    <div style={{ color: "var(--color-text-default-on-light)" }}>
      <Stack spacing={Spacing.M}>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.L }}>
          <Status
            content={{
              label: props.statusLabel ?? "",
              iconName: props.testStatus === "Running" || props.testStatus === "Applied" ? "xp-check-circle" : undefined,
            }}
          />
          {props.dates && <span style={{ color: "var(--color-text-low-emphasis)" }}>{props.dates}</span>}
        </div>
        {props.ended && <span>{props.ended}</span>}
        {/* Stays mounted so an answer from Start or Stop and the stale-save notice are announced. */}
        <div aria-live="polite">
          <Stack spacing={Spacing.S}>
            {props.alert && <NotificationBarAlert>{props.alert}</NotificationBarAlert>}
            {answer?.alert && (
              <NotificationBarAlert
                actions={
                  answer.otherPath ? (
                    <Button
                      label={text("lucenesuite.client.tests.openother", { name: answer.otherName ?? "" })}
                      size={ButtonSize.S}
                      color={ButtonColor.Secondary}
                      onClick={() => go(answer.otherPath!)}
                    />
                  ) : answer.reload ? (
                    reload
                  ) : undefined
                }
              >
                {answer.alert}
              </NotificationBarAlert>
            )}
            {props.conflict && <NotificationBarAlert actions={reload}>{text("lucenesuite.client.tests.conflict")}</NotificationBarAlert>}
          </Stack>
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
          {props.testStatus === "Draft" && (
            <Button
              label={text("lucenesuite.client.tests.start")}
              color={ButtonColor.Secondary}
              disabled={startMissing.length > 0}
              buttonRef={startButton}
              onClick={() => open("start", startButton.current)}
            />
          )}
          {props.testStatus === "Running" && (
            <Button
              label={text("lucenesuite.client.tests.stop")}
              color={ButtonColor.Secondary}
              disabled={!props.canManage}
              buttonRef={stopButton}
              onClick={() => open("stop", stopButton.current)}
            />
          )}
          {props.testStatus !== "Running" && (
            <Button
              label={text("lucenesuite.client.tests.delete")}
              color={ButtonColor.Secondary}
              destructive
              disabled={!props.canManage}
              buttonRef={deleteButton}
              onClick={() => open("delete", deleteButton.current)}
            />
          )}
          {props.testStatus !== "Draft" && props.resultsPath && (
            <Button label={text("lucenesuite.client.tests.openresults")} color={ButtonColor.Tertiary} onClick={() => go(props.resultsPath!)} />
          )}
          {reason !== null && (
            <span id={reasonId} style={{ color: "var(--color-text-low-emphasis)" }}>
              {reason}
            </span>
          )}
        </div>
        <Dialog
          isOpen={confirming === "start"}
          headline={text("lucenesuite.client.tests.start.headline", { name })}
          headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
          isDismissable={!busy}
          shouldReturnFocusAfterClose
          onClose={() => setConfirming(null)}
          onAfterClose={() => opener.current?.focus()}
          cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setConfirming(null), disabled: busy }}
          confirmAction={{ label: text("lucenesuite.client.tests.start"), onClick: () => void command("StartTest"), inProgress: busy }}
        >
          {props.startText}
        </Dialog>
        <Dialog
          isOpen={confirming === "stop"}
          headline={text("lucenesuite.client.tests.stop.headline", { name })}
          headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
          isDismissable={!busy}
          shouldReturnFocusAfterClose
          onClose={() => setConfirming(null)}
          onAfterClose={() => opener.current?.focus()}
          cancelAction={{ label: text("lucenesuite.client.tests.keeprunning"), onClick: () => setConfirming(null), disabled: busy }}
          confirmAction={{ label: text("lucenesuite.client.tests.stop"), onClick: () => void command("StopTest"), destructive: true, inProgress: busy }}
        >
          {text("lucenesuite.client.tests.stop.text")}
        </Dialog>
        <Dialog
          isOpen={confirming === "delete"}
          headline={props.deleteTitle ?? ""}
          headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
          isDismissable={!busy}
          shouldReturnFocusAfterClose
          onClose={() => setConfirming(null)}
          onAfterClose={() => opener.current?.focus()}
          cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setConfirming(null), disabled: busy }}
          confirmAction={{ label: text("lucenesuite.client.tests.delete"), onClick: () => void command("DeleteTest"), destructive: true, inProgress: busy }}
        >
          {props.deleteText}
        </Dialog>
        <Dialog
          isOpen={confirming === "reload"}
          headline={text("lucenesuite.client.tests.reload.headline")}
          headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
          isDismissable
          shouldReturnFocusAfterClose
          onClose={() => setConfirming(null)}
          onAfterClose={() => opener.current?.focus()}
          cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setConfirming(null) }}
          confirmAction={{ label: text("lucenesuite.client.rules.reload"), onClick: () => window.location.reload() }}
        >
          {text("lucenesuite.client.rules.reload.text")}
        </Dialog>
      </Stack>
    </div>
  );
};
