import { test } from "node:test";
import assert from "node:assert/strict";
import { followKeys, moveTo } from "./order.ts";

const start = ["a", "b", "c", "d"] as const;

for (const [from, to, expected] of [
  [3, 2, ["a", "b", "d", "c"]],
  [0, 1, ["b", "a", "c", "d"]],
  [0, 3, ["b", "c", "d", "a"]],
  [3, 0, ["d", "a", "b", "c"]],
  [1, 1, ["a", "b", "c", "d"]],
  [0, -1, ["a", "b", "c", "d"]],
  [3, 4, ["a", "b", "c", "d"]],
  [-1, 0, ["a", "b", "c", "d"]],
] as const) {
  test(`moveTo ${from} → ${to} keeps every other item in order and ignores moves outside the list`, () => {
    assert.deepEqual(moveTo(start, from, to), expected);
    assert.deepEqual(start, ["a", "b", "c", "d"]);
  });
}

// Bug: after a drop or an edit a row gets another row's id, so focus and field state jump to the wrong row.
test("followKeys keeps each row's id through moves, edits, removals and additions", () => {
  const [a, b, c] = [{ v: "a" }, { v: "b" }, { v: "c" }];
  const empty = { v: "" };
  let next = 10;
  const fresh = () => next++;

  assert.deepEqual(followKeys([a, b, c], [1, 2, 3], [c, a, b], fresh), [3, 1, 2]);
  assert.deepEqual(followKeys([a, b, c], [1, 2, 3], [a, { v: "B" }, c], fresh), [1, 2, 3]);
  assert.deepEqual(followKeys([a, b, c], [1, 2, 3], [a, c], fresh), [1, 3]);
  assert.deepEqual(followKeys([a, empty], [1, 2], [a, empty, empty], fresh), [1, 2, 10]);
});

test("ids moved with a drop stay with their rows when the rows come back as rebuilt objects", () => {
  const rows = [{ field: "a" }, { field: "b" }, { field: "c" }];
  const rebuilt = moveTo(rows, 0, 2).map((row) => ({ ...row }));
  const fresh = () => assert.fail("no row is new");
  assert.deepEqual(followKeys(moveTo(rows, 0, 2), moveTo([10, 11, 12], 0, 2), rebuilt, fresh), [11, 12, 10]);
});
