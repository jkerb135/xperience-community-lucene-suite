---
title: Ranking methods
parent: Developers
nav_order: 48
---

# Ranking methods

Give marketers another way of ordering results, which they can compare with the standard ranking in an [A/B test](ab-tests) and then set for the whole index. A ranking method receives the query the Suite built for a search and returns the query that scores it. The sample is the example store's *Titles first*, in `examples/LuceneSuite/Features/Search/Ranking/TitleFirstRankingMethod.cs`.

See it in the example store: [Example store scenarios › An A/B test of a ranking method](example-store-scenarios#an-ab-test-of-a-ranking-method).

The C# file compiles against the Suite, `Kentico.Xperience.Admin` and `Kentico.Xperience.Lucene.Core` (.NET 10, `ImplicitUsings` on).

## Write a ranking method

```csharp
using Heartwood.Features.Search.Ranking;

using Kentico.Xperience.Admin.Base;

using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Ranking;

[assembly: RegisterRankingMethod<TitleFirstRankingMethod>(TitleFirstRankingMethod.Identifier, "{$heartwood.ranking.titlefirst.name$}",
    Description = "{$heartwood.ranking.titlefirst.description$}", IconName = Icons.ArrowUp)]

namespace Heartwood.Features.Search.Ranking;

public sealed class TitleFirstRankingMethod : RankingMethod
{
    public const string Identifier = "Heartwood.TitleFirst";

    public const string TitleField = "Title";

    private const float TitleBoost = 10f;

    public override Query Rank(RankingContext context, CancellationToken cancellationToken)
    {
        var title = new BooleanQuery { Boost = TitleBoost };

        // Analyze the text the way the index analyzed the title, so its words match the indexed terms.
        using (var stream = context.Analyzer.GetTokenStream(TitleField, context.Query))
        {
            var term = stream.AddAttribute<ICharTermAttribute>();
            stream.Reset();
            while (stream.IncrementToken())
            {
                title.Add(new TermQuery(new Term(TitleField, term.ToString())), Occur.SHOULD);
            }

            stream.End();
        }

        // The standard query stays required: the method reorders the standard results and never adds or drops one.
        return title.Clauses.Count == 0 ? context.DefaultQuery : new BooleanQuery
        {
            { context.DefaultQuery, Occur.MUST },
            { title, Occur.SHOULD },
        };
    }
}
```

The method keeps the standard query as a required clause and adds a bonus of weight 10 for each of the visitor's words found in the `Title` field, so a result whose title matches ranks above a result that matches only in its text. A browse search, without text, keeps the standard ranking.

**What you see when it worked:** in the admin, a test variant's **Ranking method** list ([A/B tests › Create a test](ab-tests#create-a-test)) and the index's **Ranking method** on Index settings ([Index settings › Ranking](index-settings#ranking)) offer *Titles first* after **Standard ranking**, with its description. In the query tester, **View as variant** on a variant with *Titles first* shows the variant's column ordering title matches first.

## Register the method

Register each method with an assembly attribute, as at the top of the sample:

| Argument | Meaning |
|---|---|
| `TMethod` | A concrete class derived from `RankingMethod` |
| `identifier` | Stored in every test variant and index setting that uses the method, at most 200 characters. Unique ignoring case. Prefix it with your company or site, such as `Heartwood.TitleFirst`; `LuceneSuite.Standard` is the standard ranking and `LuceneSuite.Hybrid` the built-in [Hybrid](semantic-search) method. Never change it once tests or index settings use it: they keep the old identifier ([Methods that are no longer registered](#methods-that-are-no-longer-registered)). |
| `displayName` | The name marketers see in the **Ranking method** lists: plain text or a localization expression such as `{$heartwood.ranking.titlefirst.name$}`, set up as for rule types ([Rules in code › Name the types in the admin's language](rules-in-code#name-the-types-in-the-admins-language)) |
| `Description` | Optional. The line under the name in the list; plain text or a localization expression |
| `IconName` | Optional. An admin icon, such as a `Kentico.Xperience.Admin.Base.Icons` constant (`Icons.ArrowUp`) |

The Suite reads the attributes of Kentico's discoverable assemblies, so the assembly that holds them needs `[assembly: AssemblyDiscoverable]` (namespace `CMS`). The class needs no registration of its own in `Program.cs`: `AddLuceneSuite` does the rest. The lists show **Standard ranking** first and the registered methods after it, sorted by name.

A mistake in the registrations stops the Suite from reading any of them. The first use of the registrations, the **Ranking method** list on Index settings or in a test, or a search with a method other than the standard one, then meets an `InvalidOperationException` that lists every mistake after *Ranking method registrations are not valid:*:

- a registered class is abstract;
- an identifier is empty;
- an identifier is registered for two classes;
- a class is registered twice.

The admin pages that list the methods fail with that exception; searches catch it and use the standard ranking, as for any [failing method](#failures-fall-back-to-the-standard-ranking).

## The contract

`RankingMethod.Rank(RankingContext context, CancellationToken cancellationToken)` returns the `Query` that scores the search. Return `context.DefaultQuery` to keep the standard ranking.

| `RankingContext` member | What it holds |
|---|---|
| `IndexName` | The searched index |
| `Query` | The visitor's text as typed; empty for a browse search |
| `DefaultQuery` | The standard ranking's query: the text with its synonym and typo variants and the fired rules' boosts, with the variant's index settings when a test variant changes them |
| `FieldWeights` | The searched fields and their weights for this search (the variant's when it changes them), highest priority first |
| `Analyzer` | The index's analyzer, to analyze text the way the index was |
| `Reader` | Reader of the searched index, for term statistics. Do not dispose it. |
| `QueryEmbedding` | The search text's embedding, scaled to unit length, when the method overrides `UsesQueryEmbedding` to return `true` and the search could embed it; otherwise null ([Semantic search](semantic-search#how-hybrid-ranks)) |

- **Privacy.** `Query` is what the visitor typed, so it may hold personal data. Don't log it, store it or send it off the site (for example to an external embedding or AI service) unless your site's consent basis covers that. To rank by meaning, override `UsesQueryEmbedding` to return `true` and read `QueryEmbedding`: the Suite then embeds the text with the site's registered generator, with email addresses and long numbers masked ([Semantic search › Privacy](semantic-search#privacy)).
- **What still applies.** Pins, hidden items, filters and [access filters](custom-search-code#decide-what-visitors-may-see) are applied to the query you return, so a method changes scores but can't show what they exclude, and pinned items keep their positions.
- **Lifetime.** An instance is created through dependency injection, in its own scope, for each search that uses the method, so constructor dependencies are injected. A dependency that is not registered makes the search fall back to the standard ranking.
- **Speed.** `Rank` runs synchronously on every search of the variant or index, with no time budget. Keep it read-only and fast. `cancellationToken` is canceled when the visitor's request is aborted.
- **Which method a search uses.** A test variant's ranking method wins over the index's **Ranking method**; without either, the search uses the standard ranking. The method also ranks the plain search the Suite runs again when rules, synonyms, stopwords or typo tolerance fail ([Rules and synonyms › Caching and failures](rules-and-synonyms#caching-and-failures)).

## Failures fall back to the standard ranking

When a method throws, returns null, can't be created or is not registered, that search uses `DefaultQuery` instead, and a warning is logged at most once a minute. The warning names the index and the method's identifier, never the query text:

- for a test variant's method: *Lucene Suite could not rank a search on index … with the A/B test ranking method …; it ran with the standard ranking and does not count toward the test*. The search is left out of the test's results, so a failing method can't make its variant look like the control.
- for the index's method: *Lucene Suite could not rank a search on index … with the index's ranking method …; it ran with the standard ranking*. Every variant of a running test is affected alike.

In the query tester, a variant's search that fell back shows *Variant B's ranking method failed, so this search used the standard ranking.*

## Methods that are no longer registered

When a method's registration is removed, or its identifier changes, the variants and index settings that use it keep the identifier as stored:

- **Searches** use the standard ranking, with the warning above; a test variant's searches are not counted.
- **Index settings** lists the method as *(identifier) (not registered)* with *(identifier) is not registered with RegisterRankingMethod.* under it, and refuses to save it. Choose another method, or register the method again.
- **A/B tests**: a Draft with the method can't be saved or started (*This ranking method is not registered on the site. Choose another, or ask a developer to register (identifier).*), the results of a running or stopped test warn that the variant's searches aren't counted, and applying the variant fails without changing anything.

Registering the method again under the same identifier brings them back.

### Related pages

- [A/B tests](ab-tests)
- [Index settings › Ranking](index-settings#ranking)
- [Rules in code](rules-in-code)
- [Custom search code](custom-search-code)
- [Semantic search](semantic-search)
- [Search endpoint › The A/B test variant cookie](search-endpoint#the-ab-test-variant-cookie)
