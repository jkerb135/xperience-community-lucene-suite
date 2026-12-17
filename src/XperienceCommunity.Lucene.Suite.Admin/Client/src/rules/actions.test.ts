import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  ACTION,
  actionCards,
  addHides,
  addPins,
  customDataText,
  integerOrText,
  newAction,
  parseActions,
  partitionActionErrors,
  respectFilters,
  serializeActions,
  setRespectFilters,
  withCustomData,
} from "./actions.ts";

const A = "11111111-1111-1111-1111-111111111111";
const B = "22222222-2222-2222-2222-222222222222";
const C = "33333333-3333-3333-3333-333333333333";

const stored = JSON.stringify([
  { type: ACTION.pin, properties: { itemGuid: A, position: 1, respectFilters: true } },
  { type: "Acme.Promote", properties: { brand: "Acme", weights: [1, 2], nested: { deep: null } } },
  { type: ACTION.hide, properties: { itemGuid: B } },
  { type: ACTION.pin, properties: { itemGuid: C, position: 3, respectFilters: false } },
  { type: "Acme.NoSettings" },
  { type: ACTION.customData, properties: { data: { banner: "x" } } },
]);

test("unchanged actions are posted as stored, unknown types and their settings included", () => {
  assert.equal(serializeActions(parseActions(stored)!), stored);
});

test("a blank value is no actions; a value that is not a list is left alone", () => {
  assert.deepEqual(parseActions(" "), []);
  assert.equal(parseActions("{"), null);
  assert.equal(parseActions('{"pins":[]}'), null);
});

test("each built-in type gets one card for all its actions, in the order it first appears; every other action gets its own", () => {
  const cards = actionCards(parseActions(stored)!);

  assert.deepEqual(
    cards.map((card) => [card.type, card.indexes]),
    [
      [ACTION.pin, [0, 3]],
      ["Acme.Promote", [1]],
      [ACTION.hide, [2]],
      ["Acme.NoSettings", [4]],
      [ACTION.customData, [5]],
    ],
  );
  assert.deepEqual(actionCards([newAction("luceneSuite.boost"), newAction(ACTION.boost)]).length, 1);
});

// Bug: opening a rule whose pins differ and saving it sets every pin to the checkbox's value, or the checkbox no longer changes them.
test("pins that differ keep their own filter setting until the checkbox changes, which then sets every pin", () => {
  const entries = parseActions(stored)!;

  assert.equal(respectFilters(entries), null);
  const added = addPins(entries, [B]);
  assert.deepEqual(JSON.parse(serializeActions(added)).slice(0, 6), JSON.parse(stored));
  assert.equal(JSON.parse(serializeActions(added))[6].properties.respectFilters, true);

  const all = setRespectFilters(entries, false);
  assert.equal(respectFilters(all), false);
  assert.deepEqual(
    JSON.parse(serializeActions(all)).map((action: { properties?: { respectFilters?: boolean } }) => action.properties?.respectFilters),
    [false, undefined, undefined, false, undefined, undefined],
  );
  assert.equal(JSON.parse(serializeActions(addPins(all, [B])))[6].properties.respectFilters, false);
});

test("new pins take the lowest free positions and skip items already pinned; new hides skip items already hidden", () => {
  const entries = parseActions(stored)!;

  const pins = JSON.parse(serializeActions(addPins(entries, [A.toUpperCase(), B, C, "44444444-4444-4444-4444-444444444444"]))).slice(6);
  assert.deepEqual(pins.map((pin: { properties: { position: number } }) => pin.properties.position), [2, 4]);

  const hides = JSON.parse(serializeActions(addHides(entries, [B, A, A]))).slice(6);
  assert.deepEqual(hides, [{ type: ACTION.hide, properties: { itemGuid: A } }]);
});

test("custom data text is saved as its JSON value once it reads as one, and as typed until then", () => {
  const [entry] = parseActions(JSON.stringify([{ type: ACTION.customData, properties: { data: { a: 1 } } }]))!;

  assert.equal(customDataText(entry), '{\n  "a": 1\n}');
  const typing = withCustomData(entry, '{"a":');
  assert.deepEqual([customDataText(typing), serializeActions([typing])], ['{"a":', JSON.stringify([{ type: ACTION.customData, properties: { data: '{"a":' } }])]);
  assert.equal(serializeActions([withCustomData(entry, '{"b":2}')]), JSON.stringify([{ type: ACTION.customData, properties: { data: { b: 2 } } }]));
});

test("server errors land on their action or on the whole field", () => {
  const errors = partitionActionErrors([
    { path: "actions[3].properties.position", message: "a" },
    { path: "actions[3]", message: "b" },
    { path: "actions[12].type", message: "c" },
    { path: "actions", message: "d" },
  ]);

  assert.deepEqual(errors.entry(3).map((error) => [error.field, error.message]), [["properties.position", "a"], ["", "b"]]);
  assert.deepEqual(errors.entry(12).map((error) => error.field), ["type"]);
  assert.deepEqual(errors.entry(1), []);
  assert.deepEqual(errors.field.map((error) => error.message), ["d"]);
});

// Bug: a position or strength typed as "1.5" or "x" is saved as some number, so the server never reports it on its input.
test("a number field posts an integer as a number and anything else as typed", () => {
  assert.deepEqual(["12", " -40 ", "1.5", "x", ""].map(integerOrText), [12, -40, "1.5", "x", ""]);
});
