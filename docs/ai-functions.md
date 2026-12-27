---
title: AI functions
parent: Developers
nav_order: 97
---

# AI functions

Give a chat model read access to an index's search reports, insights, synonyms, stopwords and rules, and let it check the synonyms and rules it proposes. `SuiteAiFunctions` (namespace `XperienceCommunity.Lucene.Suite.Ai`) holds the functions. `AddLuceneSuite` registers it as a singleton, so nothing else needs registering.

- `Functions` is a list of `AIFunction` (Microsoft.Extensions.AI) for `ChatOptions.Tools`. The [MCP server](mcp-server) package serves them to MCP clients.
- Each function also exists as a typed method (`SearchOverview`, `TopSearches`, `ValidateRuleAsync`, …) for .NET code.

No function writes anything. The model can propose a synonym or a rule and check it, and a person saves it in the admin.

## Who may call them

`SuiteAiFunctions` checks no permissions. Its results are the site's search analytics. Lucene Suite has no live-site check for its admin permissions, so map an endpoint that uses the functions only behind your own authorization, and grant it only to the people who hold the **Site search** permissions in the admin ([Getting started › What the Admin package adds](getting-started#what-the-admin-package-adds)). The sample below requires the ASP.NET Core authorization policy `SearchAdmins`, which your site defines for those people.

## Use them with a chat client

Register an `IChatClient` with function invocation, as Microsoft.Extensions.AI's [`AddChatClient(...).UseFunctionInvocation()`](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) shows for your model provider. Then pass the functions as tools:

```csharp
using Microsoft.Extensions.AI;
using XperienceCommunity.Lucene.Suite.Ai;

app.MapPost("/search-assistant", async (AssistantQuestion question, IChatClient chat, SuiteAiFunctions suite, CancellationToken cancellationToken) =>
{
    var options = new ChatOptions { Tools = [.. suite.Functions] };
    var response = await chat.GetResponseAsync(question.Text, options, cancellationToken);
    return Results.Ok(response.Text);
}).RequireAuthorization("SearchAdmins");

public sealed record AssistantQuestion(string Text);
```

Asked "Which searches on SiteSearch found nothing last week?", the model calls `list_indexes`, then `top_searches` with `sort` `no_results`, and answers from the rows.

From .NET code, call the typed methods instead:

```csharp
var overview = suite.SearchOverview("SiteSearch", new DateOnly(2030, 1, 1), new DateOnly(2030, 1, 31));
Console.WriteLine($"{overview.Searches} searches, {overview.NoResultRate:P1} without results");
```

## The functions

Dates are UTC days as `yyyy-MM-dd`. A range ends today at the latest and spans at most `LuceneSuite:Analytics:Retention:DailyRetention` ([Configuration](configuration)). `language` (a content language code name) and `segment` (a [report segment](segments) ID from `list_indexes`) are optional and narrow the counts as the report page's filters do ([Search reports](search-reports#segment)). Rates are fractions from 0 to 1.

| Function | Parameters | Returns |
|---|---|---|
| `list_indexes` | none | Every index with its languages, ranking method, searched fields and weights, typo tolerance and synonym expansion limit; every report segment with its ID |
| `search_overview` | `index`, `from`, `to`, `language`, `segment` | Searches, no-result searches and rate, click-through rate, conversion rate, average click position, Did you mean shown and helped rate, the previous range's searches, and the last day counted |
| `top_searches` | `index`, `from`, `to`, `sort`, `take`, `language`, `segment` | Queries with searches, no-result searches, click-through rate, average click position, and median and 95th percentile response times in milliseconds. `sort` is `searches` (default), `no_results`, `lowest_ctr`, `slowest` or `did_you_mean` |
| `top_items` | `index`, `from`, `to`, `take`, `language`, `segment` | The most clicked items with their title and content type in the index, clicked searches, conversions and average click position. Only items a visitor who is not signed in may see, still in the index, are listed, without a total: a count of every clicked item would tell how many secured items were clicked |
| `search_insights` | `index`, `from`, `to`, `language`, `segment` | The [insights](insights): `content_gap`, `relevance_miss`, `buried_answer`, `slow_query` or `regression`, with the query, its numbers, the rules that fire for it and whether a synonym applies |
| `list_synonyms` | `index` | Up to 200 synonyms: kind (`twoWay` or `oneWay`), input, terms, `status` and valid. `status` is `draft`, `scheduled`, `published` (searches use it now) or `unpublished` |
| `list_stopwords` | `index` | The stopword sets with their name, `status` (as for `list_synonyms`) and words |
| `list_rules` | `index` | Up to 200 rules by priority, in the JSON shape `validate_rule` takes |
| `explain_query` | `index`, `query` | The synonym substitutions, the stopwords removed and the rules that fire for the query now |
| `validate_synonym` | `index`, `kind`, `terms`, `input` | Whether the admin would accept the synonym, the errors with their field paths, and the synonym as it would be saved, with `status` `draft` |
| `validate_rule` | `rule` (JSON text) | Whether the admin would accept the rule, and the errors with their paths in the JSON |
| `relevance_baseline` | `index`, `method`, `language` | The [relevance grades](relevance-grades) baseline: the ranking method measured, the mean NDCG@10 and each graded search with its NDCG@10 and confirmed grades. `method` is a ranking method identifier, such as `LuceneSuite.Hybrid`; without it the index's own method is measured. `language` reads that language's grades; without it, the grades kept for all languages. The searches run again without being recorded |

