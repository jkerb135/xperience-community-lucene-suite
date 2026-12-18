import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  EMPTY,
  PRESET,
  addCondition,
  addGroup,
  fieldControl,
  newCondition,
  parseConditions,
  partitionConditionErrors,
  removeCondition,
  removeGroup,
  serializeConditions,
  setGroupMatch,
  withEdits,
} from "./conditions.ts";

const stored = JSON.stringify({
  match: "all",
  groups: [
    {
      match: "any",
      conditions: [
        { type: PRESET.queryText, properties: { anchoring: "is", pattern: "gouge" } },
        { type: "Acme.CartValue", properties: { minimum: 50, currency: { code: "EUR" } } },
      ],
    },
    { match: "all", conditions: [{ type: "Acme.NoSettings" }] },
  ],
});

test("unchanged conditions are posted as stored, an unknown type's entry and its settings included", () => {
  assert.equal(serializeConditions(parseConditions(stored)!), stored);
});

test("a blank value or an empty list is a rule without conditions; other values the grouped shape cannot read are left alone", () => {
  assert.deepEqual(parseConditions(""), EMPTY);
  assert.deepEqual(parseConditions("[]"), EMPTY);
  assert.equal(parseConditions("[{"), null);
  assert.equal(parseConditions('[{"anchoring":"contains","pattern":""}]'), null);
  assert.equal(parseConditions('{"groups":{}}'), null);
});

test("adding a group creates it matched by all, holding the picked condition; adding a condition appends it to its group", () => {
  const model = addCondition(addGroup(EMPTY, newCondition(PRESET.facet)), 0, newCondition("Acme.CartValue"));

  assert.equal(
    serializeConditions(model),
    JSON.stringify({ match: "any", groups: [{ match: "all", conditions: [{ type: PRESET.facet, properties: { dimension: "", value: "" } }, { type: "Acme.CartValue" }] }] }),
  );
});

test("removing a condition keeps its group until its last condition goes, which removes the group", () => {
  const model = parseConditions(stored)!;

  const fewer = removeCondition(model, 0, 0);
  assert.deepEqual(fewer.groups.map((group) => group.conditions.map((entry) => entry.type)), [["Acme.CartValue"], ["Acme.NoSettings"]]);

  const groupGone = removeCondition(fewer, 0, 0);
  assert.deepEqual(groupGone.groups.map((group) => group.conditions.map((entry) => entry.type)), [["Acme.NoSettings"]]);
  assert.deepEqual(removeGroup(groupGone, 0).groups, []);
});

test("switching a group between any and all changes only that group", () => {
  const model = setGroupMatch(parseConditions(stored)!, 1, "any");

  assert.deepEqual([model.match, ...model.groups.map((group) => group.match)], ["all", "any", "any"]);
});

test("server errors land on their condition, their group, or the whole field", () => {
  const errors = partitionConditionErrors([
    { path: "groups[1].conditions[0].properties.contactGroups[2]", message: "a" },
    { path: "groups[1].conditions[0]", message: "b" },
    { path: "groups[1].conditions", message: "c" },
    { path: "groups[10].conditions[0].type", message: "d" },
    { path: "match", message: "e" },
  ]);

  assert.deepEqual(errors.entry(1, 0).map((error) => [error.field, error.message]), [["properties.contactGroups[2]", "a"], ["", "b"]]);
  assert.deepEqual(errors.entry(10, 0).map((error) => error.field), ["type"]);
  assert.deepEqual(errors.entry(1, 1), []);
  assert.deepEqual(errors.group(1).map((error) => error.message), ["c"]);
  assert.deepEqual(errors.field.map((error) => error.message), ["e"]);
});

test("a developer's edited field is saved under its stored camel-case name, and fields left alone keep their stored value", () => {
  const settings = withEdits({ minimumResults: 1, currency: { code: "EUR" } }, { MinimumResults: 3, URLValue: "x", ID: 7 });

  assert.deepEqual(settings, { minimumResults: 3, currency: { code: "EUR" }, urlValue: "x", id: 7 });
});

// Bug: an index that lists no fields, or a failed or malformed answer, shows an empty drop-down nobody can pick from.
test("the field is picked from the index's fields only when it lists some; otherwise it is typed", () => {
  assert.equal(fieldControl(undefined), "loading");
  assert.equal(fieldControl({ readable: true, fields: ["Brand", "Title"] }), "select");
  assert.equal(fieldControl({ readable: true, fields: [] }), "input");
  assert.equal(fieldControl({ readable: false, fields: [] }), "input");
  assert.equal(fieldControl(null), "input");
  assert.equal(fieldControl({ readable: true } as never), "input");
});
