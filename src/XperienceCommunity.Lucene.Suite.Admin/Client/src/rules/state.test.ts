import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import {
  debounce,
  isShown,
  limitText,
  partitionErrors,
  removeAt,
  replaceAt,
  fieldValue,
  nextFreePositions,
  pickerRow,
  submitsPageForm,
  toggleItem,
  TYPED,
  contextChoice,
  contextFromSelect,
  contextOptions,
  contextSelectValue,
  dimensionOptions,
  facetChoice,
  facetFromSelect,
  facetSelectValue,
  facetValueOptions,
  statusArguments,
} from "./state.ts";

test("server errors land on their controls, through an alias when given; the rest are listed", () => {
  const { byPath, unmatched } = partitionErrors(
    [
      { path: "filters[0].field", message: "Required." },
      { path: "filters[1]", message: "Already filtered." },
      { path: "filters", message: "At most 10 filters." },
    ],
    ["filters[0].field", "filters[1].value"],
    (path) => (/^filters\[\d+\]$/.test(path) ? `${path}.value` : path),
  );

  assert.equal(byPath.get("filters[0].field"), "Required.");
  assert.equal(byPath.get("filters[1].value"), "Already filtered.");
  assert.deepEqual(unmatched.map((e) => e.path), ["filters"]);
});

test("list helpers", () => {
  assert.deepEqual(replaceAt(["a", "b"], 1, "c"), ["a", "c"]);
  assert.deepEqual(removeAt(["a", "b", "c"], 1), ["a", "c"]);
});

test("debounce runs only the last call", async () => {
  const calls: number[] = [];
  const run = debounce((n: number) => calls.push(n), 10);

  run(1);
  run(2);
  await new Promise((resolve) => setTimeout(resolve, 30));

  assert.deepEqual(calls, [2]);
});

test("next free positions fill gaps first", () => {
  assert.deepEqual(nextFreePositions([1, 3], 2), [2, 4]);
  assert.deepEqual(nextFreePositions([], 3), [1, 2, 3]);
  assert.deepEqual(nextFreePositions([2], 0), []);
});

test("picker rows: added items are checked and disabled, the other list's items are disabled", () => {
  const added = new Set(["a"]);
  const excluded = new Set(["b"]);
  const selected = toggleItem(new Set(), "C", true);
  assert.deepEqual(pickerRow("A", selected, added, excluded, "Pinned"), { checked: true, disabled: true, note: "Already added" });
  assert.deepEqual(pickerRow("b", selected, added, excluded, "Pinned"), { checked: false, disabled: true, note: "Pinned" });
  assert.deepEqual(pickerRow("c", selected, added, excluded, "Pinned"), { checked: true, disabled: false, note: undefined });
  assert.equal(toggleItem(selected, "c", false).size, 0);
});

test("fieldValue reads another field regardless of key casing", () => {
  assert.equal(fieldValue({ terms: "[]" }, "TERMS"), "[]");
  assert.equal(fieldValue({ Terms: 1 }, "TERMS"), undefined);
  assert.equal(fieldValue(undefined, "TERMS"), undefined);
});

test("errors stay hidden until the control or its group was left, or a save failed", () => {
  const none = new Set<string>();
  assert.equal(isShown("conditions[0].pattern", none, false), false);
  assert.equal(isShown("conditions[0].pattern", new Set(["conditions[0].pattern"]), false), true);
  assert.equal(isShown("conditions[0].facets", new Set(["conditions[0]"]), false), true);
  assert.equal(isShown("conditions[1].facets", new Set(["conditions[0]"]), false), false);
  assert.equal(isShown("conditions[10].pattern", new Set(["conditions[1]"]), false), false);
  assert.equal(isShown("anything", new Set([""]), false), true);
  assert.equal(isShown("anything", none, true), true);
});

const groups = [
  { name: "VIPs", displayName: "VIP customers" },
  { name: "Gold", displayName: "Gold members" },
];
const facets = [{ dimension: "ContentType", values: [{ label: "Article", count: 12 }, { label: "Cafe", count: 3 }] }];

test("stored contexts show as their group or as a custom context, and map back to the identical string", () => {
  assert.equal(contextChoice("VIPs", groups, false), "group");
  assert.equal(contextChoice("mobile", groups, false), "custom");
  assert.equal(contextChoice("", groups, false), "none");
  assert.equal(contextChoice("", groups, true), "custom");
  assert.equal(contextChoice("vips", groups, false), "custom", "code names match exactly, as at runtime");

  for (const stored of ["VIPs", "mobile", "Gold"]) {
    const shown = contextSelectValue(stored, groups, false);
    assert.deepEqual(contextFromSelect(shown, stored, groups).value, stored, stored);
  }
  // Before the groups arrive every stored value is custom, and still maps back unchanged.
  assert.equal(contextFromSelect(contextSelectValue("VIPs", [], false), "VIPs", []).value, "VIPs");
});