`take` defaults to 20 and is clamped to 1–50.

### Rules as JSON

`validate_rule` takes the rule as JSON text in the shape `list_rules` returns:

```json
{
  "indexName": "SiteSearch",
  "name": "Lathe guide first",
  "priority": 10,
  "publishedFromUtc": "2026-01-01T00:00:00Z",
  "publishedUntilUtc": null,
  "match": "any",
  "groups": [
    { "match": "all", "conditions": [ { "type": "LuceneSuite.QueryText", "properties": { "anchoring": "contains", "pattern": "lathe" } } ] }
  ],
  "actions": [
    { "type": "LuceneSuite.Pin", "properties": { "itemGuid": "0a000000-0000-0000-0000-00000000000a", "position": 1 } }
  ]
}
```

`type` is the identifier a condition or action is registered under, built-in or [your own](rules-in-code#custom-rule-types). The function's description lists every registered identifier with the JSON schema of its properties, so the model sees your types too. `priority` defaults to 10. `publishedFromUtc` is when the rule goes live and `publishedUntilUtc` when it stops, both in UTC ([Rules in code › The rule model](rules-in-code#the-rule-model)); a proposal without `publishedFromUtc` is a draft, which an editor saves and publishes in the admin ([Rules and synonyms › Publishing](rules-and-synonyms#publishing)). An unpublish date without a publish date returns *Needs publishedFromUtc.*, and one that is not later returns *Must be later than publishedFromUtc.*, both at `publishedUntilUtc`. The checks are the ones `ISuiteRuleService.ValidateAsync` runs ([Rules in code › Manage rules from code](rules-in-code#manage-rules-from-code)), plus an error for a `type` that is not registered and for properties that do not fit their type.

### What explain_query cannot decide

`explain_query` evaluates rules for a visitor with no selected facets, no contact groups and no member sign-in. A rule that the query text alone does not rule out, but whose conditions also need a facet, a contact group or a signed-in member, is listed as `not_evaluated`. So is any rule with a custom condition or action, because only a search runs those.

## Errors

A function never throws at the model. An unknown index, a range that is not valid, an unknown `sort`, a missing argument or rule text that is not JSON of the rule shape returns:

```json
{ "error": "Lucene index 'SiteSerch' does not exist; list_indexes returns the index names." }
```

The typed methods throw `ArgumentException` for the same input.

## Privacy

Everything a function returns goes to your model provider. Query texts come from the reports, which store them lower-cased with emails replaced by `{email}` and phone-number-like digit runs replaced by `{number}`. Before returning a query, the functions mask emails and phone numbers again and also replace any run of six or more digits, such as an order number, with `{number}`. Other personal data a visitor typed, such as a name, is still in the query text. Segment filters hide queries and items with fewer than `LuceneSuite:Analytics:MinSegmentRowSearches` searches (default 5), as the report page does.

### Related pages

- [Analytics from code › Read search metrics](analytics-from-code#read-search-metrics): the same numbers as typed C# results, with paging and sources.
- [Rules in code](rules-in-code): saving rules from code.
- [MCP server](mcp-server): the functions as MCP tools for an AI assistant.
