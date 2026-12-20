---
title: Related items
parent: Developers
nav_order: 52
---

# Related items

Show the items related to one item, such as "More like this" under a product: a search whose results are the items closest to that item instead of the matches of a text. It is an ordinary search otherwise, so filters, facets, paging, access, the language, show-only conditions, hidden and pinned items, projectors and the results components all work as they do for text.

The C# files compile against the Suite (.NET 10, `ImplicitUsings` on, as in the `Microsoft.NET.Sdk.Web` template).

## Search from your own code

Set `SuiteSearchRequest.RelatedTo` to the item's `ItemGuid` (the Kentico item GUID the index stores for every document) and leave `Query` empty:

```csharp
using XperienceCommunity.Lucene.Suite.Search;

namespace MySite.Search;

public static class MoreLikeThis
{
    /// <summary>The four items most related to the item <paramref name="itemGuid"/>, in <paramref name="languageName"/>.</summary>
    public static async Task<IReadOnlyList<SuiteSearchHit>> FindAsync(ISuiteSearchService search, Guid itemGuid, string languageName,
        CancellationToken cancellationToken)
    {
        var response = await search.SearchAsync(new SuiteSearchRequest
        {
            IndexName = "Store",
            RelatedTo = itemGuid,
            LanguageName = languageName,
            PageSize = 4,
        }, cancellationToken);
        return response.Hits;
    }
}
```

**What you see when it worked:** hits that never include the item itself, best related first. An item with nothing related, or an item the index doesn't hold, gives no hits.

A request with both `RelatedTo` and query text, or with `RelatedTo` set to `Guid.Empty`, throws `ArgumentException`.

## Search from the endpoint

A [search endpoint](search-endpoint) takes `relatedTo` instead of `q`: `GET /api/search?relatedTo=8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b`. Filters, `page` and `lang` work as in a text search. The response is the usual one with `status` `ok`, `searchId` and `sequence` `null`, and every hit's `sr` `null` ([Search endpoint › Response](search-endpoint#response)). A type-ahead endpoint rejects `relatedTo` like any key it doesn't own, and a search page ignores it.

In the browser, `endpointUrl(endpoint, state, names, { relatedTo })` from the [JavaScript core](javascript) builds the URL; give it a state with an empty `q`.

## Show them on a page

- **In a view:** `<lucene-suite-related search="…">` renders the related items of the current page, or of the item in its `item` attribute, through the hit templates ([Server components › Related items](components#related-items)).
- **In the Page Builder:** the **Lucene Suite related items** widget renders the same list for the page it is on, or for the page chosen in its **Related to** ([Widgets › Page Builder widgets](widgets#page-builder-widgets)).

Both find a page by its web page item GUID, the `ItemGuid` Kentico Lucene indexes a page under, and neither is ever recorded. A search that shows only one content type ([Search endpoint › Show only](search-endpoint#show-only)) keeps the list to that type, for example products under a product.

In the example store, every product page ends with **Related tools** ([Example store scenarios › Related tools](example-store-scenarios#related-tools)). With embeddings from a local Ollama, the *Stillwater 12x18 Midi Lathe* gets four tools picked by meaning, none with *lathe* in its title:

![The Related tools section under the Stillwater 12x18 Midi Lathe in the example store: four product cards, Varigrind Jig, Talon 4-Jaw Scroll Chuck, Steady Rest and Grinder Platform, each with its brand, price and stock](assets/images/example-store/related-tools-desktop.png)

## How related items are picked

- **With embeddings.** When the item has a stored embedding ([Semantic search](semantic-search)), its related items are the documents whose embeddings are closest to it by cosine similarity: at most `LuceneSuite:Semantic:VectorCandidates` (default 50) at a similarity of at least `MinSimilarity` (default 0.5) ([Semantic search › Settings](semantic-search#settings)). Each scores its similarity. No embedding generator is called: the item's own stored embedding is compared.
- **Without an embedding.** Its related items are the documents that share its most distinctive words (Lucene's MoreLikeThis): for each of the index's searched fields (`LuceneSuite:SearchFields`, [Configuration](configuration)), up to 25 words of the item's stored value of that field, scored by how rare they are in the index and multiplied by the field's weight. A word counts even when it occurs once. A field that is not stored, such as a body with `Stored = false`, adds no words.
- **The item itself.** It is never among its related items, in any language.

The index's ranking method, typo tolerance, synonyms, stopwords, rule boosts and Did you mean don't apply. Rules whose conditions read the search text don't fire, as for a search without text; other rules (for example a contact group's hidden or pinned items) do.

## Who sees what

The item is looked up exactly as the results are filtered: with the visitor's access ([Secured content](secured-content)), the site's [access filters](custom-search-code#decide-what-visitors-may-see), the search's show-only conditions and the request's language. An item the visitor may not see, one outside the show-only conditions, one that exists only in another language and one that doesn't exist all give the same empty response, so the response never tells whether a hidden item exists, and its related items never show what it is about.

## Analytics

A related-items request is never recorded: it adds no search to [Search reports](search-reports) and logs no search activity, whatever `TrackAnalytics` says. Its response has no `SearchId` (`Guid.Empty`), so clicks on related items are not attributed to a search.

## Limits

- **Related items are picked before restrictions.** With embeddings, the `VectorCandidates` nearest documents are picked from the whole index, and access, filters, show-only conditions and hidden items remove some afterwards. A visitor who may see a small part of the index can get few related items, or none.
- **Words come from stored fields only.** Without embeddings, a searched field that is not stored contributes nothing; a document whose only searched text is in such a field has no related items.

### Related pages

- [Server components › Related items](components#related-items)
- [Widgets](widgets)
- [Semantic search](semantic-search)
- [Search endpoint](search-endpoint)
- [Custom search code](custom-search-code)
