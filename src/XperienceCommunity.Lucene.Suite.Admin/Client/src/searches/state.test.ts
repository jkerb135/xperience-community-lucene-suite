import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  defaultKind,
  draftArguments,
  fieldOptions,
  filterLimit,
  focusAfterMove,
  fromIsoDate,
  kindsOf,
  limitReason,
  listMessages,
  moveRow,
  parseFilters,
  parseShowOnly,
  parseSorts,
  pickerLabel,
  pickerValues,
  rangeValue,
  resultCount,
  rowMessages,
  rowName,
  serializeFilters,
  serializeShowOnly,
  serializeSorts,
  setPreviewValue,
  toIsoDate,
  toggleValue,
  typedValue,
  type FieldOption,
  type FilterRow,
} from "./state.ts";

const year: FieldOption = { name: "Year", displayName: "Year", kinds: ["values", "range", "sort"], isDate: false };
const topic: FieldOption = { name: "Topic", displayName: "Topic", kinds: ["values"], isDate: false };

// Bug: reordering scrambles the filters or drops one.
test("moveRow swaps only the moved row with its neighbor and ignores moves past either end", () => {
  assert.deepEqual(moveRow(["a", "b", "c"], 2, -1), ["a", "c", "b"]);
  assert.deepEqual(moveRow(["a", "b", "c"], 0, 1), ["b", "a", "c"]);
  assert.deepEqual(moveRow(["a", "b", "c"], 0, -1), ["a", "b", "c"]);
  assert.deepEqual(moveRow(["a", "b", "c"], 2, 1), ["a", "b", "c"]);
});

// Bug: after a move focus lands on a disabled button (lost to the page) or on another row.
test("focusAfterMove follows the moved row and switches buttons when it reaches an end", () => {
  assert.deepEqual(focusAfterMove(2, -1, 4), { index: 1, button: "up" });
  assert.deepEqual(focusAfterMove(1, -1, 4), { index: 0, button: "down" });
  assert.deepEqual(focusAfterMove(1, 1, 4), { index: 2, button: "down" });
  assert.deepEqual(focusAfterMove(2, 1, 4), { index: 3, button: "up" });
});

// Bug: a 9th filter can be added, or Add is disabled without a reason.
test("limitReason is null below the limit and gives the reason at it", () => {
  assert.equal(limitReason(7, 8, filterLimit), null);
  assert.equal(limitReason(8, 8, filterLimit), "A search can have up to 8 filters.");
});

// Bug: the server refuses the rows (it disallows unknown members), or a new row carries an invented key.
test("serializeFilters writes only stored members: the loaded key, the chosen kind, a typed label and typed bounds", () => {
  const rows: FilterRow[] = [
    { key: "year", field: "Year", kind: "range", label: "", min: "2020", max: "abc" },
    { field: "Topic", kind: "", label: "Subject", min: "", max: "" },
  ];
  assert.deepEqual(JSON.parse(serializeFilters(rows)), [
    { key: "year", field: "Year", kind: "range", min: 2020, max: "abc" },
    { field: "Topic", label: "Subject" },
  ]);
});

// Bug: opening and saving a search silently drops a key, a bound, a label or a show-only value.
test("rows written by the server read back and serialize to the same JSON", () => {
  const filters = [
    { key: "year", field: "Year", kind: "range", label: "Published", min: 2000, max: 2026.5 },
    { key: "topic", field: "Topic", kind: "values" },
    { key: "featured", field: "Featured", kind: "yesNo" },
  ];
  const sorts = [
    { key: "newest", field: "Date", direction: "descending", label: "Newest" },
    { key: "title", field: "Title", direction: "ascending" },
  ];
  const showOnly = [{ field: "ContentTypeName", values: ["Article", "News"] }];
  assert.deepEqual(JSON.parse(serializeFilters(parseFilters(JSON.stringify(filters)))), filters);
  assert.deepEqual(JSON.parse(serializeSorts(parseSorts(JSON.stringify(sorts)))), sorts);
  assert.deepEqual(JSON.parse(serializeShowOnly(parseShowOnly(JSON.stringify(showOnly)))), showOnly);
});

// Bug: a malformed stored value crashes the editor instead of opening empty.
test("malformed JSON reads as no rows", () => {
  assert.deepEqual(parseFilters("{"), []);
  assert.deepEqual(parseSorts('{"a":1}'), []);
  assert.deepEqual(parseShowOnly(undefined), []);
});

// Bug: the command binding fails on a non-integer page size, so validation and Preview silently stop.
test("draftArguments reads the form's values ignoring case, sends a whole page size or null, and lets the editing component override its member", () => {
  const values = { name: "Journal", pageSize: "12", track: false, titleField: "Title", urlField: "Url", summaryField: "", showOnly: "[]", filters: "[1]", sorts: "[]" };
  assert.deepEqual(draftArguments(values, { filters: "[]" }), {
    name: "Journal",
    pageSize: 12,
    track: false,
    titleField: "Title",
    urlField: "Url",
    summaryField: "",
    showOnly: "[]",
    filters: "[]",
    sorts: "[]",
  });
  assert.equal(draftArguments({ PageSize: 10.5 }).pageSize, null);
  assert.equal(draftArguments({ PageSize: "" }).pageSize, null);
  assert.equal(draftArguments({ PageSize: 25 }).pageSize, 25);
  assert.equal(draftArguments({}).track, true);
});

// Bug: the sort kind is offered as a visitor filter, or a single-kind field leaves the kind empty.
test("a field's filter kinds exclude sort, and the kind is preselected only when the field supports one", () => {
  assert.deepEqual(
    kindsOf(year).map((k) => k.value),
    ["values", "range"],
  );
  assert.equal(defaultKind(topic), "values");
  assert.equal(defaultKind(year), "");
  assert.equal(defaultKind(undefined), "");
});

