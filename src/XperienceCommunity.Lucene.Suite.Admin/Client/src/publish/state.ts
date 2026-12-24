import { text } from "../text.ts";

/** An item's publish status, as the server worked it out when the page loaded. */
export type PublishStatus = "Draft" | "Scheduled" | "Published" | "Unpublished";

/** What the page's Publish command does (PublishAction on the server). */
export type PublishAction = "Publish" | "Schedule" | "CancelSchedule" | "Unpublish" | "ScheduleUnpublish";

/** A publish action as the bar offers it; `dialog` names what opens before the command runs, null for none. */
export interface BarAction {
  readonly action: PublishAction;
  readonly label: string;
  readonly dialog: "schedule" | "unpublish" | null;
}

/** The status bar of an item: badge, dates and actions. */
export interface PublishBar {
  /** Whether the badge is the success one (Published). */
  readonly success: boolean;
  readonly icon: "xp-edit" | "xp-clock" | "xp-check-circle" | "xp-minus-circle";
  readonly label: string;
  /** The dates beside the badge, such as "Since Dec 20, 2026, 9:00 AM · until Jan 4, 2027, 9:00 AM"; null for none. */
  readonly detail: string | null;
  /** The split button's main half and whether it is the primary one; null when the editor can't publish. */
  readonly main: (BarAction & { readonly primary: boolean }) | null;
  /** The split button's menu. */
  readonly menu: readonly BarAction[];
}

/**
 * A UTC instant from the server as the editor reads it: date and time in the browser's time zone, in the admin's format.
 * @param iso ISO 8601 instant.
 * @param locale The admin's formatting culture.
 */
export const formatInstant = (iso: string, locale: string | undefined) =>
  new Intl.DateTimeFormat(locale, { dateStyle: "medium", timeStyle: "short" }).format(new Date(iso));

/**
 * The bar of an item: Draft (edit icon), Scheduled (clock) with its go-live date, Published (success, check circle) since its publish date,
 * Unpublished (minus circle) since its unpublish date; an unpublish date still ahead is added after "until". Draft and Unpublished offer
 * Publish (primary) with Publish and schedule; Scheduled offers Publish now with Change schedule and Cancel schedule; Published offers
 * Unpublish with Schedule unpublish. No actions on the create page or without the manage permission.
 * @param status The status.
 * @param fromUtc When it goes or went live; null for a draft.
 * @param untilUtc When it stops or stopped being live; null for none.
 * @param canAct Whether the editor may publish it now: it is saved and the editor has the permission.
 * @param locale The admin's formatting culture.
 */
export const publishBar = (
  status: PublishStatus,
  fromUtc: string | null | undefined,
  untilUtc: string | null | undefined,
  canAct: boolean,
  locale: string | undefined,
): PublishBar => {
  const until = untilUtc ? text("lucenesuite.client.publish.detail.until", { date: formatInstant(untilUtc, locale) }) : null;
  const join = (...parts: (string | null)[]) => parts.filter((part): part is string => part !== null).join(" · ") || null;
  const act = (action: PublishAction, key: string, dialog: BarAction["dialog"] = null): BarAction => ({ action, label: text(key), dialog });
  const publish = act("Publish", "lucenesuite.client.publish.action.publish");
  const schedule = act("Schedule", "lucenesuite.client.publish.action.schedule", "schedule");
  const bar = (
    success: boolean,
    icon: PublishBar["icon"],
    detail: string | null,
    main: BarAction & { readonly primary: boolean },
    menu: readonly BarAction[],
  ): PublishBar => ({
    success,
    icon,
    label: text(
      status === "Scheduled"
        ? "lucenesuite.client.publish.status.scheduled"
        : status === "Published"
          ? "lucenesuite.client.publish.status.published"
          : status === "Unpublished"
            ? "lucenesuite.client.publish.status.unpublished"
            : "lucenesuite.client.publish.status.draft",
    ),
    detail,
    main: canAct ? main : null,
    menu: canAct ? menu : [],
  });

  switch (status) {
    case "Scheduled":
      return bar(
        false,
        "xp-clock",
        join(fromUtc ? text("lucenesuite.client.publish.detail.golive", { date: formatInstant(fromUtc, locale) }) : null, until),
        { ...act("Publish", "lucenesuite.client.publish.action.publishnow"), primary: false },
        [act("Schedule", "lucenesuite.client.publish.action.changeschedule", "schedule"), act("CancelSchedule", "lucenesuite.client.publish.action.cancelschedule")],
      );
    case "Published":
      return bar(
        true,
        "xp-check-circle",
        join(fromUtc ? text("lucenesuite.client.publish.detail.since", { date: formatInstant(fromUtc, locale) }) : null, until),
        { ...act("Unpublish", "lucenesuite.client.publish.action.unpublish", "unpublish"), primary: false },
        [act("ScheduleUnpublish", "lucenesuite.client.publish.action.scheduleunpublish", "schedule")],
      );
    case "Unpublished":
      return bar(
        false,
        "xp-minus-circle",
        untilUtc ? text("lucenesuite.client.publish.detail.since", { date: formatInstant(untilUtc, locale) }) : null,
        { ...publish, primary: true },
        [schedule],
      );
    default:
      return bar(false, "xp-edit", null, { ...publish, primary: true }, [schedule]);
  }
};

/** The schedule dialog's field errors; an absent one is valid. */
export interface ScheduleErrors {
  readonly from?: string;
  readonly until?: string;
}

/**
 * Checks the schedule dialog as the server will: a publish date is required unless only the unpublish date is scheduled; the unpublish
 * date, when set, must be in the future and later than the publish date. A publish date in the past publishes now.
 * @param action Schedule, or ScheduleUnpublish (the publish date is the item's and is not edited).
 * @param from The publish date.
 * @param until The unpublish date; null for none.
 * @param now The current moment.
 * @returns The errors; empty when the dialog can be confirmed.
 */
export const scheduleErrors = (action: "Schedule" | "ScheduleUnpublish", from: Date | null, until: Date | null, now: Date): ScheduleErrors => {
  const fromError = action === "Schedule" && from === null ? text("lucenesuite.client.publish.error.fromrequired") : undefined;
  const start = from === null || from < now ? now : from;
  const untilError =
    until === null
      ? undefined
      : until <= now
        ? text("lucenesuite.client.publish.error.untilpast")
        : until <= start
          ? text("lucenesuite.client.publish.error.untilafterfrom")
          : undefined;
  return { ...(fromError && { from: fromError }), ...(untilError && { until: untilError }) };
};
