import { test } from "node:test";
import assert from "node:assert/strict";
import { toCsv } from "./csv.ts";

test("a caption with a comma, quote or line break stays one cell, and an empty value stays apart from 0", () => {
  assert.equal(toCsv([["Day", 'Rate, "daily"', "Two\nlines"], ["2030-03-01", 0.129, null], ["2030-03-02", 0, null]]), 'Day,"Rate, ""daily""","Two\nlines"\r\n2030-03-01,0.129,\r\n2030-03-02,0,');
});