test("choosing a context: a group stores its code name, Custom context keeps a typed value and starts empty from a group", () => {
  assert.deepEqual(contextFromSelect("Gold", "VIPs", groups), { value: "Gold", typed: false });
  assert.deepEqual(contextFromSelect(TYPED, "VIPs", groups), { value: "", typed: true });
  assert.deepEqual(contextFromSelect(TYPED, "mobile", groups), { value: "mobile", typed: true });
  assert.deepEqual(
    contextOptions(groups).map((o) => [o.value, o.primary, o.secondary]),
    [
      ["VIPs", "VIP customers", "Contact group"],
      ["Gold", "Gold members", "Contact group"],
      [TYPED, "Custom context…", undefined],
    ],
  );
});

test("stored facet values show as listed or stale, and map back to the identical string", () => {
  assert.equal(facetChoice("ContentType", "Article", facets, false), "listed");
  assert.equal(facetChoice("ContentType", "Podcast", facets, false), "stale");
  assert.equal(facetChoice("Gone", "Article", facets, false), "stale");
  assert.equal(facetChoice("ContentType", "", facets, false), "none");
  assert.equal(facetChoice("ContentType", "Article", facets, true), "other");

  for (const [dimension, value] of [["ContentType", "Article"], ["ContentType", "Podcast"], ["Gone", "x"]]) {
    const shown = facetSelectValue(dimension, value, facets, false);
    assert.equal(facetFromSelect(shown, dimension, value, facets).value, value, `${dimension}=${value}`);
  }
});

test("facet options: values with counts, a stale value labelled, Other value last; nothing is stale while loading", () => {
  assert.deepEqual(
    facetValueOptions("ContentType", "Podcast", facets, false, "en-US").map((o) => [o.value, o.secondary]),
    [
      ["Article", "12"],
      ["Cafe", "3"],
      ["Podcast", "not in the index"],
      [TYPED, undefined],
    ],
  );
  assert.deepEqual(facetValueOptions("ContentType", "Article", facets, false, "en-US").map((o) => o.value), ["Article", "Cafe", TYPED]);
  assert.deepEqual(facetValueOptions("ContentType", "Podcast", undefined, false, "en-US").map((o) => [o.value, o.secondary]), [["Podcast", undefined], [TYPED, undefined]]);
  assert.deepEqual(dimensionOptions("Gone", facets).map((o) => [o.value, o.secondary]), [["ContentType", undefined], ["Gone", "not in the index"]]);
  assert.deepEqual(dimensionOptions("Gone", undefined).map((o) => [o.value, o.secondary]), [["Gone", undefined]]);
  assert.deepEqual(facetFromSelect(TYPED, "ContentType", "Article", facets), { value: "", typed: true });
  assert.deepEqual(facetFromSelect(TYPED, "ContentType", "Podcast", facets), { value: "Podcast", typed: true });
});

test("the option sentinel can never be a stored context or facet value (the server rejects whitespace-only)", () => {
  assert.equal(TYPED.trim(), "");
});

test("status arguments carry picked dates as UTC instants and server strings untouched, whatever the time zone", () => {
  // Run under TZ=America/New_York too: neither value may shift by the browser's offset.
  const picked = new Date(Date.UTC(2026, 9, 13, 0, 0));
  assert.deepEqual(statusArguments({ enabled: true, validFrom: picked, ValidUntil: "2026-10-20T00:00:00" }), {
    enabled: true,
    validFromUtc: "2026-10-13T00:00:00.000Z",
    validUntilUtc: "2026-10-20T00:00:00",
  });
  assert.deepEqual(statusArguments({ Enabled: false, ValidFrom: "", ValidUntil: null }), { enabled: false, validFromUtc: null, validUntilUtc: null });
  assert.deepEqual(statusArguments(undefined), { enabled: false, validFromUtc: null, validUntilUtc: null });
  assert.equal(statusArguments({ validFrom: new Date(NaN) }).validFromUtc, null);
});

test("under the customer data platform no groups load, and stored contact-group contexts are kept as custom contexts", () => {
  for (const stored of ["VIPs", "Gold"]) {
    assert.equal(contextChoice(stored, [], false), "custom");
    assert.equal(contextFromSelect(TYPED, stored, []).value, stored);
  }
});

// Bug: Enter in a form component's input (a search label, the Preview or item picker search box) submits the edit form and saves it.
test("Enter in any text-like input counts as a page form submission; buttons, other keys and other elements don't", () => {
  for (const type of ["text", "", "search", "number", "checkbox", undefined]) {
    assert.equal(submitsPageForm("Enter", { tagName: "INPUT", type }), true, `type ${type}`);
  }
  assert.equal(submitsPageForm("Enter", { tagName: "INPUT", type: "submit" }), false);
  assert.equal(submitsPageForm("Enter", { tagName: "BUTTON", type: "button" }), false);
  assert.equal(submitsPageForm("Enter", { tagName: "TEXTAREA" }), false);
  assert.equal(submitsPageForm("a", { tagName: "INPUT", type: "text" }), false);
});

test("limitText explains the disabled Add button only at the limit", () => {
  assert.equal(limitText(24, 25, "conditions", "en-US"), null);
  assert.equal(limitText(25, 25, "conditions", "en-US"), "A rule can have up to 25 conditions.");
});
