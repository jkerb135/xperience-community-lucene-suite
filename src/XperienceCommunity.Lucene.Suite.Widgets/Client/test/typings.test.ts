import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import test from "node:test";
import { fileURLToPath } from "node:url";

// The TypeScript this client installs; the check never installs a compiler of its own.
const tsc = fileURLToPath(new URL("../node_modules/typescript/lib/tsc.js", import.meta.url));
const site = fileURLToPath(new URL("./typings", import.meta.url));
const missing = `TypeScript not found at ${tsc}; run "npm ci --ignore-scripts --omit=optional" in src/XperienceCommunity.Lucene.Suite.Widgets/Client to check the shipped typings.`;

test("the translations types accept the documented examples and reject a misspelled key, a plural object on a label and an unknown value",
  { skip: existsSync(tsc) ? false : missing },
  () => {
    const result = spawnSync(process.execPath, [tsc, "-p", site], { encoding: "utf8" });

    assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  });
