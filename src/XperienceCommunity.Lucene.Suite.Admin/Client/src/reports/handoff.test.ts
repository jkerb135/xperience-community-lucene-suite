import "../test-english.ts";
import { test } from "node:test";
import assert from "node:assert/strict";
import { HANDOFF_LIFETIME_MS, MAX_CONDITION_LENGTH, clear, give, indexFromPath, isDraftPayload, loadReportState, peekLanguage, saveReportState, take, type StorageLike } from "./handoff.ts";

const memory = (): StorageLike & { readonly map: Map<string, string> } => {
  const map = new Map<string, string>();
  return { map, getItem: (k) => map.get(k) ?? null, setItem: (k, v) => void map.set(k, v), removeItem: (k) => void map.delete(k) };
};

const CREATE = "/site-search/indexes/4/rules/create";
const AT_CREATE = `/admin${CREATE}`;
const NOW = 1_000_000;

test("a handoff reaches its target page once", () => {
  const storage = memory();
  give("ruleCreate", CREATE, "pizza delivery", NOW, storage);

  assert.equal(take("ruleCreate", AT_CREATE, NOW + 1000, storage), "pizza delivery");
  assert.equal(take("ruleCreate", AT_CREATE, NOW + 1000, storage), null);
});

test("a query handed to the query tester carries its report's language there once, and a later handoff without one carries none", () => {
  const storage = memory();
  const tester = "/site-search/indexes/4/query-tester";
  give("queryTester", tester, "kaffee", NOW, storage, [], "de");

  assert.equal(peekLanguage("queryTester", "/admin/site-search/indexes/5/query-tester", NOW, storage), null);
  assert.equal(peekLanguage("queryTester", `/admin${tester}`, NOW, storage), "de");
  clear("queryTester", `/admin${tester}`, storage);
  assert.equal(peekLanguage("queryTester", `/admin${tester}`, NOW, storage), null);

  give("queryTester", tester, "kaffee", NOW, storage, [], "de");
  give("queryTester", tester, "coffee", NOW, storage);
  assert.equal(peekLanguage("queryTester", `/admin${tester}`, NOW, storage), null);
  assert.equal(take("queryTester", `/admin${tester}`, NOW, storage), "coffee");
});

test("another target, another index or an edit page never takes it, and it stays for its own target", () => {
  const storage = memory();
  give("ruleCreate", CREATE, "pizza", NOW, storage);

  assert.equal(take("synonymCreate", "/admin/site-search/indexes/4/synonyms/create", NOW, storage), null);
  assert.equal(take("ruleCreate", "/admin/site-search/indexes/5/rules/create", NOW, storage), null);
  // An existing rule's edit page, even one whose conditions are empty.
  assert.equal(take("ruleCreate", "/admin/site-search/indexes/4/rules/12", NOW, storage), null);
  assert.equal(take("ruleCreate", AT_CREATE, NOW, storage), "pizza");
});

test("an item reaches the pin or hide consumer of its create page once", () => {
  const storage = memory();
  const guid = "0A1B2C3D-0000-4000-8000-00000000000A";
  give("rulePin", CREATE, guid, NOW, storage);

  assert.equal(take("ruleHide", AT_CREATE, NOW, storage), null);
  assert.equal(take("ruleCreate", AT_CREATE, NOW, storage), null);
  assert.equal(take("rulePin", "/admin/site-search/indexes/4/rules/12", NOW, storage), null);
  assert.equal(take("rulePin", AT_CREATE, NOW, storage), guid);
  assert.equal(take("rulePin", AT_CREATE, NOW, storage), null);

  give("ruleHide", CREATE, guid, NOW, storage);
  assert.equal(take("ruleHide", AT_CREATE, NOW, storage), guid);
});

test("an item pinned with its query hands both to the create page only, each once", () => {
  const storage = memory();
  const guid = "0A1B2C3D-0000-4000-8000-00000000000A";
  give("rulePin", CREATE, guid, NOW, storage);
  give("ruleCondition", CREATE, "maple bowl", NOW, storage);

  assert.equal(take("ruleCondition", "/admin/site-search/indexes/4/rules/12", NOW, storage), null);
  assert.equal(take("ruleCondition", "/admin/site-search/indexes/5/rules/create", NOW, storage), null);
  // Either part can be read first; taking one leaves the other.
  assert.equal(take("ruleCondition", AT_CREATE, NOW, storage), "maple bowl");
  assert.equal(take("rulePin", AT_CREATE, NOW, storage), guid);
  assert.equal(take("ruleCondition", AT_CREATE, NOW, storage), null);
  assert.equal(take("rulePin", AT_CREATE, NOW, storage), null);
});

test("a blank or over-long query is dropped and the item kept", () => {
  const storage = memory();
  const guid = "0A1B2C3D-0000-4000-8000-00000000000A";
  for (const query of ["", "   ", "x".repeat(MAX_CONDITION_LENGTH + 1)]) {
    give("ruleHide", CREATE, guid, NOW, storage);
    give("ruleCondition", CREATE, query, NOW, storage);
    assert.equal(take("ruleCondition", AT_CREATE, NOW, storage), null, JSON.stringify(query));
    assert.equal(take("ruleHide", AT_CREATE, NOW, storage), guid);
  }
});