// Bug: a stored field the definition no longer has vanishes from the drop-down, so the row looks unset.
test("fieldOptions keeps a stored field the definition no longer has, marked", () => {
  const options = fieldOptions([year], "Gone");
  assert.deepEqual(
    options.map((o) => o.value),
    ["Year", "Gone"],
  );
  assert.notEqual(options[1].secondary, undefined);
  assert.equal(fieldOptions([year], "Year").length, 1);
});

// Bug: a row-level or hidden-key problem is shown nowhere, so Save fails without a visible reason.
test("row problems without a control show under their row; problems outside every row show for the list", () => {
  const errors = [
    { path: "filters[1].key", message: "Key clash." },
    { path: "filters[1]", message: "Row problem." },
    { path: "filters[0]", message: "Other row." },
    { path: "filters", message: "List problem." },
  ];
  assert.equal(rowMessages(errors, "filters[1]"), "Key clash. Row problem.");
  assert.equal(listMessages(errors), "List problem.");
});

// Bug: a 21st show-only value is accepted, or a value is chosen twice.
test("the value picker caps the chosen values", () => {
  assert.deepEqual(toggleValue(["a", "b"], "c", true, 2), ["a", "b"]);
  assert.deepEqual(toggleValue(["a", "b"], "a", false, 2), ["b"]);
  assert.deepEqual(toggleValue(["a"], "a", true, 2), ["a"]);
});

// Bug: a chosen value that exists but is not among the capped listed ones is marked as having no documents, or can't be unticked.
test("chosen values are marked by the server's answer, not by absence from the list", () => {
  const labels = pickerValues({ values: [{ value: "News", count: 1234 }], missing: ["Workshop"] }, ["Rare", "Workshop", "News"]).map((value) => pickerLabel(value, "en-US"));
  assert.deepEqual(labels, ["Rare", "Workshop (no documents yet)", "News (1,234)"]);
});

// Bug: the picker offers a duplicate, a value the server refuses, or warns from the answer to other text.
test("typed text is offered only once its answer is loaded and it is neither listed nor chosen", () => {
  const result = { search: "Workshop", values: [{ value: "Workshops", count: 2 }], missing: ["Workshop"], error: null };
  assert.deepEqual(typedValue(" Workshop ", result, [], 8), { value: "Workshop", missing: true });
  assert.deepEqual(typedValue("Workshop", { ...result, missing: [] }, [], 8), { value: "Workshop", missing: false });
  assert.deepEqual(typedValue("workshops", { ...result, search: "workshops", missing: ["workshops"] }, [], 9), { value: "workshops", missing: true });
  assert.equal(typedValue("Workshops", { ...result, search: "Workshops", missing: [] }, [], 9), null);
  assert.equal(typedValue("Workshop", result, ["Workshop"], 8), null);
  assert.equal(typedValue("Workshop", result, [], 7), null);
  assert.equal(typedValue("Workshop x", result, [], 20), null);
  assert.equal(typedValue(" ", { ...result, search: "" }, [], 8), null);
  assert.equal(typedValue("Workshop", { ...result, error: "Failed" }, [], 8), null);
  assert.equal(typedValue("Workshop", undefined, [], 8), null);
});

// Bug: Preview sends an empty filter key or a range with both sides open, which the runtime reads differently from a visitor's URL.
test("Preview values drop an empty selection and write a range as min..max with open sides", () => {
  assert.deepEqual(setPreviewValue({ topic: ["a"], year: ["1..2"] }, "topic", []), { year: ["1..2"] });
  assert.equal(rangeValue("10", ""), "10..");
  assert.equal(rangeValue(" ", ""), null);
});

// Bug: a show-only condition and a filter on the same field both have a button named "Remove Type".
test("row names stay unique across the row kinds and rows on one field", () => {
  const fields = [topic];
  const names = [rowName("condition", 0, "Topic", fields), rowName("filter", 0, "Topic", fields), rowName("filter", 1, "Topic", fields), rowName("sort", 0, "Topic", fields)];
  assert.equal(new Set(names).size, names.length);
  assert.equal(rowName("filter", 0, "Topic", fields, "Subject"), "filter 1 (Subject)");
  assert.equal(rowName("filter", 2, "", fields), "filter 3");
});

// Bug: a date limit moves by a day for a browser east or west of UTC, or a year still being typed resets the picker.
test("an ISO date and the UTC picker's date are the same day in any browser time zone", () => {
  const before = process.env.TZ;
  try {
    for (const [zone, offset] of [["America/Los_Angeles", 420], ["UTC", 0], ["Asia/Tokyo", -540]] as const) {
      process.env.TZ = zone;
      const midnight = new Date("2026-06-30T00:00:00Z");
      assert.equal(midnight.getTimezoneOffset(), offset, `${zone} applies`);
      assert.deepEqual(fromIsoDate("2026-06-30"), midnight, zone);
      assert.equal(toIsoDate(midnight), "2026-06-30", zone);
      assert.equal(toIsoDate(fromIsoDate("0002-01-01")), "0002-01-01", zone);
    }
  } finally {
    if (before === undefined) {
      delete process.env.TZ;
    } else {
      process.env.TZ = before;
    }
  }
  assert.equal(toIsoDate(null), "");
  assert.equal(fromIsoDate(""), null);
});

// Bug: Preview says "1 results".
test("the result count is singular for one result and says when only the first are shown", () => {
  assert.equal(resultCount(1, 1, "en-US"), "1 result");
  assert.equal(resultCount(3, 3, "en-US"), "3 results");
  assert.equal(resultCount(1234, 10, "en-US"), "1,234 results; the first 10 are shown.");
});
