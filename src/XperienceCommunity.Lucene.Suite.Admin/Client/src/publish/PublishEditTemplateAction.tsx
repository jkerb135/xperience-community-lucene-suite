import { useState } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { ButtonColor, ButtonSize, DateTimeInput, Dialog, FormItemWrapper, MenuItem, Spacing, SplitButton, SplitButtonDisabledState, Stack } from "@kentico/xperience-admin-components";
import { ConfirmDialog } from "../ConfirmDialog";
import { usePageCommand } from "../rules/shared";
import { text } from "../text.ts";
import { publishBar, scheduleErrors, type BarAction, type PublishAction, type PublishStatus, type ScheduleErrors } from "./state.ts";

/** Props the server sends (PublishEditTemplateAction), plus what Kentico's edit template passes to its toolbar actions. */
interface PublishActionProps {
  readonly status?: PublishStatus;
  readonly fromUtc?: string | null;
  readonly untilUtc?: string | null;
  readonly version?: string | null;
  /** Set by the template while the form is busy. */
  readonly disabled?: boolean;
  /** Whether the form has unsaved changes; set by the template. */
  readonly getDataChanged?: () => boolean;
}

/** Why the Publish command changed nothing (PublishCommandResult); a success reloads the page instead. */
interface PublishResult {
  readonly alert?: string | null;
  readonly reload?: boolean;
}

/** The open dialog: the schedule one with its action and dates, Unpublish, a refusal, or none. */
type Open =
  | { readonly kind: "schedule"; readonly action: "Schedule" | "ScheduleUnpublish"; readonly from: Date | null; readonly until: Date | null; readonly checked: boolean }
  | { readonly kind: "unpublish" }
  | { readonly kind: "refused"; readonly result: PublishResult }
  | null;

/**
 * The publish split button beside Save in the edit page's toolbar of a saved rule, synonym, stopword set or curated suggestion: Publish,
 * Publish and schedule, Cancel schedule, Unpublish and Schedule unpublish, which call the page's Publish command on the saved item.
 * Disabled while the form has unsaved changes, so what goes live is what the editor sees saved.
 */
