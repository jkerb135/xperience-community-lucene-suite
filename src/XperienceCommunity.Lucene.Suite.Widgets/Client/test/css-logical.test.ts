import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import test from "node:test";

const folder = new URL("../../wwwroot/", import.meta.url);

/** Shorthands whose four-value form sets top, right, bottom and left. */
const BOX = new Set(["margin", "padding", "inset", "border-width", "border-style", "border-color"]);

/**
 * The declarations of a stylesheet that fix a physical side: a left or right property or value, or a four-value box shorthand whose right
 * and left values differ.
 * @param css The stylesheet. @returns The offending declarations.
 */
function physical(css: string): string[] {
  const found = [];
  for (const [, property, value] of css.replace(/\/\*[\s\S]*?\*\//g, "").matchAll(/([\w-]+)\s*:\s*([^;{}]+)/g)) {
    // A function such as var(--gap, 0.75em) is one value.
    const values = value.trim().replace(/\([^()]*\)/g, "()").split(/\s+/);
    if (/(^|-)(left|right)(-|$)/.test(property) || /\b(left|right)\b/.test(value)
      || (BOX.has(property) && values.length === 4 && values[1] !== values[3])) found.push(`${property}: ${value.trim()}`);
  }
  return found;
}

test("the shipped stylesheets use logical properties only, so they mirror in right-to-left pages", () => {
  const sheets = readdirSync(folder).filter((name) => name.endsWith(".css"));

  assert.ok(sheets.length > 0);
  for (const name of sheets) assert.deepEqual(physical(readFileSync(new URL(name, folder), "utf8")), [], name);
});

test("the check finds physical sides", () => {
  assert.deepEqual(physical(".a { left: 0; margin-right: 1em; text-align: left; float: right; padding: 0 1em 0 0; margin: 0 1em; margin: 0 var(--x, 1em) 0 var(--x, 1em); }"),
    ["left: 0", "margin-right: 1em", "text-align: left", "float: right", "padding: 0 1em 0 0"]);
});
