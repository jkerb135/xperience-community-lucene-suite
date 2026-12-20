import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { accessError, accessFields, accessLabel, accessSentences, cleanAccess, withAccess, type AccessFilter, type AssumedAccess } from "./access.ts";
import { columnArguments, defaultSides, searchArguments } from "./compare.ts";

const access = (change: Partial<AssumedAccess>): AssumedAccess => ({ field: "Audience", values: [], from: "", to: "", ...change });
const filter = (change: Partial<AccessFilter>): AccessFilter => ({ name: "Articles", status: "applied", rule: "Type = Product", assumedRule: null, unknownField: null, fields: [], ...change });

test("typing keeps blank lines, and applying drops them with repeats and fields nothing is assumed for", () => {
  const typed = withAccess(withAccess([], "Audience", { values: ["public", "", " trade ", "public"] }), "Region", { values: [""] });

  assert.deepEqual(typed[0].values, ["public", "", " trade ", "public"]);
  assert.deepEqual(cleanAccess(typed), [access({ values: ["public", "trade"] })]);
  assert.deepEqual(cleanAccess([access({ to: "2027-01-31" })]), [access({ to: "2027-01-31" })]);
});

test("changing one field keeps the others' values and places", () => {
  const both = [access({ values: ["public"] }), access({ field: "Published", from: "2026-01-01" })];

  assert.deepEqual(withAccess(both, "Audience", { values: ["trade"] }), [access({ values: ["trade"] }), both[1]]);
  assert.deepEqual(withAccess(both, "Published", { to: "2026-02-01" })[1], access({ field: "Published", from: "2026-01-01", to: "2026-02-01" }));
});

test("values the server would refuse are named before they are sent", () => {
  assert.equal(accessError(access({ from: "2026-02-01", to: "2026-01-31" })), "This must not be before the start.");
  assert.equal(accessError(access({ from: "2026-02-01", to: "2026-02-01" })), undefined);
  assert.equal(accessError(access({ to: "2026-01-31" })), undefined);
  assert.equal(accessError(access({ values: Array.from({ length: 21 }, (_, i) => `v${i}`) })), "Enter at most 20 values.");
  assert.equal(accessError(access({ values: ["x".repeat(257)] })), "Each value can have at most 256 characters.");
});

test("a chip names the field and what is assumed for it", () => {
  assert.deepEqual(
    [{ values: ["public", "trade"] }, { from: "2026-01-01", to: "2026-02-01" }, { from: "2026-01-01" }, { to: "2026-02-01" }].map((change) => accessLabel(access(change))),
    ["Audience = public, trade", "Audience 2026-01-01 to 2026-02-01", "Audience from 2026-01-01", "Audience up to 2026-02-01"].map((label) => `Assumed access: ${label}`),
  );
});

test("a field several filters test is offered once", () => {
  const type = { name: "Type", isDate: false };
  const published = { name: "Published", isDate: true };

  assert.deepEqual(accessFields([filter({ fields: [type, published] }), filter({ fields: [type] })]), [type, published]);
});

test("each filter says what it shows, or why it shows nothing", () => {
  assert.deepEqual(accessSentences(filter({})), ["Shows Type = Product."]);
  assert.deepEqual(accessSentences(filter({ assumedRule: "Type = Tool" })), ["Shows Type = Product.", "With your assumed values: Type = Tool."]);
  assert.match(accessSentences(filter({ status: "unknownField", unknownField: "Audiense" }))[0], /Audiense/);
  for (const status of ["failed", "empty"] as const) {
    assert.match(accessSentences(filter({ status, rule: null }))[0], /nothing is shown/);
  }
});

test("a Results search and both Compare columns send the assumed access values, and none when nothing is assumed", () => {
  const assumed = [access({ values: ["public"] })];
  const sides = defaultSides(false, true, false);
  const search = { query: "oak", page: 1, pageSize: 10, facets: {} };

  assert.deepEqual(searchArguments(search, sides.tuned, [], undefined, null, null, [], assumed).assumedAccess, assumed);
  for (const side of [sides.baseline, sides.tuned]) {
    assert.deepEqual(columnArguments("oak", {}, 20, side, [], null, undefined, null, null, [], assumed).assumedAccess, assumed);
  }
  assert.equal("assumedAccess" in searchArguments(search, sides.tuned, []), false);
});
