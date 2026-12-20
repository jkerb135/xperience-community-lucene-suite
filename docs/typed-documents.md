---
title: Typed documents
parent: Developers
nav_order: 30
---

# Typed documents

Describe an index's fields once, as a class, and let the Suite build the Lucene document from it. Range filters, sorting and facets then work on those fields without hand-written `Field` code.

The [example store](example-store) uses this for its whole index: `HeartwoodDocument` holds products and journal articles in one class, and the storefront reads its hits with `Hits.Bind<HeartwoodDocument>()`.

## Declare a document class

Derive from `SuiteDocument` (namespace `XperienceCommunity.Lucene.Suite.Documents`). The class needs a public parameterless constructor, so search hits can be read back into it. Each public property that has a getter and a `set` or `init` accessor becomes one index field, named after the property.

The samples on this site use this document, for a store whose index holds products and articles:

```csharp
using XperienceCommunity.Lucene.Suite.Documents;

namespace MySite.Search;

/// <summary>One product or article in the Store index.</summary>
public sealed class StoreDocument : SuiteDocument
{
    /// <summary>The name of the product or the article's title.</summary>
    public string? Title { get; init; }

    /// <summary>The text to search; not stored, so hits cannot show it.</summary>
    [SuiteTextField(Stored = false)]
    public string? Body { get; init; }

    /// <summary>The text under the title of a hit; not searched.</summary>
    [SuiteStoredField]
    public string? Summary { get; init; }

    /// <summary>The URL of the image on a product card.</summary>
    [SuiteStoredField]
    public string? Image { get; init; }

    /// <summary>The part of the site: Shop or Journal.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Section { get; init; }

    /// <summary>Who may see the item: public or members.</summary>
    [SuiteKeywordField]
    public string? Audience { get; init; }

    /// <summary>The product number; empty on an article, like every property below.</summary>
    [SuiteKeywordField]
    public string? Sku { get; init; }

    /// <summary>The brand.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Brand { get; init; }

    /// <summary>The product category, such as Shoes.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Category { get; init; }

    /// <summary>The size.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Size { get; init; }

    /// <summary>The projects the product is for.</summary>
    [SuiteKeywordField(Facet = true)]
    public IReadOnlyList<string> Projects { get; init; } = [];

    /// <summary>The price.</summary>
    public decimal? Price { get; init; }

    /// <summary>Whether the product is in stock.</summary>
    public bool? InStock { get; init; }

    /// <summary>The day the product was released.</summary>
    public DateTime? Released { get; init; }

    /// <summary>The day the product was added to the store.</summary>
    public DateTime? AddedOn { get; init; }
}
```

Properties only some items have are nullable: a null value writes no field, so an article has no price instead of a price of 0.

