/**
 * Generates the server's CLDR plural table and the plural test vectors the server and the browser share.
 *
 * Usage (from the repository root):
 *   node tests/XperienceCommunity.Lucene.Suite.Tests/tools/generate-plural-rules.mjs <path to cldr-core supplemental/plurals.json>
 *
 * Take plurals.json from the cldr-json release (https://github.com/unicode-org/cldr-json) whose CLDR version equals Node's
 * process.versions.cldr, so the Intl.PluralRules cross-check compares the same data. Never commit plurals.json itself.
 *
 * Writes:
 *   src/XperienceCommunity.Lucene.Suite.Widgets/Localization/SuitePluralRules.g.cs  (integer counts only)
 *   tests/XperienceCommunity.Lucene.Suite.Tests/plural-vectors.json
 *
 * The input is untrusted: it is read as JSON only, every locale name and rule is checked against the CLDR syntax, and anything else stops the
 * script before a file is written.
 */
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

/** The CLDR categories, in the order rules are tried; other is the fallback. */
const CATEGORIES = ["zero", "one", "two", "few", "many", "other"];

/** The counts and locales of the shared vectors. */
const COUNTS = [0, 1, 2, 3, 5, 11, 21, 22, 25, 100, 101, 1000000];
const VECTOR_LOCALES = ["en", "de", "fr", "pl", "ru", "cs", "ar", "ja", "pt-PT"];

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, "..", "..", "..");
const csharpPath = resolve(root, "src/XperienceCommunity.Lucene.Suite.Widgets/Localization/SuitePluralRules.g.cs");
const vectorsPath = resolve(root, "tests/XperienceCommunity.Lucene.Suite.Tests/plural-vectors.json");

/**
 * Splits a rule's condition into tokens.
 * @param {string} text The condition, without its samples.
 * @returns {string[]} The tokens.
 * @throws {Error} On any character outside the CLDR plural rule syntax.
 */
function tokenize(text) {
  const tokens = [];
  const pattern = /\s*(\.\.|!=|=|%|,|and\b|or\b|[nivwftce]\b|\d+)/y;
  let index = 0;
  while (index < text.length) {
    if (/^\s*$/.test(text.slice(index))) {
      break;
    }

    pattern.lastIndex = index;
    const match = pattern.exec(text);
    if (!match) {
      throw new Error(`Unexpected rule text at ${index}: ${JSON.stringify(text)}`);
    }

    tokens.push(match[1]);
    index = pattern.lastIndex;
  }

  return tokens;
}

/**
 * Parses a condition into or-groups of and-groups of relations.
 * @param {string} text The condition; empty for the other category.
 * @returns {{operand: string, modulus: number | null, negated: boolean, ranges: [number, number][]}[][]} The condition, or-groups first.
 * @throws {Error} When the condition does not follow the CLDR syntax.
 */
function parse(text) {
  const tokens = tokenize(text);
  let position = 0;
  const next = () => tokens[position++];
  const peek = () => tokens[position];
  const number = () => {
    const token = next();
    if (!/^\d{1,9}$/.test(token ?? "")) {
      throw new Error(`Expected a number in ${JSON.stringify(text)}`);
    }

    return Number(token);
  };

  const relation = () => {
    const operand = next();
    if (!/^[nivwftce]$/.test(operand ?? "")) {
      throw new Error(`Expected an operand in ${JSON.stringify(text)}`);
    }

    let modulus = null;
    if (peek() === "%") {
      next();
      modulus = number();
    }

    const operator = next();
    if (operator !== "=" && operator !== "!=") {
      throw new Error(`Expected = or != in ${JSON.stringify(text)}`);
    }

    const ranges = [];
    do {
      const low = number();
      let high = low;
      if (peek() === "..") {
        next();
        high = number();
      }

      ranges.push([low, high]);
    } while (peek() === "," && next());

    return { operand, modulus, negated: operator === "!=", ranges };
  };

  if (tokens.length === 0) {
    return [];
  }

  const or = [];
  do {
    const and = [relation()];
    while (peek() === "and") {
      next();
      and.push(relation());
    }

    or.push(and);
  } while (peek() === "or" && next());

  if (position !== tokens.length) {
    throw new Error(`Unexpected trailing text in ${JSON.stringify(text)}`);
  }

  return or;
}

