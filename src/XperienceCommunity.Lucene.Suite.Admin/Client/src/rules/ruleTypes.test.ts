import { test } from "node:test";
import assert from "node:assert/strict";
import { findType, menuTypes, type RuleType } from "./ruleTypes.ts";

const type = (identifier: string, kind: RuleType["kind"], displayName: string, isPreset: boolean): RuleType => ({
  identifier,
  kind,
  displayName,
  description: null,
  iconName: "xp-puzzle",
  hasProperties: !isPreset,
  isPreset,
});

const types = [
  type("Acme.Cart", "condition", "Cart value", false),
  type("LuceneSuite.QueryText", "condition", "Query text", true),
  type("LuceneSuite.Pin", "action", "Pin", true),
  type("Acme.Weather", "condition", "Weather", false),
  type("LuceneSuite.Facet", "condition", "Facet value", true),
];

test("the type menu shows one kind, built-in types before developers' types, each in the server's order", () => {
  const { builtIn, developer } = menuTypes(types, "condition", "");

  assert.deepEqual(builtIn.map((t) => t.identifier), ["LuceneSuite.QueryText", "LuceneSuite.Facet"]);
  assert.deepEqual(developer.map((t) => t.identifier), ["Acme.Cart", "Acme.Weather"]);
});

test("the type menu filter keeps types whose name contains the text, ignoring case and surrounding spaces", () => {
  const { builtIn, developer } = menuTypes(types, "condition", "  VALUE ");

  assert.deepEqual([...builtIn, ...developer].map((t) => t.displayName), ["Facet value", "Cart value"]);
});

test("a stored identifier finds its type whatever its case, only among types of its kind", () => {
  assert.equal(findType(types, "condition", "acme.CART")?.displayName, "Cart value");
  assert.equal(findType(types, "condition", "LuceneSuite.Pin"), undefined);
  assert.equal(findType(types, "condition", "Acme.Gone"), undefined);
});
