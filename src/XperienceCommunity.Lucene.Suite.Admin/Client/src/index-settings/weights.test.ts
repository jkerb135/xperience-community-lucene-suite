import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { addRow, isSendable, isValidList, moveRow, parseWeights, removeRow, replaceRow, rowErrors, serializeWeights, type WeightRow } from "./weights.ts";

const LIMITS = { maxFields: 50, maxFieldNameLength: 200, maxWeight: 100 };
const rows = (...pairs: Array<[string, string]>): WeightRow[] => pairs.map(([field, weight]) => ({ field, weight }));

test("the stored object reads into rows in order and writes back the same", () => {
  const json = '{"Title":2,"Summary":1.5,"Ünïcode":0.25}';

  assert.deepEqual(parseWeights(json), rows(["Title", "2"], ["Summary", "1.5"], ["Ünïcode", "0.25"]));
  assert.equal(serializeWeights(parseWeights(json)!), json);
});

test("blank means the site defaults, and unreadable values are reported, not dropped silently", () => {
  assert.deepEqual(parseWeights(""), []);
  assert.deepEqual(parseWeights(undefined), []);
  assert.equal(serializeWeights([]), "");
  assert.equal(parseWeights('["Title"]'), null);
  assert.equal(parseWeights("{not json"), null);
  assert.equal(parseWeights("null"), null);
});

test("names are JSON-escaped and a weight that is not a number is written as null for the server to refuse", () => {
  assert.equal(serializeWeights(rows(['a"b', "2"], ["c", ""], ["d", "x"])), '{"a\\"b":2,"c":null,"d":null}');
});

test("row operations return new arrays and leave the input alone", () => {
  const start = rows(["A", "1"], ["B", "2"], ["C", "3"]);

  assert.deepEqual(addRow(start, 50), [...start, { field: "", weight: "1" }]);
  assert.deepEqual(addRow(start, 3), start);
  assert.deepEqual(removeRow(start, 1), rows(["A", "1"], ["C", "3"]));
  assert.deepEqual(moveRow(start, 2, -1), rows(["A", "1"], ["C", "3"], ["B", "2"]));
  assert.deepEqual(moveRow(start, 0, 1), rows(["B", "2"], ["A", "1"], ["C", "3"]));
  assert.deepEqual(moveRow(start, 0, -1), start);
  assert.deepEqual(moveRow(start, 2, 1), start);
  assert.deepEqual(replaceRow(start, 0, { field: "Z", weight: "9" }), rows(["Z", "9"], ["B", "2"], ["C", "3"]));
  assert.deepEqual(start, rows(["A", "1"], ["B", "2"], ["C", "3"]));
});

test("weights must be greater than 0 and at most 100", () => {
  const errors = rowErrors(rows(["A", "0"], ["B", "101"], ["C", "-1"], ["D", ""], ["E", "1e-50"], ["F", "100"], ["G", "0.001"]), LIMITS);

  assert.deepEqual(
    errors.map((error) => error.weight !== undefined),
    [true, true, true, true, true, false, false],
  );
});

test("a field is required, at most 200 characters, and not repeated ignoring case", () => {
  const errors = rowErrors(rows(["", "1"], ["x".repeat(201), "1"], ["Title", "1"], ["title", "2"]), LIMITS);

  assert.equal(errors[0].field, "Choose a field.");
  assert.equal(errors[1].field, "At most 200 characters.");
  assert.equal(errors[2].field, undefined);
  assert.equal(errors[3].field, "title is already in the list.");
});

test("a field the index does not have is flagged when the index lists its fields", () => {
  assert.equal(rowErrors(rows(["Body", "1"]), LIMITS, ["Title"])[0].field, "Body is not a field of this index.");
  assert.equal(rowErrors(rows(["Body", "1"]), LIMITS, [])[0].field, undefined);
});

test("at most 50 rows; only a non-empty valid list can be tried in the query tester", () => {
  const fifty = Array.from({ length: 50 }, (_, i) => ({ field: `F${i}`, weight: "1" }));

  assert.equal(isValidList(fifty, LIMITS), true);
  assert.equal(isValidList([...fifty, { field: "F50", weight: "1" }], LIMITS), false);
  assert.equal(isSendable(rows(["Title", "2"]), LIMITS), true);
  assert.equal(isSendable([], LIMITS), false);
  assert.equal(isValidList([], LIMITS), true);
  assert.equal(isSendable(rows(["Title", "0"]), LIMITS), false);
  assert.equal(isSendable(rows(["Title", "2"], ["TITLE", "1"]), LIMITS), false);
});
