---
title: Semantic search
parent: Developers
nav_order: 49
---

# Semantic search

Find results by meaning as well as by their words. The built-in **Hybrid (keywords and meaning)** ranking method combines the standard keyword ranking with the documents whose meaning is closest to the search text, so a search for "boil water" can find an electric kettle whose page never uses those words.

Meaning comes from embeddings: vectors an embedding model generates from text. The Suite stores one embedding per document at index time and asks for the embedding of the search text at search time. It ships no model and no provider: your site registers one through [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai), and the Suite calls it as `IEmbeddingGenerator<string, Embedding<float>>`.

Setting it up takes four steps: register a generator, mark the fields to embed, write documents with `WriteAsync`, and rebuild the index. Then choose Hybrid for the index or for an A/B test variant.

The C# files compile against the Suite, `Kentico.Xperience.Lucene.Core` and `Microsoft.Extensions.AI.Abstractions` (.NET 10, `ImplicitUsings` on, an ASP.NET Core site).

## Register an embedding generator

Register one `IEmbeddingGenerator<string, Embedding<float>>` in `Program.cs`. Any Microsoft.Extensions.AI provider package supplies one, or a small class of your own does ([Example: Ollama](#example-ollama)): a local model through Ollama keeps every text on your servers, a hosted service (OpenAI, Azure OpenAI) receives it ([Privacy](#privacy)).

Use the same model for indexing and searching: embeddings of two models can't be compared.

### Example: Ollama

[Ollama](https://ollama.com) serves embedding models on the web server itself. Install it, then pull the model once: `ollama pull nomic-embed-text`. The example store also has a `docker-compose.yml` that starts Ollama on `localhost:11434` and pulls the model (`examples/LuceneSuite/README.md`). This generator calls Ollama's `api/embed` endpoint with `HttpClient`, so it needs no Ollama package. It is the one the [example store](example-store) uses (`examples/LuceneSuite/Features/Search/Setup/OllamaEmbeddingGenerator.cs`):

```csharp
using System.Net.Http.Json;

using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace MySite.Search;

/// <summary>Embeds text with a model served by Ollama, with nomic-embed-text's task prefix from the purpose the Suite sends.</summary>
public sealed class OllamaEmbeddingGenerator(HttpClient http, string model) : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        string prefix = options?.AdditionalProperties?.GetValueOrDefault(SuiteEmbeddingPurpose.PropertyName) switch
        {
            SuiteEmbeddingPurpose.Document => "search_document: ",
            SuiteEmbeddingPurpose.Query => "search_query: ",
            _ => string.Empty,
        };
        string[] input = [.. values.Select(value => prefix + value)];

        using var response = await http.PostAsJsonAsync("api/embed", new EmbedRequest(model, input), cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken);
        if (body?.Embeddings is not { } embeddings || embeddings.Length != input.Length)
        {
            throw new InvalidOperationException($"Ollama returned {body?.Embeddings?.Length ?? 0} embeddings for {input.Length} texts.");
        }

        return [.. embeddings.Select(vector => new Embedding<float>(vector))];
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private sealed record EmbedRequest(string Model, string[] Input);

    private sealed record EmbedResponse(float[][]? Embeddings);
}
```

Register it in `Program.cs` as a typed HTTP client:

```csharp
using Microsoft.Extensions.AI;

using MySite.Search;

builder.Services.AddHttpClient("Ollama", client => client.BaseAddress = new Uri("http://localhost:11434/"))
    .AddTypedClient<IEmbeddingGenerator<string, Embedding<float>>>(client => new OllamaEmbeddingGenerator(client, "nomic-embed-text"));
```

An Ollama error status, an unreachable server or a short answer throws, and the Suite then indexes the document without an embedding or ranks the search by keywords ([When the generator fails](#write-documents-with-writeasync)).

The example store registers it only when `Heartwood:Ollama:Enabled` is `true` (default `false` in `appsettings.json`), with `Heartwood:Ollama:BaseUrl` (default `http://localhost:11434/`) and `Heartwood:Ollama:Model` (default `nomic-embed-text`). To try it, start the store with the environment variable `Heartwood__Ollama__Enabled=true` and rebuild the Heartwood index. Its index keeps the standard ranking; compare Hybrid with it through an A/B test variant or the query tester ([Choose Hybrid](#choose-hybrid)).

### Documents and queries are embedded differently

Every call the Suite makes says what it embeds: `EmbeddingGenerationOptions.AdditionalProperties` holds the key `SuiteEmbeddingPurpose.PropertyName` (`LuceneSuite.Purpose`) with `SuiteEmbeddingPurpose.Document` (`document`) when it indexes a document and `SuiteEmbeddingPurpose.Query` (`query`) when it embeds search text. The constants are in `XperienceCommunity.Lucene.Suite.Semantic`.

Models such as `nomic-embed-text` expect a task prefix on every text, `search_document: ` or `search_query: `. The [Ollama generator](#example-ollama) adds it itself. A provider package's generator doesn't; wrap it in this class, registered as `new NomicTaskPrefixes(providerGenerator)`:

```csharp
using Microsoft.Extensions.AI;

using XperienceCommunity.Lucene.Suite.Semantic;

namespace MySite.Search;

/// <summary>Adds nomic-embed-text's task prefix to every text, from the purpose the Suite sends.</summary>
public sealed class NomicTaskPrefixes(IEmbeddingGenerator<string, Embedding<float>> inner)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    public override Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        string prefix = options?.AdditionalProperties?.TryGetValue(SuiteEmbeddingPurpose.PropertyName, out object? purpose) == true
            && Equals(purpose, SuiteEmbeddingPurpose.Query)
                ? "search_query: "
                : "search_document: ";
        return base.GenerateAsync(values.Select(value => prefix + value), options, cancellationToken);
    }
}
```

A model without task prefixes needs no wrapper: register the provider's generator directly.

## Mark the fields to embed

Set `Semantic = true` on the `[SuiteTextField]` properties whose text describes the document ([Typed documents › Field kinds](typed-documents#field-kinds)):

```csharp
public sealed class StoreDocument : SuiteDocument
{
    [SuiteTextField(Semantic = true)]
    public string? Title { get; init; }

    [SuiteTextField(Stored = false, Semantic = true)]
    public string? Body { get; init; }
}
```

- **What is embedded.** The non-blank values of the semantic fields, in the order the class declares them, each trimmed and joined with a blank line. A string collection adds each of its values.
- **Plain text.** HTML in a value, such as a rich text field's, is sent as plain text: `<script>` and `<style>` elements are dropped with their content, every other tag becomes a space, entities such as `&amp;` are decoded and runs of whitespace become one space.
- **Length.** At most `SuiteDocumentWriter<T>.MaxEmbeddingCharacters` characters of that plain text (default 2000, at least 1) are sent; longer text is cut at the last whitespace before the limit. Put the most telling field first.
- **Stored or not.** The value doesn't need to be stored: the writer reads it from your document object.
- **No semantic field.** A document type without one never gets an embedding, and the writer never calls the generator for it.

## Write documents with `WriteAsync`

Give the writer the site's `SuiteDocumentEmbeddings`, and return `WriteAsync` instead of `Write` from `MapToLuceneDocumentOrNull` ([Typed documents › Write documents in your indexing strategy](typed-documents#write-documents-in-your-indexing-strategy)). `AddLuceneSuite` registers it: it holds your generator, the [settings](#settings) and the site's access filters, which decide [whose text the generator receives](#secured-and-hidden-documents). Without a registered generator, documents are written without embeddings. Kentico creates indexing strategies through dependency injection, so the strategy takes it in its constructor, and passes on the `context` Kentico gives it, which names the index:

```csharp
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace MySite.Search;

public sealed class ProductIndexingStrategy(SuiteDocumentEmbeddings embeddings, ILogger<ProductIndexingStrategy> logger)
    : DefaultLuceneIndexingStrategy
{
    private readonly SuiteDocumentWriter<StoreDocument> writer = new() { Embeddings = embeddings, Logger = logger };

    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    public override async Task<Document?> MapToLuceneDocumentOrNull(
        IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventWebPageItemModel page || await LoadProduct(page, cancellationToken) is not { } product)
        {
            return null;
        }

        return await writer.WriteAsync(new StoreDocument { Title = product.Name, Body = product.Description }, item, context, cancellationToken);
    }
}
```

`WriteAsync` builds the document exactly as `Write` does, calls the generator once with the semantic text, and adds the embedding, scaled to unit length, as the stored binary field `SuiteEmbedding.FieldName` (`LuceneSuiteEmbedding`, 4 bytes per dimension: about 3 KB per document at 768 dimensions), with the generator's model id in `SuiteEmbedding.ModelFieldName` (`LuceneSuiteEmbeddingModel`) when it reports one. No document may declare a field of either name.

**When the generator fails** (the provider is down, the call takes longer than `DocumentTimeout`, the vector is empty), the document is still written, without an embedding: it is found by its words only. The writer's `Logger` gets one warning per document type per process: *Lucene Suite indexed item … without an embedding: asking the access filters or generating the embedding of its … document failed (exception type). It is still found by its words.* It names the item's GUID, the document type and the exception's type, never the text. A canceled rebuild throws `OperationCanceledException` instead.

### Secured and hidden documents

By default only documents that a visitor who is not signed in may see are embedded. The text of every other document never reaches the generator:

- members-only and role-restricted documents, and secured items written as visible to nobody ([Secured content](secured-content));
- documents that an [access filter](custom-search-code#decide-what-visitors-may-see) of the index hides from such a visitor. The writer asks the same filters as searches do, so there is nothing more to register.

They are still indexed: visitors who may see them find them by their words, and Hybrid ranks them by keywords only, next to the documents it also ranks by meaning.

**What a filter sees while a document is indexed:**

- **The page's website channel.** For a web page, `IWebsiteChannelContext` gives the page's own channel, as a visitor's request there would, whoever publishes it and from wherever. A filter that hides one channel's pages from visitors who are not signed in therefore keeps them from being embedded, and other channels' pages are embedded.
- **Nobody signed in.** `HttpContext.User` is not signed in, and there are no cookies.
- **Nothing else about a request.** The host, scheme, path, query string, other headers, IP address, session, route values and `HttpContext.Items` are not known. So is the channel of an item that is not a web page, such as a reusable content item. Asking for one of them throws, rather than giving an empty value that a filter could take for an answer, and the document is not embedded, also when the filter catches the exception. Some calls ask for one of them behind the scenes, among others a log entry of level Warning or above, for which Kentico's event log reads the URL; `IPreferredLanguageRetriever`, which reads the route (use the context's `LanguageName` instead); and `IContentRetriever` without an explicit channel, language and preview setting.
- **This document's fields.** Those of the document class, and `ContentTypeName`, `LanguageName` and `ItemGuid`, which Kentico adds. A field your strategy adds to the document that `WriteAsync` returned comes too late: the filter finds no value in it. Declare a field that a filter tests on the document class. `Url` can be tested only when the document class sets it.
- **The document's language** as `LanguageName`. `Fields` holds the fields of this document's class and those Kentico adds. Other documents of the index may have more, so asking `Fields` for any other field throws as well. A filter that has one rule for indexes with a field and another for those without it should decide by `IndexName`; otherwise the indexes without the field get no embeddings.

A filter that throws, asks for something unknown or adds no condition keeps every document of its index from being embedded. The log says so at most once a minute: *Lucene Suite sends no text for embedding from index …: access filter … could not be applied, because …*, followed by what it asked for, such as *it asks for the host, which is not known outside a visitor's request*. A condition on a field the document doesn't have, or on a tokenized one, is not met; that isn't logged here. Such a filter hides everything in searches, which log it, but a document can still be embedded when it meets another alternative of an `AnyOf`. A registration that can't work leaves documents without embeddings too, with the writer's warning above.

**The decision is made when the document is indexed.** A document that becomes visible later, such as an article on its publication date, is found by its words from that day, but gets its embedding only when it is indexed again: publish it again or rebuild the index. The other way round, hiding a document later doesn't take back text already sent. After you add or change a filter, rebuild the index so embeddings of documents it hides are removed.

To embed all of these documents too, set `LuceneSuite:Semantic:EmbedSecuredDocuments` to `true` and rebuild the index. The generator then receives the text of every document indexed, secured and hidden: do it only with a provider that keeps the text on your servers (Ollama on your server), or one you may share members' and staff content with.

Try it in the example: [Documents that are not embedded](example-store-scenarios#documents-that-are-not-embedded).

### Rebuild the index

Embeddings are written only when documents are indexed. After you register the generator or mark a field semantic, rebuild the index in the Kentico Lucene administration application ([Typed documents › Rebuild the index after changing the class](typed-documents#rebuild-the-index-after-changing-the-class)). Changing the model needs a rebuild too. Each embedding is stored with the model id the generator reports (`EmbeddingGeneratorMetadata.DefaultModelId`, in the stored field `SuiteEmbedding.ModelFieldName`), and Hybrid and [related items](related-items) compare only embeddings of the generator's current model: until the rebuild, documents embedded by another model are found by their words only, and their related items share their words. Embeddings stored without a model id (by a generator that reports none) are used only while the current generator reports none either.

**What you see when it worked:** the index's size grows by about 3 KB per document at 768 dimensions, and with Hybrid chosen ([below](#choose-hybrid)) a search finds documents that share no word with it.

## Choose Hybrid

Hybrid is registered by the Suite under the identifier `LuceneSuite.Hybrid`; it appears as **Hybrid (keywords and meaning)** in every **Ranking method** list:

- for the whole index: **Site search → Indexes → (index) → Index settings → Ranking method** ([Index settings › Ranking](index-settings#ranking));
- for the visitors of one A/B test variant, to compare it with the standard ranking first: the variant's **Ranking method** ([A/B tests › Create a test](ab-tests#create-a-test)).

The search embeds the search text only when the search's ranking method is Hybrid (the variant's, else the index's), a generator is registered, the search has text, and it is not a type-ahead search. Type-ahead requests and browse searches without text rank like the standard ranking and never call the generator.

## How Hybrid ranks

1. **Keyword candidates.** The top `LexicalCandidates` results of the standard ranking (the text with its synonym and typo variants and the fired rules' boosts).
2. **Meaning candidates.** The top `VectorCandidates` documents by cosine similarity between their embedding and the search text's, among documents whose similarity is at least `MinSimilarity`.
3. **Fusion.** Each candidate scores the sum of 1 / (`RrfK` + rank) over the two lists it is in (Reciprocal Rank Fusion, ranks starting at 1). A document in both lists ranks above one in only one of them at a similar rank.
4. **The usual rules still apply.** Hidden items, filters, show-only conditions, the language, [member access](secured-content) and the site's [access filters](custom-search-code#decide-what-visitors-may-see) remove candidates afterwards, and pinned items keep their positions. Facet counts and the total count the fused results that remain.

The result matches only the candidates: a document that is neither a keyword nor a meaning candidate is not returned, and a search that matches nothing either way returns nothing.

**When the search text can't be embedded** (no generator is registered, the generator throws, or it takes longer than `QueryTimeout`), the search ranks exactly like the standard ranking. A warning is logged at most once a minute, naming the index and the exception's type, never the text: *Lucene Suite could not embed the search text on index … (exception type); it ranked by keywords only.* A visitor whose request is aborted while the text is embedded gets `OperationCanceledException`, as from any canceled `SearchAsync`.

## Settings

Under `LuceneSuite:Semantic`, one set for every index:

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Semantic:QueryTimeout` | 00:00:01.500 | above zero | Longest wait for the embedding of the search text. After it the search ranks by keywords only. |
| `LuceneSuite:Semantic:LexicalCandidates` | 1000 | at least 1 | Most keyword matches fused, best first. |
| `LuceneSuite:Semantic:VectorCandidates` | 50 | at least 1 | Most documents fused for their meaning, closest first. |
| `LuceneSuite:Semantic:MinSimilarity` | 0.5 | 0 – 1 | Lowest cosine similarity for a document to be fused for its meaning. The right value depends on the embedding model, because models spread their similarities differently. Measure it on your own searches with the [Relevance page](relevance-grades): raise it when Hybrid returns unrelated documents, lower it when it misses related ones, and keep the value whose mean NDCG is highest. |
| `LuceneSuite:Semantic:RrfK` | 60 | above zero | The k of Reciprocal Rank Fusion. A larger k flattens the difference between top and lower ranks. |
| `LuceneSuite:Semantic:DocumentTimeout` | 00:00:10 | above zero | Longest wait for the embedding of one document at index time. After it the document is indexed without an embedding and is found by its words only. |
| `LuceneSuite:Semantic:EmbedSecuredDocuments` | false | true or false | Whether documents a visitor who is not signed in may not see (members-only, role-restricted or hidden by an access filter) are embedded at index time ([Secured and hidden documents](#secured-and-hidden-documents)). |

A value outside its range stops the application at startup with an `OptionsValidationException` naming the key.

## Measuring relevance

Whether Hybrid ranks your site's searches better than keywords alone, and which [settings](#settings) suit your content, is measured, not guessed: a set of real searches, each with the documents that should come back, scored for both rankings.

### The Suite's own evaluation set

The Suite's tests hold one for the example store, in `tests/XperienceCommunity.Lucene.Suite.Tests/Evaluation/`:

- `heartwood-corpus.json`: the store's 24 products and 12 journal articles, with the title and body text its indexing strategy writes.
- `heartwood-queries.json`: 40 searches with a grade for each relevant document: 3 the answer, 2 closely relevant, 1 related. Half use the catalog's own words ("bowl gouge"); half describe a need in other words ("tool to sharpen chisels"), which keywords miss.
- `heartwood-vectors.json`: the `nomic-embed-text` embeddings of every document and search text, recorded once, so the tests need no model.

`EvaluationSetTests` indexes the corpus with `WriteAsync` and the recorded embeddings, runs every search with the standard ranking and with Hybrid, and scores each by its mean NDCG@10 (below). The test fails when Hybrid scores below the standard ranking or below its recorded floor, or when the Suite embeds a text that was not recorded. `EvaluationRecording` records the embeddings again from a local Ollama after the corpus, the searches or the embedded text change: set the environment variable `LUCENESUITE_RECORD_OLLAMA` to `http://localhost:11434/` and run it with `dotnet test --filter EvaluationRecording`.

### Measure your own site

1. **Pick the searches.** Take 30 to 50 from [Search reports](search-reports): the most frequent ones and the ones that found nothing. Keep the visitor's wording.
2. **Judge the results.** For each search, list the documents that should come back by a stored field that names them, such as the URL, and grade each: 3 the answer, 2 closely relevant, 1 related. Unlisted documents count as irrelevant.
3. **Score a ranking.** Run every search through `ISuiteSearchService` and score the top 10 hits. This class returns the mean NDCG@10 of the index's current ranking method, from 0 (nothing relevant found) to 1 (every search returns its graded documents best first):

   ```csharp
   using XperienceCommunity.Lucene.Suite.Search;

   namespace MySite.Search;

   /// <summary>A search text with the grade (1 to 3) of each relevant document, by the value of one of its stored fields.</summary>
   public sealed record JudgedSearch(string Query, IReadOnlyDictionary<string, int> Grades);

   public static class RelevanceScore
   {
       /// <summary>The mean NDCG@10 of the index's current ranking method over the searches.</summary>
       public static async Task<double> MeanNdcgAsync(ISuiteSearchService search, string indexName, string keyField,
           IReadOnlyList<JudgedSearch> searches, CancellationToken cancellationToken = default)
       {
           double total = 0;
           foreach (var judged in searches)
           {
               var response = await search.SearchAsync(
                   new SuiteSearchRequest { IndexName = indexName, Query = judged.Query, PageSize = 10, TrackAnalytics = false }, cancellationToken);
               var grades = response.Hits.Select(hit => hit.Fields.TryGetValue(keyField, out var values) ? judged.Grades.GetValueOrDefault(values[0]) : 0);
               total += Dcg(grades) / Dcg(judged.Grades.Values.OrderDescending());
           }

           return total / searches.Count;
       }

       /// <summary>Each grade's gain, 2^grade - 1, discounted by log2 of its rank + 1, summed over the top 10.</summary>
       private static double Dcg(IEnumerable<int> grades) =>
           grades.Take(10).Select((grade, index) => (Math.Pow(2, grade) - 1) / Math.Log2(index + 2)).Sum();
   }
   ```

   Call it from a development-only endpoint of your site, on a copy of the production index, so the scoring searches stay out of Search reports (`TrackAnalytics = false`) and off the live site:

   ```csharp
   using XperienceCommunity.Lucene.Suite.Search;

   using MySite.Search;

   if (app.Environment.IsDevelopment())
   {
       app.MapGet("/dev/relevance", async (ISuiteSearchService search, CancellationToken cancellationToken) =>
       {
           var searches = System.Text.Json.JsonSerializer.Deserialize<List<JudgedSearch>>(
               await File.ReadAllTextAsync("relevance-searches.json", cancellationToken), System.Text.Json.JsonSerializerOptions.Web)!;
           return await RelevanceScore.MeanNdcgAsync(search, "Store", "Url", searches, cancellationToken);
       });
   }
   ```

   `relevance-searches.json` holds the judged searches, such as `[{ "query": "bowl gouge", "grades": { "/shop/bowl-gouge": 3, "/journal/sharpening": 2 } }]`.
4. **Compare.** Open `/dev/relevance` with the index's **Ranking method** set to the standard ranking, then to **Hybrid (keywords and meaning)** ([Index settings › Ranking](index-settings#ranking)), and note both numbers. Hybrid is worth turning on when its number is higher. To tune it, change one [setting](#settings) at a time in `appsettings.Development.json`, restart and open the page again; keep the change when the number rises.

## Privacy

- **Indexed text.** The text of the semantic fields goes to the generator for every document indexed that a visitor who is not signed in may see. Secured documents, and those an access filter hides, are sent only with `EmbedSecuredDocuments` on ([Secured and hidden documents](#secured-and-hidden-documents)). A hosted provider receives the content of the documents sent; a local one (Ollama on your server) keeps it on your servers.
- **Search text.** The visitor's search text goes to the generator on each Hybrid search, after the Suite masks it: email addresses become `{email}`; phone-number-like runs (7 or more digits after a `+`, 10 or more digits with any separators, or 7 or more digits separated by punctuation such as `-`, `.` or parentheses) and any other run of 6 or more digits become `{number}`. Names and other personal data a visitor types are not masked, so with a hosted provider the provider receives them; with a local one they stay on your servers.
- **Logs.** No warning of the Suite's semantic search contains indexed or searched text.

## Limits

- **Every embedding is compared on each search.** Hybrid compares the search text's embedding with every stored embedding of the index, and keeps the decoded embeddings in memory per index segment (about 3 KB per document at 768 dimensions). Expect search time to grow with the index; above roughly 100 000 documents the comparison dominates it.
- **Candidates are picked before restrictions.** The keyword and meaning candidates are picked from the whole index, and hidden items, filters, show-only conditions and access remove them afterwards. A visitor who may see a small part of the index can get fewer than `VectorCandidates` results by meaning, or none.
- **Totals are capped.** A Hybrid search returns at most `LexicalCandidates` + `VectorCandidates` results (1050 at the defaults), so totals and facet counts of broad searches are lower than with the standard ranking.
- **One set of settings.** The settings apply to every index that uses Hybrid.

### Related pages

- [Related items](related-items): the items closest to one item, from the same embeddings
- [Ranking methods](ranking-methods)
- [Index settings › Ranking](index-settings#ranking)
- [A/B tests](ab-tests)
- [Typed documents](typed-documents)
- [Configuration](configuration)
