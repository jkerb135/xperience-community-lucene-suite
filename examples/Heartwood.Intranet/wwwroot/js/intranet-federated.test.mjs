// Run: node --test examples/Heartwood.Intranet/wwwroot/js/intranet-federated.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";

import { moreResultsUrl, pickDidYouMean } from "./intranet-federated.js";

/** A federated response with one group per [name, result]. */
const federated = (...groups) => ({ query: "grevance", groups: groups.map(([name, result]) => ({ name, result })) });

test("did you mean: the first group with a suggestion wins, so pages come before documents", () => {
  const response = federated(
    ["Intranet", { status: "ok", didYouMean: { text: "grievance", query: "?q=grievance&dym=x" } }],
    ["Documents", { status: "ok", didYouMean: { text: "grievances", query: "?q=grievances" } }]);

  assert.deepEqual(pickDidYouMean(response, "/search"), { text: "grievance", url: "/search?q=grievance" });
});

test("did you mean: a later group's suggestion is used when earlier ones have none, failed or blank; none at all gives null", () => {
  const response = federated(
    ["Intranet", { status: "unavailable", didYouMean: { text: "payroll" } }],
    ["Extra", { status: "ok", didYouMean: { text: " " } }],
    ["Documents", { status: "ok", didYouMean: { text: "spindle & lock" } }]);

  assert.deepEqual(pickDidYouMean(response, "/search"), { text: "spindle & lock", url: "/search?q=spindle%20%26%20lock" });
  assert.equal(pickDidYouMean(federated(["Intranet", { status: "ok", didYouMean: null }]), "/search"), null);
  assert.equal(pickDidYouMean({}, "/search"), null);
});

test("more results: only an ok group with a next page links to its own page, with its query text encoded", () => {
  assert.equal(moreResultsUrl({ status: "ok", hasNext: true, query: "leave & pay" }, "/search/pages"), "/search/pages?q=leave%20%26%20pay");
  assert.equal(moreResultsUrl({ status: "ok", hasNext: false, query: "leave" }, "/search/pages"), null);
  assert.equal(moreResultsUrl({ status: "unavailable", hasNext: true, query: "leave" }, "/search/pages"), null);
  assert.equal(moreResultsUrl(undefined, "/search/pages"), null);
});