export const PublishEditTemplateActionComponent = (props: PublishActionProps) => {
  const run = usePageCommand();
  const { uiLocale: locale } = useGlobalization();
  const [open, setOpen] = useState<Open>(null);
  const [busy, setBusy] = useState(false);
  const [menuOpen, setMenuOpen] = useState(false);
  const status = props.status ?? "Draft";
  const bar = publishBar(status, props.fromUtc, props.untilUtc, true, locale);
  const unsaved = props.getDataChanged?.() ?? false;

  const command = async (action: PublishAction, from: Date | null = null, until: Date | null = null) => {
    setBusy(true);
    try {
      // A success navigates to the reloaded page with its message; a refusal is shown in a dialog.
      const result = await run<PublishResult, { action: PublishAction; version: string | null | undefined; fromUtc: string | null; untilUtc: string | null }>(
        "Publish",
        { action, version: props.version, fromUtc: from?.toISOString() ?? null, untilUtc: until?.toISOString() ?? null },
      );
      setOpen(result?.alert ? { kind: "refused", result } : null);
    } finally {
      setBusy(false);
    }
  };

  const choose = (item: BarAction) => {
    setMenuOpen(false);
    if (item.dialog === "unpublish") {
      setOpen({ kind: "unpublish" });
    } else if (item.dialog === "schedule") {
      const action = item.action === "ScheduleUnpublish" ? "ScheduleUnpublish" : "Schedule";
      const date = (iso: string | null | undefined) => (iso ? new Date(iso) : null);
      // Change schedule starts from the planned dates; Publish and schedule from a draft starts empty.
      setOpen({ kind: "schedule", action, from: status === "Draft" || status === "Unpublished" ? null : date(props.fromUtc), until: status === "Unpublished" ? null : date(props.untilUtc), checked: false });
    } else {
      void command(item.action);
    }
  };

  const schedule = open?.kind === "schedule" ? open : null;
  const refused = open?.kind === "refused" ? open.result : null;
  const errors: ScheduleErrors = schedule?.checked ? scheduleErrors(schedule.action, schedule.from, schedule.until, new Date()) : {};
  const confirmSchedule = () => {
    if (!schedule) {
      return;
    }
    const found = scheduleErrors(schedule.action, schedule.from, schedule.until, new Date());
    if (found.from || found.until) {
      setOpen({ ...schedule, checked: true });
      return;
    }
    void command(schedule.action, schedule.action === "Schedule" ? schedule.from : null, schedule.until);
  };

  if (!bar.main) {
    return null;
  }

  return (
    <>
      <SplitButton
        label={bar.main.label}
        color={bar.main.primary ? ButtonColor.Primary : ButtonColor.Secondary}
        size={ButtonSize.M}
        inProgress={busy && open === null}
        disabledState={props.disabled || unsaved ? SplitButtonDisabledState.ALL : SplitButtonDisabledState.NONE}
        title={unsaved ? text("lucenesuite.client.publish.savefirst") : text("lucenesuite.client.publish.more")}
        open={menuOpen}
        onToggle={setMenuOpen}
        onClick={() => choose(bar.main!)}
      >
        {bar.menu.map((item) => (
          <MenuItem key={item.label} primaryLabel={item.label} onClick={() => choose(item)} />
        ))}
      </SplitButton>
      <ConfirmDialog
        isOpen={open?.kind === "unpublish"}
        headline={text("lucenesuite.client.publish.unpublish.headline")}
        confirmLabel={text("lucenesuite.client.publish.action.unpublish")}
        destructive
        busy={busy}
        returnFocus
        onConfirm={() => void command("Unpublish")}
        onClose={() => setOpen(null)}
      >
        {text("lucenesuite.client.publish.unpublish.text")}
      </ConfirmDialog>
      <ConfirmDialog
        isOpen={schedule !== null}
        headline={text(
          schedule?.action === "ScheduleUnpublish"
            ? "lucenesuite.client.publish.dialog.scheduleunpublish"
            : status === "Scheduled"
              ? "lucenesuite.client.publish.dialog.changeschedule"
              : "lucenesuite.client.publish.dialog.schedule",
        )}
        confirmLabel={text("lucenesuite.client.publish.dialog.confirm")}
        busy={busy}
        returnFocus
        onConfirm={confirmSchedule}
        onClose={() => setOpen(null)}
      >
        {schedule && (
          <Stack spacing={Spacing.L}>
            {schedule.action === "Schedule" && (
              <FormItemWrapper label={text("lucenesuite.client.publish.dialog.from")} markAsRequired invalid={!!errors.from} validationMessage={errors.from}>
                <DateTimeInput value={schedule.from} showTime minDate={new Date()} onChange={(date) => setOpen({ ...schedule, from: date })} />
              </FormItemWrapper>
            )}
            <FormItemWrapper
              label={text("lucenesuite.client.publish.dialog.until")}
              explanationText={text("lucenesuite.client.publish.dialog.untilexplanation")}
              invalid={!!errors.until}
              validationMessage={errors.until}
            >
              <DateTimeInput value={schedule.until} showTime allowClear minDate={new Date()} onChange={(date) => setOpen({ ...schedule, until: date })} />
            </FormItemWrapper>
            <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.publish.dialog.localtime")}</span>
          </Stack>
        )}
      </ConfirmDialog>
      {/* A refused command: the reason, with Reload when the page is out of date. */}
      <Dialog
        isOpen={refused !== null}
        headline={text(refused?.reload ? "lucenesuite.client.publish.reload.headline" : "lucenesuite.client.publish.refused")}
        headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
        isDismissable
        shouldReturnFocusAfterClose
        onClose={() => setOpen(null)}
        cancelAction={{ label: text("lucenesuite.client.common.close"), onClick: () => setOpen(null) }}
        confirmAction={
          refused?.reload
            ? { label: text("lucenesuite.client.rules.reload"), onClick: () => window.location.reload() }
            : { label: text("lucenesuite.client.common.close"), onClick: () => setOpen(null) }
        }
      >
        {refused?.alert}
      </Dialog>
    </>
  );
};
