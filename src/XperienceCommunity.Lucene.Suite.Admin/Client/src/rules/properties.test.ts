import { test } from "node:test";
import assert from "node:assert/strict";
import { controlOf, errorOf, numberOf, postedValues, type PropertyItem } from "./properties.ts";

const item = (componentName: string, name?: string, value?: unknown, extra: Partial<PropertyItem> = {}): PropertyItem => ({ componentName, name, value, ...extra });

test("controlOf maps the five Kentico editing components and leaves any other one unrendered", () => {
  const names = ["TextInput", "NumberInput", "Checkbox", "DropDownSelector", "RadioGroup", "TextArea", "DateTimeInput"];
  assert.deepEqual(
    names.map((name) => controlOf(item(`@kentico/xperience-admin-base/${name}`))),
    ["text", "number", "checkbox", "select", "radio", undefined, undefined],
  );
  assert.equal(controlOf(item("@acme/admin/TextInput")), undefined);
});

test("postedValues takes the edits and keeps the stored value of a field the editor cannot render", () => {
  const items = [
    item("@kentico/xperience-admin-base/TextInput", "Phrase", "tea"),
    item("@kentico/xperience-admin-base/TextArea", "Notes", "kept"),
    item("@kentico/xperience-admin-base/Checkbox", "WholeWords", true),
    item("@kentico/xperience-admin-base/FormCategory"),
  ];

  assert.deepEqual(postedValues(items, { Phrase: "coffee", WholeWords: false }), { Phrase: "coffee", Notes: "kept", WholeWords: false });
});

test("errorOf shows a loaded field's failing rule until the server validates, then only the server's answer", () => {
  const loaded = item("@kentico/xperience-admin-base/NumberInput", "MinimumResults", 0, {
    validationRules: [{ isValid: true }, { isValid: false, errorMessage: "The value must be 1 or greater." }],
  });

  assert.equal(errorOf(loaded, undefined), "The value must be 1 or greater.");
  assert.equal(errorOf(loaded, {}), undefined);
  assert.equal(errorOf(loaded, { MinimumResults: "Too small." }), "Too small.");
});

test("numberOf posts no value for an empty or unreadable number, not zero", () => {
  assert.deepEqual(["", " ", "x", "3", "-2"].map(numberOf), [null, null, null, 3, -2]);
});
