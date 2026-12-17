import { test } from "node:test";
import assert from "node:assert/strict";
import {
  allValid,
  emptyRow,
  hasDeveloperFilters,
  nextKey,
  noDeveloperFilters,
  parseBound,
  rowErrors,
  searchAfterFilterChange,
  sortLabel,
  statusText,
  tagLabel,
  toArguments,
  withoutRow,
  withoutSort,
  type FilterRow,
} from "./filters.ts";

const row = (changes: Partial<FilterRow>): FilterRow => ({ ...emptyRow(1), field: "Price", ...changes });

test("bounds parse like the server: invariant numbers, integer ranges, finite decimals, empty is open", () => {
  assert.equal(parseBound(" ", "int32"), null);
  assert.equal(parseBound("42", "int32"), 42n);
  assert.equal(parseBound("2147483648", "int32"), undefined);
  assert.equal(parseBound("9223372036854775807", "int64"), 9223372036854775807n);
  assert.equal(parseBound("1.5", "int32"), undefined);
  assert.equal(parseBound("1,5", "double"), undefined);
  assert.equal(parseBound("1.5e2", "double"), 150);
  assert.equal(parseBound("NaN", "double"), undefined);
  assert.equal(parseBound("Infinity", "single"), undefined);
  assert.equal(parseBound("1e400", "double"), undefined);
});

test("row errors name what is missing or wrong, and only for the row's condition", () => {
  assert.deepEqual(rowErrors(row({ field: " " , condition: "exists" })), { field: "Choose a field." });
  assert.deepEqual(rowErrors(row({ condition: "equals", value: "" })), { value: "Enter the exact value." });
  assert.deepEqual(rowErrors(row({ condition: "exists", value: "" })), {});
  assert.deepEqual(rowErrors(row({ condition: "between", type: "int32", from: "", to: "" })), { from: "Enter From, To or both." });
  assert.ok(rowErrors(row({ condition: "between", type: "int32", from: "ten" })).from);
  assert.deepEqual(rowErrors(row({ condition: "between", type: "double", from: "50", to: "10" })), { to: "To must not be below From." });
  assert.deepEqual(rowErrors(row({ condition: "between", type: "int64", from: "9223372036854775806", to: "9223372036854775807" })), {});
  assert.deepEqual(rowErrors(row({ condition: "between", type: "text", from: "b", to: "a" })), { to: "To must not be below From." });
  assert.deepEqual(rowErrors(row({ condition: "between", type: "text", to: "2026-01-31" })), {});
  assert.equal(allValid([row({ condition: "exists" }), row({ condition: "equals", value: "" })]), false);
});

test("arguments send only what each condition uses, trimmed, and no sort for relevance", () => {
  const args = toArguments({
    rows: [
      row({ condition: "between", type: "double", from: " 10 ", to: "50", value: "ignored" }),
      row({ field: "Audience", condition: "equals", value: "public", access: true, from: "ignored" }),
    ],
    sort: { field: " Price ", type: "double", descending: true },
  });

  assert.deepEqual(args.filters, [
    { field: "Price", condition: "between", type: "double", value: null, from: "10", to: "50", access: false },
    { field: "Audience", condition: "equals", type: null, value: "public", from: null, to: null, access: true },
  ]);
  assert.deepEqual(args.sort, { field: "Price", type: "double", descending: true });
  assert.equal(toArguments(noDeveloperFilters).sort, null);
});

test("tags read as short sentences, access rows are marked, and the sort is in words", () => {
  assert.equal(tagLabel(row({ condition: "between", from: "10", to: "50" })), "Price 10–50");
  assert.equal(tagLabel(row({ field: "Stock", condition: "between", from: "1" })), "Stock ≥ 1");
  assert.equal(tagLabel(row({ field: "Stock", condition: "between", to: "5" })), "Stock ≤ 5");
  assert.equal(tagLabel(row({ field: "Summary", condition: "exists" })), "Has Summary");
  assert.equal(tagLabel(row({ field: "Audience", value: "public", access: true })), "Access: Audience = public");
  assert.equal(sortLabel({ field: "Price", type: "double", descending: true }), "Sort: Price, high to low");
  assert.equal(sortLabel({ field: "Title", type: "text", descending: false }), "Sort: Title, A to Z");
});

test("removing, clearing and counting filters", () => {
  const filters = { rows: [row({ key: 1 }), row({ key: 4 })], sort: { field: "Price", type: "double" as const, descending: false } };

  assert.deepEqual(withoutRow(filters, 1).rows.map((r) => r.key), [4]);
  assert.equal(withoutSort(filters).sort.field, "");
  assert.equal(nextKey(filters.rows), 5);
  assert.equal(hasDeveloperFilters(noDeveloperFilters), false);
  assert.equal(hasDeveloperFilters(withoutSort({ ...filters, rows: [] })), false);
  assert.equal(hasDeveloperFilters({ ...noDeveloperFilters, sort: filters.sort }), true);
});

test("a filter change searches page 1 again, keeping the query and size", () => {
  assert.deepEqual(searchAfterFilterChange({ query: "bowl", page: 4, size: 25 }), { query: "bowl", page: 1, size: 25 });
});

test("the status line adds filter and sort counts only when they apply", () => {
  assert.equal(statusText(36, noDeveloperFilters), "36 results");
  assert.equal(statusText(1, { rows: [row({}), row({}), row({})], sort: { field: "Price", type: "double", descending: false } }), "1 result, 3 filters, sorted by Price");
});
