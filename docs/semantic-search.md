---
title: Semantic search
parent: Developers
nav_order: 49
---

# Semantic search

Find results by meaning as well as by their words. The built-in **Hybrid (keywords and meaning)** ranking method combines the standard keyword ranking with the documents whose meaning is closest to the search text, so a search for "boil water" can find an electric kettle whose page never uses those words.

Meaning comes from embeddings: vectors an embedding model generates from text. The Suite stores one embedding per document at index time and asks for the embedding of the search text at search time. It ships no model and no provider: your site registers one through [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai), and the Suite calls it as `IEmbeddingGenerator<string, Embedding<float>>`.

Setting it up takes four steps: register a generator, mark the fields to embed, write documents with `WriteAsync`, and rebuild the index. Then choose Hybrid for the index or for an A/B test variant.

The C# files compile against the Suite, `Kentico.Xperience.Lucene.Core` and `Microsoft.Extensions.AI.Abstractions` (.NET 10, `ImplicitUsings` on); the `Program.cs` lines also need the OllamaSharp package.

## Register an embedding generator

Register one `IEmbeddingGenerator<string, Embedding<float>>` in `Program.cs`. Any Microsoft.Extensions.AI provider package supplies one: a local model through Ollama keeps every text on your servers, a hosted service (OpenAI, Azure OpenAI) receives it ([Privacy](#privacy)).

With Ollama running `nomic-embed-text` on the web server, through the OllamaSharp package:

```csharp
using Microsoft.Extensions.AI;

using MySite.Search;

using OllamaSharp;

builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(
    new NomicTaskPrefixes(new OllamaApiClient(new Uri("http://localhost:11434"), "nomic-embed-text")));
```

Use the same model for indexing and searching: embeddings of two models can't be compared.

### Documents and queries are embedded differently

Every call the Suite makes says what it embeds: `EmbeddingGenerationOptions.AdditionalProperties` holds the key `SuiteEmbeddingPurpose.PropertyName` (`LuceneSuite.Purpose`) with `SuiteEmbeddingPurpose.Document` (`document`) when it indexes a document and `SuiteEmbeddingPurpose.Query` (`query`) when it embeds search text. The constants are in `XperienceCommunity.Lucene.Suite.Semantic`.

Models such as `nomic-embed-text` expect a task prefix on every text, `search_document: ` or `search_query: `. This wrapper adds it from the purpose:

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
- **Length.** At most `SuiteDocumentWriter<T>.MaxEmbeddingCharacters` characters (default 2000, at least 1) are sent; longer text is cut at the last whitespace before the limit. Put the most telling field first.
- **Stored or not.** The value doesn't need to be stored: the writer reads it from your document object.
- **No semantic field.** A document type without one never gets an embedding, and the writer never calls the generator for it.

## Write documents with `WriteAsync`

Give the writer the generator, and return `WriteAsync` instead of `Write` from `MapToLuceneDocumentOrNull` ([Typed documents › Write documents in your indexing strategy](typed-documents#write-documents-in-your-indexing-strategy)). Kentico creates indexing strategies through dependency injection, so the strategy receives the generator in its constructor:

```csharp
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;

namespace MySite.Search;

public sealed class ProductIndexingStrategy(IEmbeddingGenerator<string, Embedding<float>> embeddings, ILogger<ProductIndexingStrategy> logger)
    : DefaultLuceneIndexingStrategy
{
    private readonly SuiteDocumentWriter<StoreDocument> writer = new() { Embeddings = embeddings, Logger = logger };

    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item)
    {
        if (item is not IndexEventWebPageItemModel page || await LoadProduct(page) is not { } product)
        {
            return null;
        }

        return await writer.WriteAsync(new StoreDocument { Title = product.Name, Body = product.Description }, item);
    }
}
```

`WriteAsync` builds the document exactly as `Write` does, calls the generator once with the semantic text, and adds the embedding, scaled to unit length, as the stored binary field `SuiteEmbedding.FieldName` (`LuceneSuiteEmbedding`, 4 bytes per dimension: about 3 KB per document at 768 dimensions). No document may declare a field of that name.

**When the generator fails** (the provider is down, the call times out, the vector is empty), the document is still written, without an embedding: it is found by its words only. The writer's `Logger` gets one warning per document type per process: *Lucene Suite indexed item … without an embedding: generating the embedding of its … document failed (exception type). It is still found by its words.* It names the item's GUID, the document type and the exception's type, never the text. A canceled rebuild throws `OperationCanceledException` instead.

### Rebuild the index

Embeddings are written only when documents are indexed. After you register the generator or mark a field semantic, rebuild the index in the Kentico Lucene administration application ([Typed documents › Rebuild the index after changing the class](typed-documents#rebuild-the-index-after-changing-the-class)). Rebuild again after changing the model: embeddings of another length than the search text's are ignored, so documents indexed with the old model are found by their words only until then.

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
4. **The usual rules still apply.** Hidden items, filters, show-only conditions, the language and the [access filter](secured-content) remove candidates afterwards, and pinned items keep their positions. Facet counts and the total count the fused results that remain.

The result matches only the candidates: a document that is neither a keyword nor a meaning candidate is not returned, and a search that matches nothing either way returns nothing.

**When the search text can't be embedded** (no generator is registered, the generator throws, or it takes longer than `QueryTimeout`), the search ranks exactly like the standard ranking. A warning is logged at most once a minute, naming the index and the exception's type, never the text: *Lucene Suite could not embed the search text on index … (exception type); it ranked by keywords only.* A visitor whose request is aborted while the text is embedded gets `OperationCanceledException`, as from any canceled `SearchAsync`.

## Settings

Under `LuceneSuite:Semantic`, one set for every index:

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Semantic:QueryTimeout` | 00:00:01.500 | above zero | Longest wait for the embedding of the search text. After it the search ranks by keywords only. |
| `LuceneSuite:Semantic:LexicalCandidates` | 1000 | at least 1 | Most keyword matches fused, best first. |
| `LuceneSuite:Semantic:VectorCandidates` | 50 | at least 1 | Most documents fused for their meaning, closest first. |
| `LuceneSuite:Semantic:MinSimilarity` | 0.5 | 0 – 1 | Lowest cosine similarity for a document to be fused for its meaning. Raise it when Hybrid returns unrelated documents; lower it when it misses related ones. |
| `LuceneSuite:Semantic:RrfK` | 60 | above zero | The k of Reciprocal Rank Fusion. A larger k flattens the difference between top and lower ranks. |

A value outside its range stops the application at startup with an `OptionsValidationException` naming the key.

## Privacy

- **Indexed text.** The text of the semantic fields goes to the generator for every document indexed. A hosted provider receives the content of every indexed page, secured pages included; a local one (Ollama on your server) keeps it on your servers.
- **Search text.** The visitor's search text goes to the generator on each Hybrid search, after the Suite masks it: email addresses become `{email}`; phone-number-like runs (7 or more digits after a `+`, 10 or more digits with any separators, or 7 or more digits separated by punctuation such as `-`, `.` or parentheses) and any other run of 6 or more digits become `{number}`. Names and other personal data a visitor types are not masked, so with a hosted provider the provider receives them; with a local one they stay on your servers.
- **Logs.** No warning of the Suite's semantic search contains indexed or searched text.

## Limits

- **Every embedding is compared on each search.** Hybrid compares the search text's embedding with every stored embedding of the index, and keeps the decoded embeddings in memory per index segment (about 3 KB per document at 768 dimensions). Expect search time to grow with the index; above roughly 100 000 documents the comparison dominates it.
- **Candidates are picked before restrictions.** The keyword and meaning candidates are picked from the whole index, and hidden items, filters, show-only conditions and access remove them afterwards. A visitor who may see a small part of the index can get fewer than `VectorCandidates` results by meaning, or none.
- **Totals are capped.** A Hybrid search returns at most `LexicalCandidates` + `VectorCandidates` results (1050 at the defaults), so totals and facet counts of broad searches are lower than with the standard ranking.
- **One set of settings.** The settings apply to every index that uses Hybrid.

### Related pages

- [Ranking methods](ranking-methods)
- [Index settings › Ranking](index-settings#ranking)
- [A/B tests](ab-tests)
- [Typed documents](typed-documents)
- [Configuration](configuration)
