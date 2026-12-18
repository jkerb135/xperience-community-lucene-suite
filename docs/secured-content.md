---
title: Secured content
parent: Developers
nav_order: 32
---

# Secured content

Pages and content items can require a signed-in member, or a member in certain member roles (**Membership access** in the page's or item's properties). Every document the Suite writes records who may see it, so a search can show each visitor only what Kentico would let them open.

## Keep secured items off until searches filter by access

Kentico Lucene indexes secured pages and items only when this setting is on:

```json
{
  "CMSLuceneSearch": {
    "IncludeSecuredItems": true
  }
}
```

With the setting off (the default), Kentico leaves secured items out of the index when it rebuilds it and when they are published.

Searches do not filter by access by themselves. Turn the setting on only when every search on the index applies an access filter built from the access field, for example an `AccessFilter` set in the site-wide search service's `OnSearching` ([Custom search code › Filters, access filter and sort](custom-search-code#filters-access-filter-and-sort)). Otherwise anyone can find the text of secured pages.

## The access field

`SuiteDocumentWriter<T>` adds the keyword field `LuceneSuiteAccess` (`SuiteAccess.FieldName`) to every document. It is not stored, so hits never show it. Its values:

| Value | Who may see the document |
| --- | --- |
| `public` | Everyone |
| `members` | Any signed-in member |
| `role:<code name>` | Signed-in members in that member role; a page secured to several roles gets one value per role, and a member needs any one of them |
| `none` | Nobody |

Role code names are written exactly as Kentico stores them, matched case-sensitively.

No document class can declare a field named `LuceneSuiteAccess`; validation rejects it like the fields Kentico adds ([Typed documents › What Kentico adds](typed-documents#what-kentico-adds)). The field is not offered in the search editor.

## Set the access in your indexing strategy

A page document's access follows Kentico's page check: it is the page's own **Membership access**.
- Not secured: `public`.
- Secured without member roles: `members`.
- Secured with member roles: `role:<code name>` for each listed role, and not `members`, since Kentico lets in only members of a listed role.

Retrieve pages with secured items included, so their access is known, and set `SuiteDocument.Access` from the page:

```csharp
var page = (await contentRetriever.RetrievePagesByGuids<ArticlePage>(
    [item.ItemGuid],
    new RetrievePagesParameters { LanguageName = item.LanguageName, IncludeSecuredItems = true },
    RetrievePagesQueryParameters.Default,
    RetrievalCacheSettings.CacheDisabled)).FirstOrDefault();

return page is null ? null : writer.Write(new StoreDocument
{
    Access = SuiteAccess.Of(page),
    Title = page.ArticleTitle,
    Body = page.ArticleBody,
}, item);
```

- `SuiteAccess.Of(item)` reads `ContentItemIsSecured` and `ContentItemRequiredMemberRoleNames` from a retrieved page or content item. `SuiteAccess.Of(isSecured, roleNames)` takes the two values directly.
- `SuiteAccess.Public`, `Members`, `Nobody` and `Roles(roleNames)` build an access value yourself. `Roles` with no role names left is `Nobody`.
- When a document has no `Access`, the writer writes `public` for an item that is not secured. A secured item without `Access`, or with `Public`, is written as `none`, so it is never found. Set the writer's `Logger` to be told: the first such item of each document type is logged as a warning with its item GUID and the document type, never its text.

## Leave secured linked items out of the page

Kentico checks a secured linked item, such as a reusable product shown on a product page, separately from the page: a visitor who may open the page but not the item sees the page without it. A page document holds only the page's access, so it must not hold the item's text either.

Skip linked items for which `SuiteAccess.IsSecured(item)` is true when you build the document's text. It is also true for an item whose system fields were not loaded, since its access is then unknown.

```csharp
var product = page.ProductPageProduct?.FirstOrDefault(product => !SuiteAccess.IsSecured(product));
```

A member who may see such an item does not find the page by the item's text; they find it by the page's own text.

## Re-index subpages when access changes

When an editor changes a page's membership access, Kentico re-indexes only that page, even when the editor applies the access to its subpages too. Return the subpages from your strategy's `FindItemsToReindex` for pages:

```csharp
public sealed class StoreIndexingStrategy(IContentQueryExecutor executor, IOptions<LuceneSearchOptions> searchOptions)
    : DefaultLuceneIndexingStrategy
{
    public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem) =>
        await SuiteAccessReindex.Descendants(executor, changedItem, searchOptions.Value);
}
```

`SuiteAccessReindex.Descendants` returns the changed page, then every published page under it in the same website channel and language, secured pages included.
- When the page became secured and `IncludeSecuredItems` is off, Kentico removes every returned page from the index. Only the secured subpages are returned then, so subpages that are still public stay searchable.
- A page that is no longer published (unpublished or deleted) returns just itself, so its published subpages stay in the index.
- Kentico calls `FindItemsToReindex` on every publish, not only on access changes, so publishing a page re-indexes all pages under it. Each returned page goes through your `MapToLuceneDocumentOrNull`: return null for pages your index does not hold.

## In the example store

`Indexing/HeartwoodIndexingStrategy.cs` retrieves pages with secured items included, sets each document's access from its page, leaves a secured product and secured images out of the page's document (a product page whose product is secured is indexed with its listing card text only, and skipped when the card has no title), and re-indexes subpages with `SuiteAccessReindex.Descendants`. While `CMSLuceneSearch:IncludeSecuredItems` is off, it writes no document for a secured page.
