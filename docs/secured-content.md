---
title: Secured content
parent: Developers
nav_order: 32
---

# Secured content

Pages and content items can require a signed-in member, or a member in certain member roles (**Membership access** in the page's or item's properties). Every document the Suite writes records who may see it, so a search can show each visitor only what Kentico would let them open.

## Index secured items

Kentico Lucene indexes secured pages and items only when this setting is on:

```json
{
  "CMSLuceneSearch": {
    "IncludeSecuredItems": true
  }
}
```

With the setting off (the default), Kentico leaves secured items out of the index when it rebuilds it and when they are published.

Turn it on once your indexing strategy sets each document's access ([below](#set-the-access-in-your-indexing-strategy)); every Suite search then shows each visitor only what they may see ([Who sees what](#who-sees-what)). Rebuild the index after turning it on, and after upgrading from a version without the access field.

### The index files hold secured text

The Suite filters what searches return, not what the index stores. With secured items indexed, the index files hold the text of secured pages and items (and, with [Searching PDF documents](documents-index), up to `MaxCharacters` of each secured file's text) in plain form, on every instance that keeps a copy under `App_Data`:

- Keep `App_Data` out of reach: never serve it, and give only the site's own account access to it and to its backups.
- A deleted or unpublished item's text stays in the index's segment files until Lucene merges them away. After an erasure request, rebuild the index so no copy of the text is left.

## Who sees what

Every search through the Suite's search service (the search endpoints, widgets, tag helpers and your own `ISuiteSearchService` calls) matches only documents whose access field allows the visitor:

| Visitor | Finds documents with |
| --- | --- |
| Anonymous | `public` |
| Signed-in member | `public`, `members` |
| Signed-in member in roles | `public`, `members`, and `role:<code name>` for each of their roles |

No visitor finds `none`. The filter binds everything the search returns: hits, the total, facet counts, pinned items (a pin to a document the visitor may not see is left out) and the Did you mean check.

- **Your access filter narrows it.** An `AccessFilter` set in `OnSearching` applies together with the Suite's filter, so it can hide more but never show a document the Suite's filter hides ([Custom search code › Filters, access filter and sort](custom-search-code#filters-access-filter-and-sort)). On a search it also limits the words typo tolerance and Did you mean use, even on an index without the access field. Suggestions and Did you mean asked on their own (`ISuiteSuggestions` and their endpoints) run no `OnSearching`, so your filter does not reach them; only the Suite's member filter does.
- **Page preview.** Kentico's preview, including a [shareable preview link](https://docs.kentico.com/documentation/developers-and-admins/configuration/shareable-preview-urls), sees public documents only. Kentico skips its own role checks for the previewed page, but a shareable link needs no sign-in, and Kentico offers no supported way for the site to tell an editor from anyone holding the link, so the search does not widen what it shows. To check what a member finds, sign in as that member on the live site, or use the query tester's [Assume visitor](rules-and-synonyms#assume-visitor).
- **The admin's searches** (the query tester, the search editor's preview, the pin and facet pickers' searches) see public documents only, since no member is signed in there. The query tester can [assume a member](rules-and-synonyms#assume-visitor) to see what that member would.
- **Renamed or deleted member roles.** Documents hold the role code names they required when they were indexed. After a role is renamed, its members do not find the documents indexed under the old name until those are indexed again, so rebuild the indexes that hold secured items after renaming a role. A role cannot take a code name that indexed documents still require: saving it fails with an error naming the index, because its members would otherwise find documents meant for the old role. Rebuild that index first.
- **An index built before the access field** has no access to filter by. While `IncludeSecuredItems` is off it holds no secured items, so its searches are not filtered. While the setting is on, its searches return nothing until it is rebuilt, and the first such search of each index logs a warning that names the index.

Logs never hold the member's name or roles.

## Suggestions and corrections

Words and past searches can reveal what a secured page says, so every surface that shows them follows the same access, on an index with the access field:

- **Typo tolerance** treats a word as spelled right only when a document the visitor may see contains it, and corrects only to such words. A visitor who types a word only hidden documents contain gets it corrected like any misspelling.
- **Did you mean**, on a search and on its own (`ISuiteSuggestions.DidYouMeanAsync` and the [did-you-mean endpoint](endpoints#did-you-mean-endpoint)), proposes a past search or corrected text only when every word it changes is in a document the visitor may see, and it finds more of those documents than the visitor's text.
- **Suggestions** (`SuggestAsync` and the [suggest endpoint](endpoints#suggestions-maplucenesuitesuggestionspattern--lucenesuitesuggest)) offer a past or curated search only when every one of its words is in a document the visitor may see and it finds such a document. A curated suggestion for a members-only page shows to its members only.
- **Caching.** The suggest and did-you-mean endpoint answers a signed-in user or Kentico's preview with `Cache-Control: private, no-store`. Anonymous answers are the same for every anonymous visitor and keep the public `max-age`.

Corrections are ranked by the documents the visitor may see: of two visible corrections, the one in more of those documents wins. An index without the access field, while secured items are not indexed, uses every word and search as before.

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

## Secured documents and their files

A reusable item's access is its own, so a strategy that indexes reusable items sets `Access = SuiteAccess.Of(item)` as it does for pages. When the item holds a file, a hit may link to the file's asset URL: Kentico checks the item's membership access before it serves the asset, so a visitor who is not signed in gets 401 and a member without a required role gets 403. [Searching PDF documents](documents-index) indexes such files with their text.

## Subpages when access changes

When an editor changes a page's membership access and applies it to the page's subpages too, Kentico saves the access of each subpage on its own and raises an access change for each one. Kentico Lucene re-indexes every page whose access changed, or removes it from the index when it became secured and `IncludeSecuredItems` is off. Your strategy needs no code for this. Subpages whose access did not change keep their documents, since a page's access is its own.

## In the example store

Heartwood turns `CMSLuceneSearch:IncludeSecuredItems` on in `appsettings.json`. Its "Popular searches" list (`Features/Search/PopularSearchesViewComponent.cs`) keeps only searches the Suite would suggest to the visitor, so it caches the anonymous list for an hour and reads a signed-in visitor's list for them. `Indexing/HeartwoodIndexingStrategy.cs` retrieves pages with secured items included, sets each document's access from its page, and leaves a secured product and secured images out of the page's document (a product page whose product is secured is indexed with its listing card text only, and skipped when the card has no title). While `CMSLuceneSearch:IncludeSecuredItems` is off, it writes no document for a secured page.

The [intranet example](example-store#intranet-example) signs members in and shows how one search answers differently for members with different member roles.
