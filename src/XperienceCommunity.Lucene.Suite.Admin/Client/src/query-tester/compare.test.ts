import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  addAssumed,
  assumedLabel,
  columnArguments,
  compareSummary,
  defaultSides,
  draftArgument,
  markerLabel,
  missingFrom,
  rankChanges,
  groupLabel,
  searchArguments,
  simulatedMember,
  toggleGroup,
  unavailableGroups,
  type AssumedCondition,
} from "./compare.ts";

const hits = (...guids: Array<string | null>) => guids.map((itemGuid) => ({ itemGuid }));

test("without a draft, defaults compare an untuned baseline with a tuned column, both as the shared visitor", () => {
  assert.deepEqual(defaultSides(false, true, false), {
    baseline: { applyRules: false, applySynonyms: false, applyStopwords: false, applyTypoTolerance: false, contactGroups: null, assumed: null, draftWeights: false },
    tuned: { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: false, contactGroups: null, assumed: null, draftWeights: false },
  });
});

test("without a draft, typo tolerance starts off for Baseline and at the index's saved state for Tuned", () => {
  const on = defaultSides(false, true, true);
  assert.equal(on.baseline.applyTypoTolerance, false);
  assert.equal(on.tuned.applyTypoTolerance, true);
  assert.equal(defaultSides(false, true, false).tuned.applyTypoTolerance, false);
});

test("with a draft, both columns search as a visitor does and only the draft weights differ", () => {
  for (const typoTolerance of [true, false]) {
    const visitor = { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoTolerance, contactGroups: null, assumed: null };
    assert.deepEqual(defaultSides(true, true, typoTolerance), {
      baseline: { ...visitor, draftWeights: false },
      tuned: { ...visitor, draftWeights: true },
    });
  }
});

test("a draft the host's search cannot use leaves both columns equal", () => {
  const sides = defaultSides(true, false, true);
  assert.deepEqual(sides.baseline, sides.tuned);
  assert.equal(sides.tuned.draftWeights, false);
});

test("each column sends its typo tolerance switch explicitly, on or off, with the draft only when used", () => {
  const draft = '{"Summary":5,"Title":1}';
  const sides = defaultSides(true, true, true);

  const baseline = columnArguments("runnig", {}, 20, { ...sides.baseline, applyTypoTolerance: false }, [], draft);
  const tuned = columnArguments("runnig", {}, 20, sides.tuned, [], draft);

  assert.equal(baseline.applyTypoTolerance, false);
  assert.ok("applyTypoTolerance" in baseline);
  assert.equal(tuned.applyTypoTolerance, true);
  assert.deepEqual(tuned, {
    query: "runnig",
    page: 1,
    pageSize: 20,
    facets: {},
    applyRules: true,
    applySynonyms: true,
    applyStopwords: true,
    applyTypoTolerance: true,
    contactGroups: [],
    draftFieldWeights: draft,
  });
  assert.equal("draftFieldWeights" in baseline, false);
});

test("both columns send the shared developer filters and sort", () => {
  const sides = defaultSides(true, true, false);
  const developer = {
    rows: [{ key: 1, field: "Audience", condition: "equals" as const, type: "text" as const, value: "public", from: "", to: "", access: true }],
    sort: { field: "Price", type: "double" as const, descending: false },
  };

  for (const side of [sides.baseline, sides.tuned]) {
    const args = columnArguments("bowl", {}, 20, side, [], null, developer);
    assert.deepEqual(args.filters, [{ field: "Audience", condition: "equals", type: null, value: "public", from: null, to: null, access: true }]);
    assert.deepEqual(args.sort, { field: "Price", type: "double", descending: false });
  }
});

test("both columns and a Results search send the chosen language, and every language sends none", () => {
  const sides = defaultSides(false, true, false);
  const steps = { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: true };

  for (const side of [sides.baseline, sides.tuned]) {
    assert.equal(columnArguments("bowl", {}, 20, side, [], null, undefined, "de").languageName, "de");
    assert.equal("languageName" in columnArguments("bowl", {}, 20, side, [], null), false);
  }
  assert.equal(searchArguments({ query: "bowl", page: 2, pageSize: 10, facets: {} }, steps, [], undefined, "de").languageName, "de");
  assert.equal("languageName" in searchArguments({ query: "bowl", page: 2, pageSize: 10, facets: {} }, steps, [], undefined, null), false);
});

// Bug: a column or a Results search drops the chosen test variant, so it shows the index as it is under the variant's name.
test("a chosen test variant is sent by the column and the Results search that use it, and none sends nothing", () => {
  const { tuned } = defaultSides(true, false, false);
  const steps = { applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: true };
  const b = { testId: 7, key: "b" };

  assert.deepEqual(
    [columnArguments("bowl", {}, 20, tuned, [], null, undefined, null, b), searchArguments({ query: "bowl", page: 1, pageSize: 10, facets: {} }, steps, [], undefined, null, b)].map(
      (args) => [args.testId, args.variantKey],
    ),
    [
      [7, "b"],
      [7, "b"],
    ],
  );
  assert.equal("testId" in columnArguments("bowl", {}, 20, tuned, [], null), false);
});

