import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  addReason,
  addVariant,
  blockErrors,
  changesNothing,
  evenSplit,
  listErrors,
  parseVariants,
  removeReason,
  removeVariant,
  serializeVariants,
  splitText,
  type VariantDraft,
} from "./variants.ts";

const KEYS = ["control", "b", "c", "d"];
const KINDS = { fieldWeights: "weights", typoEnabled: "switch", typoWeight: "number" } as const;
const variant = (key: string, traffic: string, name = key === "control" ? "Control" : `Variant ${key.toUpperCase()}`): VariantDraft => ({
  key,
  name,
  traffic,
  rankingMethod: "",
  settings: [],
  rulesOff: [],
  rulesOn: [],
});

test("an even split gives the control the remainder", () => {
  assert.deepEqual(evenSplit(2), [50, 50]);
  assert.deepEqual(evenSplit(3), [34, 33, 33]);
  assert.deepEqual(evenSplit(4), [25, 25, 25, 25]);
});

test("adding a variant takes the next key and its default name and splits evenly, up to 4 with a reason at the limit", () => {
  const three = addVariant([variant("control", "70"), variant("b", "30")], KEYS);

  assert.deepEqual(
    three.map((v) => [v.key, v.name, v.traffic]),
    [
      ["control", "Control", "34"],
      ["b", "Variant B", "33"],
      ["c", "Variant C", "33"],
    ],
  );
  const four = addVariant(three, KEYS);
  assert.deepEqual(addVariant(four, KEYS), four);
  assert.equal(addReason(3, 4), null);
  assert.equal(addReason(4, 4), "A test can have up to 4 variants, control included.");
});

test("removing a variant gives its traffic to the control and re-letters the ones after it, keeping names that aren't defaults", () => {
  const before = [variant("control", "40"), variant("b", "20", "Lighter synonyms"), variant("c", "20"), variant("d", "20", "No typos")];

  const after = removeVariant(before, 1, KEYS, 2);

  assert.deepEqual(
    after.map((v) => [v.key, v.name, v.traffic]),
    [
      ["control", "Control", "60"],
      ["b", "Variant B", "20"],
      ["c", "No typos", "20"],
    ],
  );
});

test("the control and the last variant above the minimum can't be removed, with a reason", () => {
  const two = [variant("control", "50"), variant("b", "50")];

  assert.deepEqual(removeVariant(two, 1, KEYS, 2), two);
  assert.deepEqual(removeVariant([...two, variant("c", "0")], 0, KEYS, 2).length, 3);
  assert.equal(removeReason(2, 2), "A test needs the control and at least one variant.");
  assert.equal(removeReason(3, 2), null);
});

test("the split line names every variant and the total, counting a traffic that isn't a whole number as 0", () => {
  assert.equal(
    splitText([variant("control", "50"), variant("b", "25"), variant("c", "25")]),
    "Traffic split: Control 50% · B 25% · C 25% · Total 100%",
  );
  assert.equal(splitText([variant("control", "60"), variant("b", "x")]), "Traffic split: Control 60% · B x% · Total 60%");
});

test("the stored variants read and write back the same, empties left out and typed values turned into JSON", () => {
  const json =
    '[{"key":"control","name":"Control","trafficPercent":50,"changes":null},' +
    '{"key":"b","name":"Lighter","trafficPercent":50,"changes":{"settings":{"typoWeight":0.5,"typoEnabled":false,"fieldWeights":{"Title":2}},' +
    '"rankingMethod":"Acme.Ranking","rulesOff":["0a1b2c3d-0000-4000-8000-00000000000a"]}}]';

  const parsed = parseVariants(json)!;

  assert.deepEqual(parsed[1].settings, [
    { key: "typoWeight", value: "0.5" },
    { key: "typoEnabled", value: "false" },
    { key: "fieldWeights", value: '{"Title":2}' },
  ]);
  assert.equal(serializeVariants(parsed, KINDS), json);
});

test("a setting not chosen yet is not written, a value that isn't a number goes to the server as typed, and nothing changed is null", () => {
  const b: VariantDraft = { ...variant("b", "50"), settings: [{ key: "", value: "" }] };
  assert.equal(JSON.parse(serializeVariants([b], KINDS))[0].changes, null);

  const typed: VariantDraft = { ...variant("b", " 5x"), settings: [{ key: "typoWeight", value: "abc" }] };
  const written = JSON.parse(serializeVariants([typed], KINDS))[0];
  assert.equal(written.trafficPercent, " 5x");
  assert.equal(written.changes.settings.typoWeight, "abc");
});

test("a value that isn't an array of objects can't be read", () => {
  assert.equal(parseVariants("{}"), null);
  assert.equal(parseVariants("[1]"), null);
  assert.equal(parseVariants("not json"), null);
});

test("a variant that changes nothing is an A/A variant; the control never is", () => {
  assert.equal(changesNothing(variant("b", "50")), true);
  assert.equal(changesNothing(variant("control", "50")), false);
  assert.equal(changesNothing({ ...variant("b", "50"), settings: [{ key: "", value: "" }] }), true);
  assert.equal(changesNothing({ ...variant("b", "50"), rulesOn: ["x"] }), false);
});

test("errors land on their control; the rest go to the block's top or the split line", () => {
  const b: VariantDraft = { ...variant("b", "50"), settings: [{ key: "fieldWeights", value: "{}" }], rulesOff: ["x"] };
  const errors = [
    { path: "variants", message: "sum" },
    { path: "variants[1].name", message: "name" },
    { path: "variants[1].changes.settings.fieldWeights[0]", message: "weight" },
    { path: "variants[1].changes.rulesOff[0]", message: "rule" },
    { path: "variants[1].changes", message: "changes" },
    { path: "variants[1].changes.settings.synonymWeight", message: "removed row" },
    { path: "variants[3].name", message: "gone" },
  ];

  assert.deepEqual(blockErrors(errors, 1, b), ["changes", "removed row"]);
  assert.deepEqual(listErrors(errors, 2), ["sum", "gone"]);
});