test("a pin from Search reports arrives without a condition, also after an earlier pin from the tester was left unused", () => {
  const storage = memory();
  const guid = "0A1B2C3D-0000-4000-8000-00000000000A";
  give("rulePin", CREATE, guid, NOW, storage);
  give("ruleCondition", CREATE, "maple bowl", NOW, storage);
  give("rulePin", CREATE, guid, NOW, storage);

  assert.equal(take("ruleCondition", AT_CREATE, NOW, storage), null);
  assert.equal(take("rulePin", AT_CREATE, NOW, storage), guid);
});

test("an item handoff without a GUID is refused on read", () => {
  const storage = memory();
  for (const payload of ["pizza", "", "0a1b2c3d-0000-4000-8000-00000000000a; drop", "{0a1b2c3d-0000-4000-8000-00000000000a}"]) {
    give("rulePin", CREATE, payload, NOW, storage);
    assert.equal(take("rulePin", AT_CREATE, NOW, storage), null, payload);
    give("ruleHide", CREATE, payload, NOW, storage);
    assert.equal(take("ruleHide", AT_CREATE, NOW, storage), null, payload);
  }
});

test("draft field weights reach the query tester once", () => {
  const storage = memory();
  const tester = "/site-search/indexes/4/query-tester";
  const draft = '{"Summary":5,"Title":1}';
  give("queryTesterDraft", tester, draft, NOW, storage);

  assert.equal(take("queryTester", `/admin${tester}`, NOW, storage), null);
  assert.equal(take("queryTesterDraft", "/admin/site-search/indexes/5/query-tester", NOW, storage), null);
  assert.equal(take("queryTesterDraft", `/admin${tester}`, NOW, storage), draft);
  assert.equal(take("queryTesterDraft", `/admin${tester}`, NOW, storage), null);
});

test("a draft that is not an object of positive numbers is refused on read", () => {
  const storage = memory();
  const tester = "/site-search/indexes/4/query-tester";
  const tooMany = JSON.stringify(Object.fromEntries(Array.from({ length: 51 }, (_, i) => [`F${i}`, 1])));
  for (const payload of ['["Title"]', '"Title"', "null", "{}", '{"Title":"2"}', '{"Title":0}', '{"Title":-1}', '{"Title":true}', '{"Title":null}', "{not json", "", tooMany]) {
    give("queryTesterDraft", tester, payload, NOW, storage);
    assert.equal(take("queryTesterDraft", `/admin${tester}`, NOW, storage), null, payload);
  }
  assert.equal(isDraftPayload('{"Title":2,"Body":0.5}'), true);
});

test("a draft goes back only to the index settings page it came from, once, and never malformed", () => {
  const storage = memory();
  const settings = "/site-search/indexes/4/settings";
  const draft = '{"Summary":5,"Title":1}';
  give("indexSettingsDraft", settings, draft, NOW, storage);

  assert.equal(take("indexSettingsDraft", "/admin/site-search/indexes/5/settings", NOW, storage), null);
  assert.equal(take("queryTesterDraft", `/admin${settings}`, NOW, storage), null);
  assert.equal(take("indexSettingsDraft", `/admin${settings}`, NOW, storage), draft);
  assert.equal(take("indexSettingsDraft", `/admin${settings}`, NOW, storage), null);

  for (const payload of ['["Title"]', "{}", '{"Title":"2"}', '{"Title":0}', "{not json", ""]) {
    give("indexSettingsDraft", settings, payload, NOW, storage);
    assert.equal(take("indexSettingsDraft", `/admin${settings}`, NOW, storage), null, payload);
  }
});

test("a test variant reaches the query tester once, and anything but a test ID with variant b, c or d is refused", () => {
  const storage = memory();
  const tester = "/site-search/indexes/4/query-tester";
  give("queryTesterVariant", tester, "12:b", NOW, storage);
  assert.equal(take("queryTesterVariant", `/admin${tester}`, NOW, storage), "12:b");
  assert.equal(take("queryTesterVariant", `/admin${tester}`, NOW, storage), null);

  for (const payload of ["12:control", "12:e", "0:b", "x:b", "12:b ", "12"]) {
    give("queryTesterVariant", tester, payload, NOW, storage);
    assert.equal(take("queryTesterVariant", `/admin${tester}`, NOW, storage), null, payload);
  }
});

test("an expired handoff is discarded unused", () => {
  const storage = memory();
  give("queryTester", "/site-search/indexes/4/query-tester", "tea", NOW, storage);

  assert.equal(take("queryTester", "/admin/site-search/indexes/4/query-tester", NOW + HANDOFF_LIFETIME_MS + 1, storage), null);
  assert.equal(storage.map.size, 0);
});