/** Whether an operand equals the count for an integer (n and i), or is 0 (v, w, f, t, c and e). */
const isCount = (operand) => operand === "n" || operand === "i";

/**
 * Evaluates a parsed condition for a non-negative integer count, as CLDR defines the operands for integers.
 * @param {ReturnType<typeof parse>} condition The condition.
 * @param {number} count The count.
 * @returns {boolean} Whether the condition holds.
 */
function holds(condition, count) {
  return condition.some((and) =>
    and.every(({ operand, modulus, negated, ranges }) => {
      const base = isCount(operand) ? count : 0;
      const value = modulus === null ? base : base % modulus;
      const inRange = ranges.some(([low, high]) => value >= low && value <= high);
      return inRange !== negated;
    }),
  );
}

/**
 * The C# expression of a condition over the long count <c>n</c>, with the operands that are 0 for integers folded away.
 * @param {ReturnType<typeof parse>} condition The condition.
 * @returns {string} The expression, "true" or "false".
 */
function csharp(condition) {
  const ors = [];
  for (const and of condition) {
    const parts = [];
    let alwaysFalse = false;
    for (const relation of and) {
      if (!isCount(relation.operand)) {
        // A constant relation: true drops out of the and-group, false removes the group.
        if (!holds([[relation]], 0)) {
          alwaysFalse = true;
        }

        continue;
      }

      const value = relation.modulus === null ? "n" : `n % ${relation.modulus}`;
      const tests = relation.ranges.map(([low, high]) => (low === high ? `${value} == ${low}` : `(${value} >= ${low} && ${value} <= ${high})`));
      const any = tests.length === 1 ? tests[0] : `(${tests.join(" || ")})`;
      parts.push(relation.negated ? `!${any.startsWith("(") ? any : `(${any})`}` : any);
    }

    if (alwaysFalse) {
      continue;
    }

    if (parts.length === 0) {
      return "true";
    }

    ors.push(parts.length === 1 ? parts[0] : parts.join(" && "));
  }

  if (ors.length === 0) {
    return "false";
  }

  return ors.length === 1 ? ors[0] : ors.map((part) => (part.includes("&&") ? `(${part})` : part)).join(" || ");
}

const [inputPath] = process.argv.slice(2);
if (!inputPath) {
  console.error("Usage: node generate-plural-rules.mjs <path to cldr-core supplemental/plurals.json>");
  process.exit(2);
}

const data = JSON.parse(readFileSync(inputPath, "utf8"));
const version = data?.supplemental?.version?._cldrVersion;
if (typeof version !== "string" || !/^\d+(\.\d+)*$/.test(version)) {
  throw new Error("plurals.json has no CLDR version.");
}

const cardinal = data.supplemental["plurals-type-cardinal"];
if (!cardinal || typeof cardinal !== "object") {
  throw new Error("plurals.json has no cardinal plural rules.");
}

/** @type {Map<string, {locale: string, rules: {category: string, condition: ReturnType<typeof parse>}[]}>} */
const locales = new Map();
for (const [name, rules] of Object.entries(cardinal)) {
  if (name === "root") {
    continue;
  }

  if (!/^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$/.test(name)) {
    throw new Error(`Unexpected locale name ${JSON.stringify(name)}`);
  }

  const parsed = [];
  for (const [key, text] of Object.entries(rules)) {
    const category = /^pluralRule-count-(zero|one|two|few|many|other)$/.exec(key)?.[1];
    if (!category || typeof text !== "string") {
      throw new Error(`Unexpected rule ${JSON.stringify(key)} for ${name}`);
    }

    // The samples after @ are documentation, not part of the rule.
    parsed.push({ category, condition: parse(text.split("@")[0]) });
  }

  parsed.sort((a, b) => CATEGORIES.indexOf(a.category) - CATEGORIES.indexOf(b.category));
  locales.set(name, { locale: name, rules: parsed });
}

/**
 * The category of a count in a locale, from the parsed rules.
 * @param {string} name The CLDR locale name.
 * @param {number} count The count.
 * @returns {string} The category.
 */
