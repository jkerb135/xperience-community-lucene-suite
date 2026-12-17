// The tag-helpers search page: its components render on the server inside the Suite's search root, and this plugin adds the rule output
// (banner, "Also searched", "Ignored") from the search data the root carries, without another request.
import { definePlugin } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-search.js";
import { ruleOutput } from "./heartwood-rule-output.js";

// Rendered once, from the server's answer; nothing shows unless the search ran.
definePlugin("heartwood-rule-output", {
  render(element, view) {
    element.replaceChildren(...(view.status === "ok" ? ruleOutput(document, view.response.rules) : []));
  },
});