These properties are left out:
- getter-only (computed) properties;
- properties marked `[SuiteIgnore]`;
- the properties `SuiteDocument` declares itself: the four fields Kentico adds (see [What Kentico adds](#what-kentico-adds)) and `Access`, who may see the document (see [Secured content](secured-content)).

### Field kinds

A property without a kind attribute gets its kind from its type:

| Property type | Default kind | Lucene field | Use it for |
|---|---|---|---|
| `string` | `Text` | `TextField` (analyzed) | Full-text search |
| `string[]`, `List<string>`, or an interface `string[]` implements (`IReadOnlyList<string>`, `IEnumerable<string>`, …) | `Keyword`, one value per item | `StringField` | Exact values, multi-valued facets |
| `bool` | `Keyword` | `StringField`: `true` or `false` | Exact filters |
| `Guid` | `Keyword` | `StringField`: lowercase, for example `8a3d5b9c-1e2f-4a6b-9c8d-7e6f5a4b3c2d` | Exact filters |
| `int` | `Number` | `Int32Field` | `SuiteFilter.IntRange`, sorting |
| `long` | `Number` | `Int64Field` | `SuiteFilter.LongRange`, sorting |
| `float` | `Number` | `SingleField` | `SuiteFilter.FloatRange`, sorting |
| `double`, `decimal` | `Number` | `DoubleField` | `SuiteFilter.DoubleRange`, sorting |
| `DateTime` | `Number` | `Int64Field`, UTC ticks | `SuiteFilter.LongRange` with `.Ticks`, sorting |

The nullable form of each value type works the same way; a null value writes no field. Other types (`DateTimeOffset`, nested objects, dictionaries, number collections, `HashSet<string>`) are rejected.

To choose the kind yourself, put one kind attribute on the property. Each takes the field name as an optional constructor argument (default: the property name; field names are case-sensitive) and only the options that make sense for its kind:

| Attribute | Kind | Options | Use it for |
|---|---|---|---|
| `[SuiteTextField]` | `Text` | `Stored`, `Display`, `Semantic` | Full-text search, word by word. A text field cannot be sorted on, and cannot be a list-of-values or show-only field, because an exact value never matches analyzed text. |
| `[SuiteKeywordField]` | `Keyword` | `Stored`, `Facet`, `Display` | Exact values (strings, string collections, `bool`, `Guid`): exact filters, sorting on single values and, with `Facet`, a list of values. |
| `[SuiteNumberField]` | `Number` | `Stored` | Numbers and `DateTime`: ranges and sorting. |
| `[SuiteStoredField]` | `StoredOnly` | `Display` | A value read back from hits only; not searchable, filterable or sortable. |

- `Stored` (default `true`) says whether search hits can read the value back. Set it to `false` for large bodies you only search.
- `Facet` (default `false`) also writes each value as a facet value of the dimension named like the field. Strings and string collections only; a string collection becomes a multi-valued dimension.
- `Display` (default `false`) lets searches created in the admin show the stored value to visitors as a result's title, link or summary ([Fields in the search editor](#fields-in-the-search-editor)). Stored strings and string collections only. It changes nothing in the index, so it needs a restart but no rebuild. Your own code reads every stored field whatever this flag says.
- `Semantic` (default `false`, text fields only) makes the value part of the text the document's embedding is generated from, for searching by meaning ([Semantic search › Mark the fields to embed](semantic-search#mark-the-fields-to-embed)). It takes effect only with `WriteAsync` and a rebuilt index.
- `[SuiteIgnore]` leaves the property out.

Things to know:
- **Keyword values are exact and case-sensitive.** `Hart` and `hart` are different values.
- **Sort only on a `Keyword` or `Number` field with one value.** A `Text` field sorts by an arbitrary word of the text, and a multi-valued field by an arbitrary value.
- **Size limit.** A `Keyword` or facet value longer than Lucene's 32,766-byte term limit makes that item fail to index; Kentico logs the error for that item.
- **`decimal` is indexed as a double.** Values with more than about 15 significant digits lose precision.
- **`DateTime` is stored as UTC ticks.** `DateTimeKind.Local` values are converted with the server's time zone. `Unspecified` values are taken as UTC, so convert dates you read as local time first.

## Write documents in your indexing strategy

Create one `SuiteDocumentWriter<T>` per document type, and use it in your Kentico indexing strategy:
- return `Write(document, item)` from `MapToLuceneDocumentOrNull`;
- return `CreateFacetsConfig()` from `FacetsConfigFactory`, so multi-valued facet dimensions are declared.

```csharp
public sealed class ProductIndexingStrategy : DefaultLuceneIndexingStrategy
{
    private readonly SuiteDocumentWriter<StoreDocument> writer = new();

    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    public override async Task<Document?> MapToLuceneDocumentOrNull(
        IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventWebPageItemModel page || await LoadProduct(page, cancellationToken) is not { } product)
        {
            return null;
        }

        return writer.Write(new StoreDocument
        {
            Title = product.Name,
            Body = product.Description,
            Section = "Shop",
            Brand = product.Brand,
            Price = product.Price,
            Released = product.Released,
            Projects = product.Projects,
        }, item);
    }
}
```

`LoadProduct` stands for your own retrieval (for example `IContentRetriever.RetrievePagesByGuids`). Set the document's other properties the same way; a property you leave out writes no field.

Keep the writer in an instance field, not a `static` one: if the class is invalid, a static field turns the error into a `TypeInitializationException` that makes the whole strategy unusable until the application restarts. Creating a writer is cheap; the class is checked once per process.

**Errors in the class.** The first `new SuiteDocumentWriter<T>()` checks the class. If it is not valid, it throws an `InvalidOperationException` that lists every problem by property:
- an unsupported type;
- a kind that does not fit the type;
- two kind attributes on one property;
- `Facet` on something other than a string;
- `Display` on something other than a stored string;
- two properties with one field name;
- a name Kentico reserves.

It throws the same error each time, so fix the class and restart the application.

**Fields the writer does not cover.** `Write` returns a normal Lucene `Document`, so add raw fields to it before returning it.

## Reindexing pages when linked content changes

When a page shows the fields of a reusable item it links to, such as a product page and its product, a change of that item does not reindex the page by itself: the index keeps the old text until the page is published again or the index is rebuilt. Tell Kentico which pages to reindex:

1. In your strategy, override `FindItemsToReindex` for reusable items and return the pages that link to the changed item. Here `ProductPage` is the page type, `ProductPageProduct` its field that links to the product, and `MyWebsite` the code name of the website channel:

   ```csharp
   using CMS.ContentEngine;
   using CMS.Websites;

   using Kentico.Xperience.Lucene.Core.Indexing;

   using MySite.Models; // the namespace of your generated page classes

   namespace MySite.Search;

   /// <summary>The strategy of the Store index; its mapping is shown above.</summary>
   /// <param name="executor">Finds the pages that link to a changed item.</param>
   public sealed class ProductIndexingStrategy(IContentQueryExecutor executor) : DefaultLuceneIndexingStrategy
   {
       private const string ChannelName = "MyWebsite";

       /// <summary>The product pages that link to a changed product, in the language of the change. Queries the database.</summary>
       /// <param name="changedItem">The reusable item that was published, unpublished or deleted.</param>
       /// <param name="context">The index being updated.</param>
       /// <param name="cancellationToken">Cancels the content query.</param>
       /// <returns>The pages the change affects; empty when none links to the item.</returns>
       public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(
           IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)
       {
           var query = new ContentItemQueryBuilder()
               .ForContentType(ProductPage.CONTENT_TYPE_NAME, type => type
                   .ForWebsite(ChannelName)
                   .Linking(nameof(ProductPage.ProductPageProduct), [changedItem.ItemID]))
               .InLanguage(changedItem.LanguageName);

           var pages = await executor.GetWebPageResult(query, row => row, new ContentQueryExecutionOptions { ForPreview = false }, cancellationToken);

           return pages.Select(page => new IndexEventWebPageItemModel(
               page.WebPageItemID, page.WebPageItemGUID, changedItem.LanguageName, ProductPage.CONTENT_TYPE_NAME, page.WebPageItemName,
               page.ContentItemIsSecured, page.ContentItemContentTypeID, page.ContentItemCommonDataContentLanguageID,
               ChannelName, page.WebPageItemTreePath, page.WebPageItemOrder)).ToList();
       }
   }
   ```

2. Build and start the site. In **Lucene Search**, open the index, choose the product's content type in **Included Reusable Content Types** and select **Save**. Kentico calls the method only for the types listed there.
3. Change a product's name and publish it. Search the new name in **Site search → Indexes → (index) → Query tester**: the page is found after a few seconds, without a rebuild.

When the item is unpublished or deleted, Kentico removes the returned pages from the index instead of indexing them again. That suits a product page, which has nothing to show without its product. For a page that keeps its own content, such as an article whose author was deleted, publish the page again or rebuild the index to bring it back.

Without the override, Kentico passes only the changed item itself to `MapToLuceneDocumentOrNull`. A strategy that returns `null` for it, like the one above, then changes nothing. The example store does this in `Indexing/HeartwoodIndexingStrategy.cs`.

## What Kentico adds

After your strategy returns the document, Kentico adds these stored, exact-match fields to every document:
- `ItemGuid`;
- `LanguageName`;
- `ContentTypeName`;
- `Url`, for pages, unless the document already has one.

The writer never writes `ItemGuid`, `LanguageName` or `ContentTypeName`, and validation rejects a property that maps to one of these names, to `Url`, or to `LuceneSuiteAccess`, the access field the writer adds to every document ([Secured content](secured-content)). To store your own URL instead of the page URL Kentico resolves, set `SuiteDocument.Url`.

## Count results per content type

Set `IncludeContentTypeFacet` on the writer to add a `ContentTypeName` facet value to every document:

```csharp
private readonly SuiteDocumentWriter<StoreDocument> writer = new() { IncludeContentTypeFacet = true };
```

The value is the content type of the item Kentico indexes. When a strategy indexes a page and copies in the fields of a linked item, the document counts as the page's type (for example `Shop.ProductPage`), not the linked item's.

The option is off by default because a search returns every facet dimension of the index. With it on, the query tester and the rule editor's facet pickers also list a `ContentTypeName` dimension of code names, and [scoped filters](registered-filters#show-only-the-filters-that-can-match) can hide when no result can match them.

## Reading typed hits

`Bind<T>()` reads search hits back into your class. Call it on `SuiteSearchResponse.Hits`; each result carries `Document` (your class) and `Hit` (the untyped hit: `Score`, `PinnedByRuleId` and every stored field as text).

```csharp
public sealed class ProductSearch(ISuiteSearchService search, ILogger<ProductSearch> logger)
{
    public async Task<IReadOnlyList<SuiteSearchHit<StoreDocument>>> FindAsync(string text, CancellationToken cancellationToken)
    {
        var response = await search.SearchAsync(new SuiteSearchRequest { IndexName = "Store", Query = text }, cancellationToken);

        return response.Hits.Bind<StoreDocument>(logger);
    }
}
```

What each property gets:
- `ItemGuid`, `ContentTypeName`, `LanguageName` and `Url` come from the fields Kentico adds. `ItemGuid` is `Guid.Empty` when the hit has none.
- Every stored field is converted back to its property type: numbers with the invariant culture, `DateTime` as UTC (`DateTimeKind.Utc`), `true`/`false` and GUIDs. A string collection gets every value, in stored order.
- A field with `Stored = false`, or one the document does not have, keeps the value your constructor gives the property.

**When an index holds several types**, filter the hits by content type before binding, so an article is not read as a product without a price:

```csharp
var products = response.Hits
    .Where(hit => hit.Fields.TryGetValue("ContentTypeName", out var type) && type[0] == "Shop.ProductPage")
    .Bind<StoreDocument>(logger);
```

**Values that do not convert.** A stored value that does not fit its property, for example text in a field you have since changed to `int`, leaves that property at its default; the rest of the hit and the other hits still bind. With a logger, each call logs one warning per field and type, with the number of failed values and the first item's GUID. Stored values are never logged. Without a logger, these failures are silent.

## Filter and sort by these fields

To let visitors filter and sort by your document's fields through request values, declare the filters on a search definition; see [Registered filters](registered-filters).

## Register the document for its indexing strategy

Searches set up in the admin need to know your fields: their kinds, and which filters each allows. Register your document class once for the indexing strategy that writes it:

```csharp
builder.Services.AddLuceneSuiteStrategyDocument<ProductIndexingStrategy, StoreDocument>();
```

Every index built with that strategy then uses the class, including indexes created later in Kentico's Lucene application. The example store registers `HeartwoodDocument` for `HeartwoodIndexingStrategy` in `Program.cs`.

- Call it before or after `AddLuceneSuite`.
- One document class per strategy. A second registration for the same strategy throws an `ArgumentException` naming the strategy. Two strategies may share one class.
- An invalid class throws the writer's `InvalidOperationException` ([Errors in the class](#write-documents-in-your-indexing-strategy)) when you register it.
- An index whose strategy has no registration gets text search with the default hit fields (`Title`, `Url`, no summary) only ([Indexes without a registered document](#indexes-without-a-registered-document)).

Besides your fields, the admin offers Kentico's `ContentTypeName` as an exact-value field. Each field shows its `[DisplayName]` (`System.ComponentModel`) when it has one, otherwise its property name split into words (`InStock` shows as "In stock").

### Fields in the search editor

The [search editor](searches#create-a-search) (**Site search → Indexes → (index) → Searches**) offers each field of the registered class only where its declaration allows it. To make a field available, give its property the type and attribute in the table, then restart the site and [rebuild the index](#rebuild-the-index-after-changing-the-class):

| Editor place | Fields it offers | Declare the property as |
|---|---|---|
| **Results**: **Title field**, **Link field**, **Summary field** | Stored text fields marked for display, plus Kentico's `Url` | A stored `string` or string collection with `Display = true`: `[SuiteTextField(Display = true)]`, `[SuiteKeywordField(Display = true)]` or `[SuiteStoredField(Display = true)]` |
| **Show only** | Exact string fields, plus Kentico's `ContentTypeName` | A `string` or string collection with `[SuiteKeywordField]` (a string collection needs no attribute) |
| **Filters for visitors**, kind **List of values** | Facet fields | A `string` or string collection with `[SuiteKeywordField(Facet = true)]` |
| **Filters for visitors**, kind **Range** | Number fields | An `int`, `long`, `float`, `double`, `decimal` or `DateTime` (no attribute, or `[SuiteNumberField]`) |
| **Filters for visitors**, kind **Yes/no** | Boolean fields | A `bool` (no attribute, or `[SuiteKeywordField]`) |
| **Sort** | Single-valued exact or number fields | A `string` with `[SuiteKeywordField]`, a `bool` or `Guid`, or any number or `DateTime` property; not a string collection |

The **Choose values** picker of **Show only** lists the values the index holds for the field; it reads only string fields that **Show only** or **List of values** accepts.

A text field (a plain `string` property) appears only in **Results**, and only with `[SuiteTextField(Display = true)]`: an exact value never matches analyzed text, and its sort order would be arbitrary. To filter, sort or restrict on a string, mark it `[SuiteKeywordField]`.

**Results show only what you mark.** Results reach anonymous visitors, so a stored field is offered there only when you set `Display = true` on it; a field without it (internal notes, the roles allowed to see an item) is never offered, and saving a search that uses it is refused with *(field) is not a text field this index's document definition shows to visitors; ask a developer to mark it for display.* under the field. `Url` is always offered and shown only as a safe link. A search saved before you removed the flag (or brought in by a deployment) is *Not served*: the same message appears above its form and under its result field, until someone picks another field.

`ContentTypeName` appears in **Show only**, never in **Results**, **Filters for visitors** or **Sort**: Kentico adds it to every document, but it is a code name, and the Suite's filter types only accept fields of your class.

**Range bounds.** A range filter's **Lowest** and **Highest** must fit the field: a whole number between -2147483648 and 2147483647 on an `int` field, and a whole number between -9223372036854775808 and 9223372036854775807 on a `long` field. On a `DateTime` field the editor takes dates, and the search stores them as UTC ticks: the first tick of the **Lowest** day and the last tick of the **Highest** day. Other number fields take any number, fractions included. A bound that does not fit is refused under it when saving, and leaves the filter out of a stored search (*Needs attention*).

**Renaming or removing a field** after searches use it leaves their rows pointing at a field that no longer exists. Each such row shows *(field) is no longer in this index's document definition. Choose another field or remove this row.* A filter or sort option with that problem is left out, and the search's status becomes *Needs attention*; a result field or show only condition stops the search, which becomes *Not served* ([Searches › Statuses](searches#statuses)).

### Indexes without a registered document

An index whose indexing strategy has no `AddLuceneSuiteStrategyDocument` registration still has searches, with text search and the default result fields only:

- **Title field** offers only `Title`, **Link field** only `Url`, and **Summary field** only *No summary*.
- **Show only**, **Filters for visitors** and **Sort** offer no rows. Each shows *Filters need this index's document definition. Ask a developer to register it for the (strategy) indexing strategy; text search and the result fields above work without it.*, with the strategy's type name in place of (strategy). For a stored search that still has show only conditions, the sample documents show *A sample with Show only conditions needs this index's document definition. Ask a developer to register it for the (strategy) indexing strategy.*

A stored search that has show only conditions or other result fields while its index is unregistered (for example after a registration was removed) is *Not served*, with *Needs this index's document definition; ask a developer to register it for the index's indexing strategy.* for show only, and *Needs this index's document definition to change; ask a developer to register it for the index's indexing strategy.* for a result field. Its filters and sort options are left out too, so a search that has only those is *Needs attention*.

To fix it, register the class for the strategy as shown at the top of this section and restart the site.

### Access filtering for searches created in the admin

Searches created in the admin run through the site-wide search service: the one `AddLuceneSuiteSearchService<T>` sets, or the Suite's own. A filter that lives only in a [search service for one endpoint](search-endpoint#a-search-service-for-one-endpoint), or in a code search's `ShowOnly`, does not apply to them, so an admin could build a search on the same index that shows anonymous visitors everything the site-wide service allows.

What a visitor may never see belongs in a [registered access filter](custom-search-code#decide-what-visitors-may-see), which every search of the index goes through, these included. When a narrowing filter lives in such a service, name it for the indexing strategy with `UseSearch<T>()`:

```csharp
public sealed class MembersOnlySearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
{
    protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
        request with { Filters = [.. request.Filters, SuiteFilter.Equal("Audience", "members")] };
}

builder.Services.AddLuceneSuiteStrategyDocument<ProductIndexingStrategy, StoreDocument>(o => o.UseSearch<MembersOnlySearch>());
```

- Every search created in the admin on an index built with that strategy runs through `MembersOnlySearch`, and so do its editor's **Sample results** and **Preview**, so admins see what visitors get. Searches are still recorded; Preview and the sample still record nothing.
- Searches declared in code keep their own service.
- `T` derives from `SuiteSearchService`; do not register it yourself. An abstract class throws an `ArgumentException` naming it when you register the document.
- One instance is created per stored search each time the stored searches are reloaded (after a change, or at least hourly), and one per sample or Preview in the editor. Keep its constructor cheap, and make the class thread-safe, reading per-request data through `IHttpContextAccessor`. If it implements `IDisposable` or `IAsyncDisposable`, the Suite disposes it: a stored search's instance once the search list is reloaded and the last request using the old list has completed (or when the application stops), an editor's instance right after its search.
- An instance that cannot be created (a missing dependency, or its constructor throws) leaves only that stored search out: it is logged with the search's name and the service's type, visitors of pages that use it get nothing, and every other search keeps serving. In the editor, the sample and Preview show their usual failure message.

Without `UseSearch`, put the filter in the site-wide service's `OnSearching` ([Custom search code › Customize the Suite's search](custom-search-code#customize-the-suites-search)), which every search goes through.

## Rebuild the index after changing the class

The writer changes only new writes, and `Bind<T>()` reads what the index holds. After you add, rename or retype a field, rebuild the index in the Kentico Lucene administration application, so every document has the new fields.