// Bug: a column's own contact groups leak into the other column, or a column without its own stops following the shared visitor.
test("a column without its own contact groups follows the shared ones; a column with its own does not", () => {
  const { baseline, tuned } = defaultSides(false, true, false);
  const own = { ...tuned, contactGroups: ["wholesale"] };
  const none = { ...tuned, contactGroups: [] };

  for (const shared of [[], ["VIP"], ["VIP", "mobile"]]) {
    assert.deepEqual(columnArguments("mug", {}, 20, baseline, shared, null).contactGroups, shared);
    assert.deepEqual(columnArguments("mug", {}, 20, own, shared, null).contactGroups, ["wholesale"]);
    // Its own contact groups can also be none: that column stays a visitor in no group.
    assert.deepEqual(columnArguments("mug", {}, 20, none, shared, null).contactGroups, []);
  }
});

// Bug: a column's own assumed conditions leak into the other column, the shared ones stop applying to a column without its own, or more
// than the server's limit can be added.
test("assumed conditions apply per column like contact groups, are sent only when chosen, and stop at the limit", () => {
  const { baseline, tuned } = defaultSides(false, true, false);
  const editors = { type: "LuceneSuite.MemberRole", properties: { memberRoles: ["editors"] } };
  const signedIn = { type: "LuceneSuite.SignedInMember", properties: null };
  const own = { ...tuned, assumed: addAssumed([], editors, 10) };

  assert.deepEqual(columnArguments("mug", {}, 20, baseline, [], null, undefined, null, null, [signedIn]).assumedConditions, [signedIn]);
  assert.deepEqual(columnArguments("mug", {}, 20, own, [], null, undefined, null, null, [signedIn]).assumedConditions, [editors]);
  assert.equal("assumedConditions" in columnArguments("mug", {}, 20, { ...own, assumed: own.assumed.filter((condition) => condition !== editors) }, [], null, undefined, null, null, [signedIn]), false);
  assert.equal("assumedConditions" in columnArguments("mug", {}, 20, baseline, [], null), false);

  const full = Array.from({ length: 10 }, () => signedIn).reduce<readonly AssumedCondition[]>((list, condition) => addAssumed(list, condition, 10), []);
  assert.equal(full.length, 10);
  assert.equal(addAssumed(full, editors, 10), full);
});

// Bug: two assumed Member is in role conditions read the same, or a type the site no longer registers shows nothing.
test("an assumed condition's label names its type and member roles, else its identifier", () => {
  const types = [{ identifier: "LuceneSuite.MemberRole", displayName: "Member is in role" }];
  assert.equal(assumedLabel({ type: "luceneSuite.memberRole", properties: { memberRoles: ["editors", "authors"] } }, types), "Member is in role: editors, authors");
  assert.equal(assumedLabel({ type: "Gone.Type", properties: null }, types), "Gone.Type");
});

// Bug: the Visitor line names a different member than the server simulates, so the tester shows documents the line says the visitor can't see.
test("the simulated member is anonymous, a signed-in member, or a member in the union of the assumed roles", () => {
  const signedIn = { type: "luceneSuite.signedInMember", properties: null };
  const hr = { type: "LuceneSuite.MemberRole", properties: { memberRoles: ["HR", " "] } };
  const billing = { type: "LuceneSuite.MemberRole", properties: { memberRoles: ["Billing", "HR"] } };
  assert.equal(simulatedMember([]), "Anonymous");
  assert.equal(simulatedMember([{ type: "LuceneSuite.ContactGroup", properties: null }]), "Anonymous");
  assert.equal(simulatedMember([signedIn]), "Signed-in member");
  assert.equal(simulatedMember([signedIn, hr, billing]), "Member in roles: HR, Billing");
});

test("a Results search carries the shared contact groups with its page and switches", () => {
  const steps = { applyRules: true, applySynonyms: false, applyStopwords: true, applyTypoTolerance: false };
  assert.deepEqual(searchArguments({ query: "mug", page: 3, pageSize: 25, facets: { Color: ["Red"] } }, steps, ["VIP"]), {
    query: "mug",
    page: 3,
    pageSize: 25,
    facets: { Color: ["Red"] },
    ...steps,
    contactGroups: ["VIP"],
  });
});

test("a handed-over draft turns on draft weights for Tuned only, and only Tuned sends it", () => {
  const draft = '{"Summary":5,"Title":1}';
  const sides = defaultSides(true, true, false);

  assert.equal(sides.baseline.draftWeights, false);
  assert.equal(sides.tuned.draftWeights, true);
  assert.deepEqual(draftArgument(sides.tuned, draft), { draftFieldWeights: draft });
  assert.deepEqual(draftArgument(sides.baseline, draft), {});
  // Switched off, or no draft at all: the saved settings are searched.
  assert.deepEqual(draftArgument({ ...sides.tuned, draftWeights: false }, draft), {});
  assert.deepEqual(draftArgument(sides.tuned, null), {});
});