function categoryOf(name, count) {
  const entry = locales.get(name);
  if (!entry) {
    throw new Error(`CLDR has no rules for ${name}`);
  }

  return entry.rules.find(({ category, condition }) => category !== "other" && holds(condition, count))?.category ?? "other";
}

// Locales with the same integer rules share one generated rule.
const pascal = (category) => category[0].toUpperCase() + category.slice(1);
const ruleIndex = new Map();
const ruleBodies = [];
const ruleCategories = [];
const localeRules = [];
for (const [name, { rules }] of [...locales].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) {
  const branches = rules
    .filter(({ category }) => category !== "other")
    .map(({ category, condition }) => ({ category, expression: csharp(condition) }))
    .filter(({ expression }) => expression !== "false");
  let body = "SuitePluralCategory.Other";
  for (const { category, expression } of [...branches].reverse()) {
    body = expression === "true" ? `SuitePluralCategory.${pascal(category)}` : `${expression} ? SuitePluralCategory.${pascal(category)} : ${body}`;
  }

  if (!ruleIndex.has(body)) {
    ruleIndex.set(body, ruleBodies.length);
    ruleBodies.push(body);
    ruleCategories.push([...branches.map(({ category }) => category), "other"]);
  }

  localeRules.push([name, ruleIndex.get(body)]);
}

const lines = [
  "// <auto-generated>",
  `// Generated by tests/XperienceCommunity.Lucene.Suite.Tests/tools/generate-plural-rules.mjs from Unicode CLDR ${version}`,
  "// (cldr-json, cldr-core/supplemental/plurals.json). Do not edit; run the script again instead.",
  "//",
  "// Plural rules data: Unicode CLDR, copyright Unicode, Inc., distributed under the Unicode License v3",
  "// (https://www.unicode.org/license.txt). See THIRD-PARTY-NOTICES.md at the repository root.",
  "// </auto-generated>",
  "",
  "using System.Collections.Frozen;",
  "",
  "namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;",
  "",
  "/// <summary>The CLDR cardinal plural rules of every CLDR locale, for non-negative integer counts.</summary>",
  "internal static partial class SuitePluralRules",
  "{",
  "    /// <summary>The CLDR version the rules come from.</summary>",
  `    internal const string CldrVersion = "${version}";`,
  "",
  "    /// <summary>Each CLDR locale's rule, by locale name, ignoring case.</summary>",
  "    private static readonly FrozenDictionary<string, int> LocaleRules = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)",
  "    {",
  ...localeRules.map(([name, index]) => `        ["${name}"] = ${index},`),
  "    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);",
  "",
  "    /// <summary>The categories each rule can return for integers, Other last.</summary>",
  "    private static readonly SuitePluralCategory[][] RuleCategories =",
  "    [",
  ...ruleCategories.map((categories) => `        [${categories.map((category) => `SuitePluralCategory.${pascal(category)}`).join(", ")}],`),
  "    ];",
  "",
  "    /// <summary>The category of the count <paramref name=\"n\"/> under rule <paramref name=\"rule\"/>.</summary>",
  "    /// <param name=\"rule\">The rule, from <see cref=\"LocaleRules\"/>.</param>",
  "    /// <param name=\"n\">The count; non-negative.</param>",
  "    /// <returns>The category.</returns>",
  "    private static SuitePluralCategory Evaluate(int rule, long n) => rule switch",
  "    {",
  ...ruleBodies.map((body, index) => `        ${index} => ${body},`),
  "        _ => SuitePluralCategory.Other,",
  "    };",
  "}",
  "",
];

const vectors = {
  cldrVersion: version,
  source: "Unicode CLDR cardinal plural rules (cldr-json cldr-core/supplemental/plurals.json), integer counts",
  counts: COUNTS,
  locales: Object.fromEntries(VECTOR_LOCALES.map((name) => [name, COUNTS.map((count) => categoryOf(name, count))])),
};

writeFileSync(csharpPath, lines.join("\n"), "utf8");
writeFileSync(vectorsPath, `${JSON.stringify(vectors, null, 2)}\n`, "utf8");
console.log(`CLDR ${version}: ${locales.size} locales, ${ruleBodies.length} distinct integer rules.`);