test("garbage or a throwing storage never breaks the page", () => {
  const storage = memory();
  storage.setItem("lucene-suite:handoff", "{not json");
  assert.equal(take("ruleCreate", AT_CREATE, NOW, storage), null);

  const throwing: StorageLike = {
    getItem: () => {
      throw new Error("blocked");
    },
    setItem: () => {
      throw new Error("blocked");
    },
    removeItem: () => {
      throw new Error("blocked");
    },
  };
  assert.doesNotThrow(() => give("ruleCreate", CREATE, "x", NOW, throwing));
  assert.equal(take("ruleCreate", AT_CREATE, NOW, throwing), null);
  assert.equal(take("ruleCreate", AT_CREATE, NOW, null), null);
  assert.equal(loadReportState("4", throwing), null);
});

test("the index comes from the admin path", () => {
  assert.equal(indexFromPath("/admin/site-search/indexes/4/reports"), "4");
  assert.equal(indexFromPath("/admin/site-search/indexes/12"), "12");
  assert.equal(indexFromPath("/admin/site-search/indexes"), null);
  assert.equal(indexFromPath("/admin/lucene/indexes/4/edit"), null);
});

test("report state is kept per index and rejected when malformed", () => {
  const storage = memory();
  saveReportState("4", { from: "2030-02-01", to: "2030-02-10", preset: "custom", sort: "NoResults", page: 2, source: { kind: "endpoint", endpoint: "/api/store" } }, storage);

  assert.deepEqual(loadReportState("4", storage), { from: "2030-02-01", to: "2030-02-10", preset: "custom", sort: "NoResults", page: 2, source: { kind: "endpoint", endpoint: "/api/store" } });
  assert.equal(loadReportState("5", storage), null);
  storage.setItem("lucene-suite:reports:4", JSON.stringify({ from: "2030-02-01", to: "2030-02-10", preset: "custom", sort: "Searches", page: 0 }));
  assert.equal(loadReportState("4", storage), null);
  assert.equal(loadReportState(null, storage), null);
});

test("a saved page size is kept only when the query table offers it", () => {
  const storage = memory();
  const state = { from: "2030-02-01", to: "2030-02-10", preset: "custom", sort: "Searches", page: 1 };
  saveReportState("4", { ...state, pageSize: 50 }, storage);
  assert.deepEqual(loadReportState("4", storage), { ...state, pageSize: 50 });

  for (const pageSize of [7, "25", 0]) {
    storage.setItem("lucene-suite:reports:4", JSON.stringify({ ...state, pageSize }));
    assert.deepEqual(loadReportState("4", storage), state);
  }
});

test("a synonym handoff carries the suggested text after the query; old handoffs read as the query alone", async () => {
  const { MAX_HANDED_TERMS, peekTerms } = await import("./handoff.ts");
  const SYNONYM = "/site-search/indexes/4/synonyms/create";
  const storage = memory();
  give("synonymCreate", SYNONYM, "cofee", NOW, storage, ["coffee"]);
  assert.deepEqual(peekTerms("synonymCreate", `/admin${SYNONYM}`, NOW, storage), ["cofee", "coffee"]);
  // The single-query read is unchanged for every target.
  assert.equal(take("synonymCreate", `/admin${SYNONYM}`, NOW, storage), "cofee");
  assert.equal(peekTerms("synonymCreate", `/admin${SYNONYM}`, NOW, storage), null);

  give("synonymCreate", SYNONYM, "tea", NOW, storage);
  assert.deepEqual(peekTerms("synonymCreate", `/admin${SYNONYM}`, NOW, storage), ["tea"]);
  assert.equal(peekTerms("synonymCreate", `/admin${SYNONYM}`, NOW + HANDOFF_LIFETIME_MS + 1, storage), null);

  // Stored state is untrusted: non-strings and blanks are dropped, and the extras are capped.
  storage.setItem("lucene-suite:handoff", JSON.stringify({ target: "synonymCreate", path: SYNONYM, query: "a", terms: ["b", 3, null, " ", ...Array(20).fill("c")], expires: NOW + 1 }));
  const read = peekTerms("synonymCreate", `/admin${SYNONYM}`, NOW, storage)!;
  assert.deepEqual(read.slice(0, 3), ["a", "b", "c"]);
  assert.equal(read.length, 1 + MAX_HANDED_TERMS);
});

test("a report query reaches Add suggestion unchanged, quotes and markup included, and never an existing suggestion's editor", () => {
  const storage = memory();
  const create = "/site-search/indexes/4/suggestions/create";
  const query = `"bowl" <b>blank</b> & 'maple' \\ 50% {x} ü`;
  give("suggestionCreate", create, query, NOW, storage);

  assert.equal(take("suggestionCreate", "/admin/site-search/indexes/4/suggestions/12", NOW, storage), null);
  assert.equal(take("synonymCreate", `/admin${create}`, NOW, storage), null);
  assert.equal(take("suggestionCreate", `/admin${create}`, NOW, storage), query);
  assert.equal(take("suggestionCreate", `/admin${create}`, NOW, storage), null);
});