test("rank changes: up, down, new and unchanged", () => {
  assert.deepEqual(rankChanges(hits("a", "b", "c"), hits("c", "a", "d", "b")), [
    { kind: "up", by: 2 },
    { kind: "down", by: 1 },
    { kind: "new" },
    { kind: "down", by: 2 },
  ]);
  assert.deepEqual(rankChanges(hits("a", "b"), hits("a", "b")), [{ kind: "same" }, { kind: "same" }]);
});

test("multilingual duplicates neither shift ranks nor count as new; hits without an ItemGuid get no marker", () => {
  // Baseline returns a's two language documents; Tuned returns them too, plus a pinned b first.
  assert.deepEqual(rankChanges(hits("a", "A", "c"), hits("b", "a", "A", "c", null)), [
    { kind: "new" },
    { kind: "down", by: 1 },
    { kind: "same" },
    { kind: "down", by: 1 },
    { kind: "same" },
  ]);
});

test("the compare summary counts moved, new and dropped items and checks the top 3", () => {
  // c moved up, a and b moved down, d is new, e was dropped; the first three differ.
  assert.equal(compareSummary(hits("a", "b", "c", "e"), hits("c", "a", "d", "b"), 20), "Tuned changed 4 of the top 20 · 1 new · 1 dropped · top 3 changed");
  // Only the fifth item moved, and the dropped item frees its place, so the first three stay.
  assert.equal(compareSummary(hits("a", "b", "c", "d", "e"), hits("a", "b", "c", "e"), 10), "Tuned changed 1 of the top 10 · 1 dropped · top 3 unchanged");
  assert.equal(compareSummary(hits("a", "b"), hits("a", "b"), 20), "No changes in the top 20");
  assert.equal(compareSummary([], [], 20), "No changes in the top 20");
  // With a test variant chosen, the summary names the variant's column instead of Tuned.
  assert.equal(compareSummary(hits("a", "b"), hits("b", "a"), 20, "Variant B: Titles first"), "Variant B: Titles first changed 2 of the top 20 · top 3 changed");
});

test("the compare summary counts each item once and leaves out hits without an ItemGuid", () => {
  // a's second language document and the GUID-less hits change nothing.
  assert.equal(compareSummary(hits("a", "A", "b", null), hits("a", "b", null, "B"), 20), "No changes in the top 20");
  assert.equal(compareSummary(hits("a", "A", "b"), hits("b", "a", "A"), 20), "Tuned changed 2 of the top 20 · top 3 changed");
});

test("missing lists Baseline items Tuned did not return, once each", () => {
  assert.deepEqual(missingFrom(hits("a", "x", "X", "b", null), hits("b", "a")), hits("x"));
});

// Bug: toggling one group's checkbox adds a duplicate, drops or reorders another chosen group, or leaves an unchecked group chosen.
test("toggling a contact group changes only that group, by code name", () => {
  assert.deepEqual(toggleGroup(["VIP", "Gold"], "Coffee_lovers", true), ["VIP", "Gold", "Coffee_lovers"]);
  assert.deepEqual(toggleGroup(["VIP", "Gold"], "VIP", true), ["VIP", "Gold"]);
  assert.deepEqual(toggleGroup(["VIP", "Gold", "Coffee_lovers"], "Gold", false), ["VIP", "Coffee_lovers"]);
  assert.deepEqual(toggleGroup(["VIP"], "vip", false), ["VIP"], "code names match exactly, as at runtime");
});

// Bug: a chip shows a group's code name where its display name is known, or nothing for a group that is no longer listed.
test("chips show a contact group's display name, else its code name", () => {
  const groups = [{ name: "Coffee_lovers", displayName: "Coffee lovers" }];
  assert.equal(groupLabel("Coffee_lovers", groups), "Coffee lovers");
  assert.equal(groupLabel("Gone", groups), "Gone");
});

test("marker labels are readable and announced", () => {
  assert.deepEqual(markerLabel({ kind: "up", by: 1 }), { text: "1", hidden: "1 place up" });
  assert.deepEqual(markerLabel({ kind: "down", by: 3 }), { text: "3", hidden: "3 places down" });
  assert.deepEqual(markerLabel({ kind: "new" }), { text: "New", hidden: "Not in Baseline" });
  // With a test variant chosen, the left column is the control.
  assert.deepEqual(markerLabel({ kind: "new" }, true), { text: "New", hidden: "Not in the control" });
  assert.deepEqual(markerLabel({ kind: "same" }), { text: "—", hidden: "Unchanged" });
});

// Bug: under the customer data platform the editor is told to ask for Contact groups access, or a loading or failed list claims groups are
// unavailable.
test("unavailable groups say why: customer data platform first, then permission", () => {
  assert.equal(unavailableGroups({ allowed: false, customerDataPlatform: true }), "Contact groups aren't available while Kentico's customer data platform is on.");
  assert.equal(unavailableGroups({ allowed: false, customerDataPlatform: false }), "You need Contact groups access to pick contact groups.");
  assert.equal(unavailableGroups({ allowed: false }), "You need Contact groups access to pick contact groups.");
  assert.equal(unavailableGroups({ allowed: true }), undefined);
  assert.equal(unavailableGroups(undefined), undefined);
  assert.equal(unavailableGroups(null), undefined);
});
