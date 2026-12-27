import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { formatInstant, publishBar, scheduleErrors } from "./state.ts";

const FROM = "2026-12-01T09:00:00.0000000Z";
const UNTIL = "2027-01-04T09:00:00.0000000Z";
const at = (iso: string) => formatInstant(iso, "en-US");

// Bug: a status shows the wrong badge, dates or actions, so an editor publishes what is live or can't take a live item down.
test("each status shows its content hub badge, its dates and the actions it offers", () => {
  const cases = [
    ["Draft", null, null, false, "xp-edit", "Draft", null, "Publish", true, ["Publish and schedule…"]],
    ["Scheduled", FROM, UNTIL, false, "xp-clock", "Scheduled", `Goes live ${at(FROM)} · until ${at(UNTIL)}`, "Publish now", false, ["Change schedule…", "Cancel schedule"]],
    ["Published", FROM, null, true, "xp-check-circle", "Published", `Since ${at(FROM)}`, "Unpublish", false, ["Schedule unpublish…"]],
    ["Published", FROM, UNTIL, true, "xp-check-circle", "Published", `Since ${at(FROM)} · until ${at(UNTIL)}`, "Unpublish", false, ["Schedule unpublish…"]],
    ["Unpublished", FROM, UNTIL, false, "xp-minus-circle", "Unpublished", `Since ${at(UNTIL)}`, "Publish", true, ["Publish and schedule…"]],
  ] as const;
  for (const [status, from, until, success, icon, label, detail, main, primary, menu] of cases) {
    const bar = publishBar(status, from, until, true, "en-US");
    assert.deepEqual(
      { success: bar.success, icon: bar.icon, label: bar.label, detail: bar.detail, main: bar.main?.label, primary: bar.main?.primary, menu: bar.menu.map((item) => item.label) },
      { success, icon, label, detail, main, primary, menu: [...menu] },
      status,
    );
  }
});

// Bug: Unpublish runs without its confirmation, or a schedule action runs without the dialog that asks for its dates.
test("unpublish confirms and the schedule actions open the dialog; the rest run at once", () => {
  assert.equal(publishBar("Published", FROM, null, true, "en-US").main?.dialog, "unpublish");
  assert.deepEqual(publishBar("Scheduled", FROM, null, true, "en-US").menu.map((item) => [item.action, item.dialog]), [["Schedule", "schedule"], ["CancelSchedule", null]]);
  assert.equal(publishBar("Draft", null, null, true, "en-US").main?.dialog, null);
});

// Bug: an editor without the permission, or on the create page, gets publish buttons the server refuses.
test("without the right to act the bar shows only the badge and the dates", () => {
  const bar = publishBar("Published", FROM, null, false, "en-US");
  assert.equal(bar.main, null);
  assert.deepEqual(bar.menu, []);
  assert.equal(bar.label, "Published");
});

// Bug: the dialog lets through a schedule the server refuses, or refuses one it accepts.
test("the schedule dialog requires a publish date and an unpublish date after it and in the future", () => {
  const now = new Date("2026-12-20T12:00:00Z");
  const later = new Date("2026-12-24T12:00:00Z");
  const latest = new Date("2026-12-31T12:00:00Z");
  assert.deepEqual(scheduleErrors("Schedule", later, latest, now), {});
  assert.deepEqual(scheduleErrors("Schedule", later, null, now), {});
  assert.deepEqual(scheduleErrors("Schedule", null, null, now), { from: "Choose when it goes live." });
  assert.deepEqual(scheduleErrors("Schedule", latest, later, now), { until: "Unpublish on must be later than Publish on." });
  assert.deepEqual(scheduleErrors("Schedule", later, new Date("2026-12-19T12:00:00Z"), now), { until: "Unpublish on must be in the future." });
  // A publish date that has passed while the dialog was open publishes now, so only the unpublish date's future matters.
  assert.deepEqual(scheduleErrors("Schedule", new Date("2026-12-01T00:00:00Z"), later, now), {});
  assert.deepEqual(scheduleErrors("ScheduleUnpublish", new Date("2026-12-01T00:00:00Z"), null, now), {});
  assert.deepEqual(scheduleErrors("ScheduleUnpublish", new Date("2026-12-01T00:00:00Z"), later, now), {});
});
