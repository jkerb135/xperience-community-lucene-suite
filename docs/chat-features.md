---
title: Chat features
parent: Developers
nav_order: 98
---

# Chat features

Let the site's AI chat service turn a sentence-like search into filters. A visitor who searches *a hart mallet under 50 dollars* gets the *Brand* filter set to *Hart*, the *Price* filter set to *..50*, and a search for *mallet*, with a notice that says so and a link back to the words as typed.

It is off for every index until a marketer turns it on in the index settings ([Index settings › Filters](index-settings#filters)), and it does nothing until the site registers a chat client. The same chat client powers [AI review](#ai-review) in Search reports and [relevance drafts](#relevance-drafts) on the Relevance page.

## Register a chat client

Register an `IChatClient` (Microsoft.Extensions.AI) for your model provider, as [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) shows; `CreateChatClientForYourProvider` below stands for your provider's client. The Suite resolves it from the application's services; it needs no function invocation and no tools. The model must answer with JSON when asked for a JSON schema response format.

```csharp
using Microsoft.Extensions.AI;

builder.Services.AddSingleton<IChatClient>(provider => CreateChatClientForYourProvider(provider));
```

Then turn on **Turn sentence-like searches into filters** in **Site search → Indexes → (index) → Index settings**.

### Example: Ollama

[Ollama](https://ollama.com) serves chat models on the web server itself, so search text never leaves your servers. Pull a model once, such as `ollama pull qwen3:8b`; the example store's `docker-compose.yml` starts Ollama and pulls it (`examples/LuceneSuite/README.md`). The example store's client calls Ollama's `api/chat` endpoint with `HttpClient`, so it needs no Ollama package: `examples/LuceneSuite/Features/Search/Setup/OllamaChatClient.cs`. It sends the messages' roles and text without streaming and with thinking off (`"think": false`, so a thinking model such as `qwen3:8b` answers without spending time on reasoning text), turns a JSON schema response format into Ollama's `format`, passes on `Temperature` and `MaxOutputTokens`, and throws on an error status, so the Suite searches as typed or shows the review's generic message. It also passes tools and returns the model's tool calls, which the Suite's features do not use but a chat assistant does ([Chat assistant sample](chat-assistant-sample)).

Register it in `Program.cs` as a typed HTTP client:

```csharp
using Microsoft.Extensions.AI;

using MySite.Search;

builder.Services.AddHttpClient("OllamaChat", client =>
    {
        client.BaseAddress = new Uri("http://localhost:11434/");
        // LuceneSuite:Chat:Timeout and ReviewTimeout cancel the call; the HTTP client adds no limit of its own.
        client.Timeout = Timeout.InfiniteTimeSpan;
    })
    .AddTypedClient<IChatClient>(client => new OllamaChatClient(client, "qwen3:8b"));
```

The example store registers it with its embedding generator when `Heartwood:Ollama:Enabled` is `true`, with `Heartwood:Ollama:ChatModel` (default `qwen3:8b`). A small local model answers slower than a hosted one, and its first answer waits while the model loads. Raise both timeouts for local models ([Settings](#settings)), for example `LuceneSuite:Chat:Timeout` to `00:00:10` so searches are not searched as typed while the model thinks, and `LuceneSuite:Chat:ReviewTimeout` to `00:02:00`: an AI review on llama3.2 on a CPU took 43 seconds, past the 30-second default.

### Example: Claude

Anthropic's .NET SDK, the `Anthropic` NuGet package, returns an `IChatClient` that sends the Suite's JSON schema response format to Claude as structured output. Anthropic has no embeddings API, so [semantic search](semantic-search) needs another embedding generator, such as Ollama's. Search text goes to Anthropic's servers ([Privacy](#privacy)).

```powershell
dotnet add package Anthropic
```

Register it in `Program.cs`:

```csharp
using Anthropic;

using Microsoft.Extensions.AI;

// The SDK reads the API key from the ANTHROPIC_API_KEY environment variable.
builder.Services.AddSingleton<IChatClient>(_ => new AnthropicClient().AsIChatClient("claude-haiku-5-5"));
```

Claude Haiku 5.5 thinks before it answers, at medium effort unless the request sets one. The Suite sets none, so the example store wraps the client in `examples/LuceneSuite/Features/Search/Setup/LowEffortChatClient.cs`, which asks for low effort on every request that sets none:

```csharp
builder.Services.AddSingleton<IChatClient>(_ => new LowEffortChatClient(new AnthropicClient().AsIChatClient("claude-haiku-5-5")));
```

The example store registers it in place of the Ollama chat client when `Heartwood:Anthropic:Enabled` is `true`, with `Heartwood:Anthropic:Model` (default `claude-haiku-5-5`) and the API key from `Heartwood:Anthropic:ApiKey` when set; Ollama still makes the embeddings when `Heartwood:Ollama:Enabled` is `true` ([Example store scenarios › Chat features from Claude](example-store-scenarios#chat-features-from-claude)).

## When a search is turned into filters

Only searches of a [declared search](search-endpoint) with filters, through the Widgets package's search endpoint or a server-rendered search page, and only when all of these hold:

- the index has **Turn sentence-like searches into filters** on and an `IChatClient` is registered;
- the request is the visitor's submitted search: not a type-ahead keystroke, not a related-items request, not a page or filter change of an earlier search;
- the text has at least `LuceneSuite:Chat:NaturalLanguageMinWords` words;
- the visitor has chosen no value of any of the search's filters;
- the URL has no `nl=off`;
- the page is not in Page Builder edit mode.

The chat client is offered the search's **Facet**, **Boolean**, **Range** and **Sort** filters. **Term**, **Custom** and filter types of your own are never offered, because their value format is unknown to the Suite. Each offered filter is described by its name, its label, and its values: a facet filter's values come from the index's public documents (at most `LuceneSuite:Chat:MaxFilterValues`, and no more than the index's **Values per filter**), a sort filter's are its keys, a Boolean filter's is `true`, and a range filter's is the `min..max` format.

The answer is only data. A filter that is not offered, a facet or sort value that is not listed, and a value the filter does not accept as a URL value are dropped. The words searched instead of the sentence are the answer's remaining words that the visitor typed, each as often as typed; the chat client cannot add words. When no value is left, the sentence is searched as typed. When the filters and words find nothing, the sentence is searched as typed instead; that search is the one shown and recorded in Search reports, and it has no notice. A sort is asked for only when the sentence asks for an order, such as *cheapest* or *newest*.

When the chat client fails, takes longer than `LuceneSuite:Chat:Timeout`, or answers something other than the JSON asked for, the sentence is searched as typed and a warning is logged (the exception's type only, at most once a minute).

## What the search returns

The search endpoint's answer has an `interpretation` property, left out when the search ran as typed:

```json
"interpretation": {
  "filters": [
    { "name": "brand", "label": "Brand", "values": ["Hart"] },
    { "name": "price", "label": "Price", "values": ["..50"] }
  ],
  "text": "mallet"
}
```

The `query` property stays the visitor's sentence, and the applied filters show as selected in the answer's `filters`. On a server-rendered page, `SuiteSearchPage.Interpretation` holds the same values, and the filter components show the applied values as selected. In .NET, `SuiteSearchResponse.Interpretation` carries it as `SuiteInterpretation`.

Analytics record the visitor's sentence, masked as every recorded search is, not the remaining words.

Only the submitted search is interpreted. From then on it is an ordinary filtered search: every link the page builds (pages, filter options, sorts, the filter forms' fields) carries the remaining words as `q`, the applied filters and `nl=off`, so page 2 is page 2 of the same results and removing one filter keeps the others. The script store does the same: after an interpreted answer its state is the remaining words, the applied filters and `nl: "off"`, and the address bar shows that state. The *Search the words instead* link is the one way back to the sentence.

## The notice

The Results widget and the `<lucene-suite-interpretation search="…" />` tag helper show each applied filter's label with its values, as in *Showing Brand: Hart; Price: ≤ 50 for “mallet”* (or without *for “…”* when no words are left) with a link labeled *Search the words instead*. The link searches the sentence as typed with `nl=off`. A facet or sort value shows as its option's label when the filter lists that option, else as bound; a range shows as *10–50*, *≥ 10* or *≤ 50*. Nothing renders when the search ran as typed. In code, `LuceneSuiteHtmlHelper.InterpretationAsync(search)` renders the same.

On the example store's widgets search page with llama3.2, *show me ironbark tools for turning bowls* became the *Brand* filter *Ironbark Tool Co.* and the words *ironbark turning bowls* ([Example store scenarios › Natural-language filters](example-store-scenarios#natural-language-filters)):

![The example store's search page for "show me ironbark tools for turning bowls": above "4 results", the notice "Showing Brand: Ironbark Tool Co. for “ironbark turning bowls”" with the link Search the words instead, and Ironbark product cards below](assets/images/example-store/search-interpretation-desktop.png)

The model's answer can differ from one search to the next: the same sentence can also come back with *Section: Product* or a sort, or with nothing usable, in which case it is searched as typed.

The view is `~/Views/Shared/LuceneSuite/Interpretation.cshtml`, with the `SuiteSearchPage` as its model; a site overrides it by placing a view at the same path. The strings are `Interpretation.Showing`, `Interpretation.ShowingFilters` and `Interpretation.SearchWords` ([Localization](localization)).

## Filters a chat bot may set

A chat bot or agent of your own can set a declared search's filters from the same list the Suite offers its chat client. Call `SuiteSearchPages.FilterVocabularyAsync` (namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`, registered by `AddLuceneSuiteWidgets`):

```csharp
Task<IReadOnlyList<SuiteFilterVocabularyEntry>> FilterVocabularyAsync(HttpContext context, string name, string? languageName = null, CancellationToken cancellationToken = default)
```

`name` is a search declared in code or stored in the admin, matched ignoring case, as `GetAsync` takes it; a name no search has throws `InvalidOperationException` naming it. It works whether or not the index has **Turn sentence-like searches into filters** on and whether or not a chat client is registered.

Each `SuiteFilterVocabularyEntry` (namespace `XperienceCommunity.Lucene.Suite.Filters`) is one **Facet**, **Boolean**, **Range** or **Sort** filter, in declaration order; **Term**, **Custom** and filter types of your own are left out:

| Property | Value |
|---|---|
| `Name` | The filter's name, its query-string key. |
| `Label` | The filter's label; its name when none is declared. |
| `Kind` | `SuiteFilterKind.Facet`, `Boolean`, `Range` or `Sort`. |
| `Values` | `SuiteFilterVocabularyValue` items of `Value` (the query-string value) and `Label`: a facet filter's values with the value as label, a sort filter's option keys with their labels (the key when an option has none), or `true` for a Boolean filter. `null` for a range filter. |
| `RangeType` | A range filter's field type: `SuiteValueType.DateTime` takes one value `from..to` of `yyyy-MM-dd` dates, any other type one value `min..max` of plain numbers with a dot for decimals; either side may be empty. `null` for the other kinds. |

A facet filter's values come only from documents a visitor who is not signed in may see, whoever calls, so a value that only members' documents hold, or only documents an [access filter](custom-search-code#decide-what-visitors-may-see) hides from them, is never listed. They are at most `LuceneSuite:Chat:MaxFilterValues` (default 50) and the index's **Values per filter**. `languageName` (a content language code name) lists the values of that language's documents; `null`, the default, lists those of every language. It must be one of the languages the index is configured for (`LuceneIndex.LanguageNames`), matched ignoring case; any other value throws `ArgumentException` before anything is searched or cached. When the language comes from a request, check it first and answer 400 for a language the index does not list, as the example store's Burl does ([Chat assistant sample › Ask it a question](chat-assistant-sample#ask-it-a-question)). The values are read with one search of the index, not recorded in Search reports, and reused for 10 minutes per index and language, so a value added or removed shows within 10 minutes. For an index with an access filter they are read again for each call.

Bind the values a bot chooses as a visitor's URL values: put them in the search page's query string, with `nl=off` so the Suite does not turn the text into filters again, and render the page with `SuiteSearchPages.GetAsync` or the components ([Server components › Your own search page](components#your-own-search-page)). A value the filter refuses gives the page the status `Invalid`, as a visitor's would. This endpoint gives a chat model a tool whose description lists the filters of the declared search `Store`, and returns the link the model built:

```csharp
using System.Text.Json;

using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

app.MapPost("/shop-assistant", async (HttpContext context, AssistantQuestion question, IChatClient chat, SuiteSearchPages pages, CancellationToken cancellationToken) =>
{
    var filters = await pages.FilterVocabularyAsync(context, "Store", "en", cancellationToken);
    string vocabulary = JsonSerializer.Serialize(filters.Select(filter => new
    {
        filter.Name,
        filter.Label,
        Kind = filter.Kind.ToString(),
        Values = filter.Values?.Select(value => value.Value),
        Format = filter.RangeType is null ? null : filter.RangeType == SuiteValueType.DateTime ? "from..to (yyyy-MM-dd)" : "min..max",
    }));

    string? link = null;
    var search = AIFunctionFactory.Create(
        (string text, Dictionary<string, string[]> filters) =>
        {
            var query = new QueryBuilder { { "q", text }, { "nl", "off" } };
            foreach (var (name, values) in filters)
            {
                query.Add(name, values);
            }

            return link = "/search" + query;
        },
        "search_store",
        $"Searches the store. filters maps a filter name to its values; use only these filters and values: {vocabulary}");

    var response = await chat.GetResponseAsync(question.Text, new ChatOptions { Tools = [search] }, cancellationToken);
    return Results.Ok(new { response.Text, link });
});

public sealed record AssistantQuestion(string Text);
```

The chat client must be registered with function invocation, as in [AI functions › Use them with a chat client](ai-functions#use-them-with-a-chat-client). `/search` stands for the page that renders `Store`; its `GetAsync(HttpContext, "Store")` binds the values from the link as it binds a visitor's, and drops keys the search does not own.

For a fuller sample, a chat assistant that runs the search itself, checks the model's values against this list, binds them with `ISuiteSearchBinder` and shows the hits under its answer, see [A chat assistant over your search (sample)](chat-assistant-sample).

## AI review

**Review with AI** in [Search reports](search-reports#ai-review) uses the same chat client. It is off for every index until a marketer turns on **Allow AI review in Search reports** in the index settings ([Index settings › AI review](index-settings#ai-review)). Running it needs the Site search **Manage relevance grades** permission, because every review is a paid request that sends masked search text to the chat service. The admin page command checks the permission, the setting and the chat client on every run, not only when it shows the button.

Each review is one chat request with a JSON schema response format:

| Review | Sent | Answer kept |
|---|---|---|
| No-result searches | The period's searches with no-result searches, most first, and their counts | A kind from `typo`, `missing_synonym`, `missing_content`, `out_of_scope` for a search that was sent |
| Synonym ideas | The period's searches without results, then those with the lowest CTR; the index's published synonyms (at most 200); the 200 most frequent words of the searched fields in public documents | A synonym that helps a search that was sent, passes the synonym editor's checks (at most 20 terms, 100 characters and 5 words a term), has at most `LuceneSuite:Chat:MaxSynonymTerms` terms, and is not one the index has |
| Suggestions to block | The index's unblocked suggestion candidates in the report's language, most searched first | A reason from `offensive`, `personal_data`, `sensitive_topic` for a suggestion that was sent |

At most `LuceneSuite:Chat:ReviewMaxItems` searches or suggestions are sent. When the chat client fails, takes longer than `LuceneSuite:Chat:ReviewTimeout`, or answers something other than the JSON asked for, the panel shows a generic message and a warning is logged (the exception's type only, at most once a minute). Nothing is saved by a review.

## Relevance drafts

**Draft with AI** on the [Relevance page](relevance-grades#draft-grades-with-ai) drafts grades for the results of one search. It uses the same chat client and the same index setting as AI review, and is offered only to users with **Manage relevance grades**. The `DraftGrades` page command checks the setting, the chat client and the permission on every run.

The command runs the panel's search again as the admin does (public documents only, nothing recorded) and sends one chat request with a JSON schema response format:

| Sent | Answer kept |
|---|---|
| The search, masked; for each of the top 10 results its number, title (the index's first searched field) and summary (the first stored text of the index's other searched fields, cut to 500 characters) | For each result number that was sent, the first grade from 0 to 3 |

Grades for numbers that were not sent, outside 0 to 3 or not whole numbers are dropped. Failures, timeouts (`LuceneSuite:Chat:ReviewTimeout`) and unreadable answers are handled as in AI review. The command returns the drafts to the panel and saves nothing; an editor saves them, and drafts count toward the baseline only once a person confirms them.

## Settings

Under `LuceneSuite:Chat`, one set for every index:

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Chat:Timeout` | 00:00:02 | above zero | Longest wait for the chat client's answer. After it the sentence is searched as typed. |
| `LuceneSuite:Chat:NaturalLanguageMinWords` | 5 | at least 2 | Fewest words a submitted search needs before it is sent to the chat client. |
| `LuceneSuite:Chat:MaxFilterValues` | 50 | at least 1 | Most known values of one filter listed to the chat client. |
| `LuceneSuite:Chat:ReviewMaxItems` | 50 | 1 to 100 | Most searches or suggestions one AI review sends. |
| `LuceneSuite:Chat:ReviewTimeout` | 00:00:30 | above zero | Longest wait for an AI review's or relevance draft's answer. |
| `LuceneSuite:Chat:MaxSynonymTerms` | 5 | 2 to 20 | Most terms of a synonym an AI review proposes. A proposal with more is dropped: a large set tends to join unrelated searches. |

A value outside its range stops the application at startup with an `OptionsValidationException` naming the key.

## Privacy

- **What is sent.** Each interpreted search sends the declared filters' names, labels and known values, and the visitor's search text after the Suite masks it: email addresses become `{email}`; phone-number-like runs and any other run of 6 or more digits become `{number}` ([Semantic search › Privacy](semantic-search#privacy) lists the patterns). Names and other personal data a visitor types are not masked, so a hosted provider receives them; a local model keeps them on your servers.
- **What is not sent.** No contact, member, session or segment data, and no facet value of a document only some visitors may see.
- **AI review.** A review sends the reported search texts or suggestion candidates, masked the same way, with their counts; a synonym review also sends the index's synonyms and frequent words of its public documents, never a word only restricted documents hold. Segment names and visitor data are not sent.
- **Relevance drafts.** A draft sends the search, masked the same way, and the titles and summaries of public results only. No visitor data is sent.
- **Logs.** No warning of the Suite's natural-language filters contains the search text.

### Related pages

- [Index settings › Filters](index-settings#filters)
- [Search reports › AI review](search-reports#ai-review)
- [Relevance grades](relevance-grades)
- [Search endpoint](search-endpoint)
- [AI functions](ai-functions)
