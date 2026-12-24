---
title: Getting started
parent: Developers
nav_order: 10
---

# Getting started

Add search rules, synonyms, analytics, suggestions and ready-made search widgets to a site that already uses [Kentico.Xperience.Lucene](https://github.com/Kentico/xperience-by-kentico-lucene). The Suite searches the Kentico Lucene indexes you already have; it does not index anything itself.

## Prerequisites

| Requirement | Version the Suite is built against |
|---|---|
| .NET | 10 (`net10.0`) |
| Xperience by Kentico (`Kentico.Xperience.WebApp`, `Kentico.Xperience.Admin`, `Kentico.Xperience.Core`) | 32.0.2 |
| Kentico Lucene (`Kentico.Xperience.Lucene.Core`, `Kentico.Xperience.Lucene.Admin`) | 16.0.1 |

Kentico's customer data platform (preview) is supported with search activities turned off; see [Search activities](activities#customer-data-platform-preview) for what works under it. The Suite follows Kentico's own switch, `CustomerDataPlatformOptions.Enabled`, which the host turns on by calling `features.UseCustomerDataPlatform()` in `AddKentico` and `builder.Services.AddCustomerDataPlatform()`. There is no Suite setting for it. With it on, the application log (`ILogger`) records one *Information* entry at each start naming the activity types that were not installed.

You need at least one Kentico Lucene index with an indexing strategy; this page [writes a strategy](#a-minimal-indexing-strategy) and [creates an index](#create-the-index). The Suite reads documents through `ItemGuid` (which Kentico Lucene stores on every document) and, for the widgets, the `Url` field.

## Packages

| Package | Install into | Adds |
|---|---|---|
| `XperienceCommunity.Lucene.Suite` | the live site | `ISuiteSearchService`, rules, synonyms, analytics capture and rollup, `ISearchInteractionLogger`, `ISearchEventRecorder`, `ISuiteSuggestions`, contact activities |
| `XperienceCommunity.Lucene.Suite.Widgets` | the live site | Search box, results, filters and related items as tag helpers and Page Builder widgets over a declared search; the search, events and suggest endpoints; JS/CSS assets |
| `XperienceCommunity.Lucene.Suite.Admin` | the project that hosts the administration | The **Site search** application: search reports, query tester, rules, synonyms, stopwords, blocked suggestions, index settings and searches |

Widgets and Admin both depend on the core package. The packages are in preview, so `dotnet add package` finds them only with `--prerelease`.

```bash
dotnet add package XperienceCommunity.Lucene.Suite --prerelease
dotnet add package XperienceCommunity.Lucene.Suite.Widgets --prerelease
dotnet add package XperienceCommunity.Lucene.Suite.Admin --prerelease
```

## Register the services

In `Program.cs`, register Kentico Lucene first, then the Suite, then the Widgets:

```csharp
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Web.Mvc;

using MySite.Models; // the namespace of your generated page classes
using MySite.Search;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Widgets;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features =>
{
    // Without ContentTypeNames, no content type can use Page Builder.
    features.UsePageBuilder(new PageBuilderOptions { ContentTypeNames = [ArticlePage.CONTENT_TYPE_NAME] });
    features.UseWebPageRouting();
});
builder.Services.AddControllersWithViews();

// 1. Kentico Lucene: your indexing strategy.
builder.Services.AddKenticoLucene(lucene => lucene.RegisterStrategy<SiteSearchIndexingStrategy>(SiteSearchIndexingStrategy.StrategyName), builder.Configuration);

// 2. Lucene Suite core: which fields of the index the query text is matched against, and their boosts.
builder.Services.AddLuceneSuite(options => options.SearchFields["SiteSearch"] = new()
{
    ["Title"] = 3f,
    ["Body"] = 1f,
});

// 3. Widgets: components, Page Builder widgets, events and suggest endpoints.
builder.Services.AddLuceneSuiteWidgets(options => options.SuggestionIndexes = ["SiteSearch"]);

var app = builder.Build();

app.InitKentico();
app.UseStaticFiles();
app.UseCookiePolicy();
app.UseAuthentication();
app.UseKentico();
app.UseAuthorization();

app.Kentico().MapRoutes();
app.MapLuceneSuiteEvents();       // POST /lucenesuite/events, GET /lucenesuite/events/settings
app.MapLuceneSuiteSuggestions();  // GET /lucenesuite/suggest?index=SiteSearch&q=...
app.MapControllers();

app.Run();
```

The C# files compile against the Suite (.NET 10, `ImplicitUsings` on, as in the `Microsoft.NET.Sdk.Web` template). `ArticlePage` stands for one of your page content types: the class [Kentico's code generator](https://docs.kentico.com/documentation/developers-and-admins/api/generate-code-files-for-system-objects) writes for it.

**Page Builder needs the content types listed.** `ContentTypeNames` names the page types that can use Page Builder; without it, none can, and the Suite's [Page Builder widgets](widgets#page-builder-widgets) have no page to go on. List every type that should hold them.

| Call | Package | What it does |
|---|---|---|
| `AddLuceneSuite(Action<SuiteSearchOptions>? configure = null)` | core | Registers every core service. Binds options from the `LuceneSuite` configuration section, then applies `configure`, then validates them on start. |
| `AddLuceneSuiteWidgets(Action<SuiteWidgetsOptions>? configure = null)` | Widgets | Registers the services behind the components and endpoints. Throws `InvalidOperationException` when `AddLuceneSuite` has not been called first. |
| `MapLuceneSuiteEvents(string pattern = "/lucenesuite/events")` | Widgets | Maps the click/conversion beacon and the client settings. Without it, the results component sends no click beacons (links still carry `sr=`). |
| `MapLuceneSuiteSuggestions(string pattern = "/lucenesuite/suggest")` | Widgets | Maps the suggest endpoint. Without it, the search box shows no suggestions. |

The Admin package needs no registration: its module and pages are discovered when the assembly is referenced. The NuGet package embeds the admin client; a Debug build of a project reference does not, see [Referencing the Admin project](#referencing-the-admin-project).

### Referencing the Admin project

A `ProjectReference` to `src/XperienceCommunity.Lucene.Suite.Admin/XperienceCommunity.Lucene.Suite.Admin.csproj` (instead of the NuGet package) embeds the admin client in every build configuration except `Debug`. Those builds need Node.js: they run `npm ci --ignore-scripts` and `npm run build` in `src/XperienceCommunity.Lucene.Suite.Admin/Client`. A `Debug` build embeds nothing, and the admin loads the client in Kentico's Proxy mode from a webpack dev server on port 3011. A `ProjectReference` to the Widgets project needs Node.js in the same configurations ([Contributing setup › Change a script or the stylesheet](Contributing-Setup#change-a-script-or-the-stylesheet)).

To run the admin from a `Debug` build:

1. In the site's `appsettings.Development.json`, add the module under `CMSAdminClientModuleSettings`:

   ```json
   "CMSAdminClientModuleSettings": {
     "xperience-community-lucene-suite": {
       "Mode": "Proxy",
       "Port": 3011
     }
   }
   ```

2. In `src/XperienceCommunity.Lucene.Suite.Admin/Client`, run `npm ci --ignore-scripts` once, then `npm start`, and leave it running.
3. Start the site.

**What you see when it worked:** the **Site search** application opens in the administration. Without the dev server, or without the setting, its pages do not load.

To skip the dev server, build in `Release` (`dotnet build -c Release`), which embeds the client. Kentico describes both modes in [Kentico: Prepare your environment for admin development](https://docs.kentico.com/documentation/developers-and-admins/customization/extend-the-administration-interface/prepare-your-environment-for-admin-development).

### Search fields are required

`SearchFields` tells the default query builder which index fields the query text is matched against, and their boosts. Field weights saved for an index in its Index settings replace this entry for that index (see [Per-index settings](configuration#per-index-settings)). A search with query text on an index that has neither throws:

```
System.InvalidOperationException: No search fields are configured for index 'SiteSearch'. Save field weights in Index settings in the admin, or set LuceneSuite:SearchFields["SiteSearch"] (for example in AddLuceneSuite's options).
```

A search declared with `AddLuceneSuiteSearch` or mapped with `MapLuceneSuiteSearch` over such an index fails at startup instead, with the same message (for a declared search, in an `OptionsValidationException` naming the search). A site that registers its own `ISearchQueryFactory` chooses the fields itself and is not checked.

Searches without query text (browse) work without it. Index names are case-insensitive. You can set the fields in `appsettings.json` instead of code; see [Configuration](configuration).

## A minimal indexing strategy

`Search/SiteSearchIndexingStrategy.cs`, a small Kentico Lucene strategy built on a [typed document](typed-documents). It indexes one page type, here a generated `ArticlePage` class with the fields `ArticleTitle` and `ArticleText`; use your own page class and fields:

```csharp
using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using MySite.Models; // the namespace of your generated page classes

using XperienceCommunity.Lucene.Suite.Documents;

namespace MySite.Search;

/// <summary>One document of the SiteSearch index.</summary>
public sealed class SiteSearchDocument : SuiteDocument
{
    public string? Title { get; init; }

    [SuiteTextField(Stored = false)]
    public string? Body { get; init; }

    [SuiteKeywordField(Facet = true)]
    public string? ContentType { get; init; }
}

public sealed class SiteSearchIndexingStrategy(IContentRetriever contentRetriever) : DefaultLuceneIndexingStrategy
{
    public const string StrategyName = "SiteSearch";

    private readonly SuiteDocumentWriter<SiteSearchDocument> writer = new();

    // Required for facets: Kentico's default returns null, and then the index has no facets and every facet filter is rejected.
    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    public override async Task<Document?> MapToLuceneDocumentOrNull(
        IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventWebPageItemModel { ContentTypeName: ArticlePage.CONTENT_TYPE_NAME } page)
        {
            return null;
        }

        // The strategy runs without an HTTP request, so channel, language and preview are passed explicitly.
        var articles = await contentRetriever.RetrievePagesByGuids<ArticlePage>(
            [page.ItemGuid],
            new RetrievePagesParameters { ChannelName = page.WebsiteChannelName, LanguageName = page.LanguageName, IsForPreview = false },
            RetrievePagesQueryParameters.Default,
            RetrievalCacheSettings.CacheDisabled,
            cancellationToken);

        return articles.FirstOrDefault() is { } article
            ? writer.Write(new SiteSearchDocument { Title = article.ArticleTitle, Body = article.ArticleText, ContentType = page.ContentTypeName }, item)
            : null;
    }
}
```

- **`Body` holds the page's real text.** It is what `SearchFields` weights 1, so index every text the page should be found by, not only its name.
- **`FacetsConfigFactory` must return a configuration** for the `ContentType` facet to work. `SuiteDocumentWriter<T>.CreateFacetsConfig()` returns one with every multi-valued facet of the document declared; see [Typed documents › Write documents in your indexing strategy](typed-documents#write-documents-in-your-indexing-strategy).
- **Kentico adds `Url`** (a `~/` path) to page documents, and `ItemGuid`, `LanguageName` and `ContentTypeName` to every document; see [Typed documents › What Kentico adds](typed-documents#what-kentico-adds).

## Create the index

1. Build and start the site, sign in to the administration and open the **Lucene Search** application (category **Development**). It opens on **List of registered Lucene indices**. Select **Create**.
2. Fill in the form, from top to bottom:

   | Field | Value |
   |---|---|
   | **Index Name** | `SiteSearch`, the name the code uses in `SearchFields` and `SuggestionIndexes` |
   | **Website Channel** | Select **Add new website channel configuration** and choose your channel in **Select website channel**. Under **Path**, select **Add new path**, type `/%` (the whole channel) in **Included Path**, choose your article page type in **Included content types**, then select **Save Path** and **Save website channel configuration** |
   | **Included Reusable Content Types** | Leave empty. Choose types here only when the strategy [reindexes pages when linked content changes](typed-documents#reindexing-pages-when-linked-content-changes) |
   | **Indexed Languages** | Every language the site shows |
   | **Use language fallbacks** | Leave selected. With every language of the site listed, it changes nothing; on an index of only some languages, see [Localization › Pages without a translation](localization#pages-without-a-translation) |
   | **Indexing Strategy** | `SiteSearch`, the name given to `RegisterStrategy` |
   | **Lucene Analyzer** | **Standard** (Lucene's `StandardAnalyzer`), which `AddKenticoLucene` offers unless the code turns it off |
   | **Rebuild Hook** | Leave empty |

   List every language of the site: Kentico does not index pages in a language that is missing here. On an index with several languages, a page in a missing language shows results in every language, and the Suite logs a warning ([Localization › Where the language comes from](localization#where-the-language-comes-from)).
3. Select **Save**, go back to the list and select **Rebuild** in the row of `SiteSearch`. Kentico answers *Indexing in progress* and indexes in the background.
4. Reload the list. **Entries** is the number of indexed documents: one for every published article page, in each of its indexed languages. Pages that require sign-in are left out.
5. **Site search → Indexes → SiteSearch → Query tester**: type a word from an article to check the results.

If **Entries** stays 0, check that the path row names the article page type and that the **Event log** application has no errors from the indexing.

## Show the search on a page

Declare a search on the index once, and place the Suite's [server components](components) on a page. The result is `/search`, with a search box, a content type filter, a result count, the hits and page links.

1. Add `Search/SiteSearches.cs`. The definition names the index and the filters visitors get; the filter `type` reads the `ContentType` facet of `SiteSearchDocument`:

   ```csharp
   using XperienceCommunity.Lucene.Suite.Filters;

   namespace MySite.Search;

   /// <summary>The searches of the site.</summary>
   public static class SiteSearches
   {
       /// <summary>The SiteSearch index with a filter on the content type.</summary>
       public static readonly SuiteSearchDefinition<SiteSearchDocument> Site = SuiteSearchDefinition<SiteSearchDocument>.Create("SiteSearch", b => b
           .Filter<FacetFilter>("type", d => d.ContentType)
           .Label("type", "Content type"));
   }
   ```

2. In `Program.cs`, after `AddLuceneSuiteWidgets`, declare the search under the name `Site`:

   ```csharp
   // 4. The search of the /search page. SearchOnEmptyQuery lists every document until the visitor types.
   builder.Services.AddLuceneSuiteSearch("Site", SiteSearches.Site, options => options.SearchOnEmptyQuery = true);
   ```

   `SearchOnEmptyQuery` is off by default: `/search` then shows only the search box until the visitor searches.
3. In `Views/_ViewImports.cshtml`, make the Suite's tag helpers available. Without this line Razor writes the tags as plain HTML, without an error:

   ```cshtml
   @addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets
   ```

4. Add `Controllers/SearchController.cs`:

   ```csharp
   using Microsoft.AspNetCore.Mvc;

   namespace MySite.Controllers;

   /// <summary>The search page; its view's components read the search from the URL.</summary>
   public sealed class SearchController : Controller
   {
       /// <summary>GET /search?q=&amp;type=&amp;page=</summary>
       [HttpGet("/search")]
       public IActionResult Index() => View();
   }
   ```

5. Add `Views/Search/Index.cshtml`. Every component names the same search, so the page runs and records one search:

   ```cshtml
   <h1>Search</h1>
   <lucene-suite-search-box search="Site" action="/search" placeholder="Search the site" />
   <lucene-suite-filters search="Site" />
   <lucene-suite-did-you-mean search="Site" />
   <lucene-suite-stats search="Site" />
   <lucene-suite-hits search="Site" />
   <lucene-suite-pagination search="Site" />
   ```

6. Start the site and open:

   | URL | What you see |
   |---|---|
   | `/search` | The number of results, such as "12 results", and the first 10 documents, each a link with the article's title. Page links follow when there are more than 10 |
   | `/search?q=` and a word from an article | The articles that hold the word, and "for" with the word after the count |
   | `/search`, then the value under **Content type** | The URL gains `type=` with the value, and only documents of that type are listed. The value is the content type's code name, because that is what the strategy stores. With one indexed page type there is one value |

A search box on another page works the same way: `action="/search"` sends it to this page. To let editors put the search on a page instead, pick `Site` in the [Page Builder widgets](widgets#page-builder-widgets).

- **The page searches in its own language.** On an index with several languages, a page shows documents in its language only. `/search` has no language in its route, so that is the channel's primary language; a Page Builder page searches in the language of its URL. See [Localization › Indexes with several languages](localization#indexes-with-several-languages).
- **The page records its searches** for [Search reports](search-reports), and its URL holds the query text. Kentico's *Page visit* activities record that URL for tracked contacts. [Configuration › Search page privacy](configuration#search-page-privacy) lists where search text is stored and how it is removed.

## What happens on first start

- **Database objects are installed automatically.** On application start the Suite creates or upgrades its module, its classes (rules, synonyms, stopword sets, blocked suggestions, curated suggestions, index settings, searches, A/B tests and their variants, raw search events, raw interactions, and the daily query, item and A/B test rollups) and three disabled custom activity types ([not created](activities#customer-data-platform-preview) when Kentico's customer data platform is enabled). This runs under a farm-wide SQL lock, so several instances may start at once. The installed schema version is 22.
- **Two background services start** once Kentico has initialized the application: the event writer, which bulk-inserts captured searches, and the rollup job, which builds the daily table every 15 minutes and applies retention. Kentico restarts them after an unexpected failure and stops them in read-only mode ([Configuration › Read-only deployments](configuration#read-only-deployments)).
- **A session cookie is registered.** `lucenesuite.session` is a random id, set only when the Kentico cookie level is *Visitor* or higher. See [Analytics client contract](analytics-client-contract) §4.
- **A variant cookie is registered.** `lucenesuite.test` keeps a visitor's [A/B test](ab-tests) variants, set only while a test runs and the Kentico cookie level reaches `LuceneSuite:Tests:CookieLevel` (*Visitor* by default). See [Search endpoint › The A/B test variant cookie](search-endpoint#the-ab-test-variant-cookie).

## Configuration overview

All core settings live under one `LuceneSuite` section:

```json
{
  "LuceneSuite": {
    "SearchFields": { "SiteSearch": { "Title": 3, "Body": 1 } },
    "FacetValuesPerDimension": 10,
    "Rules": { },
    "Synonyms": { },
    "Suggestions": { },
    "Analytics": { "Merge": { }, "Attribution": { }, "Retention": { }, "Surfacing": { }, "Job": { } }
  }
}
```

Every key has a default, so only `SearchFields` is needed. An invalid value stops the application at startup with a message that names the key, except in `SearchFields`: its field names and boosts are not checked at startup. The Widgets options (`SuiteWidgetsOptions`) are set only in the `AddLuceneSuiteWidgets` delegate. Every option is listed in [Configuration](configuration).

## What the Admin package adds

A **Site search** application in the *Digital marketing* category:

- **Indexes**: the Kentico Lucene indexes. Each opens a **Search tuning** section with:
  - **Search reports**: KPIs, trends and query tables; see [Search reports](search-reports).
  - **Relevance**: graded searches and the NDCG@10 baseline per ranking method; see [Relevance grades](relevance-grades).
  - **A/B tests**: tests that compare changes to the index's search on real visitors; see [A/B tests](ab-tests).
  - **Query tester**: runs searches through `ISuiteSearchService` without recording analytics. You can search as a chosen visitor, switch rules, synonyms, stopwords and typo tolerance on or off, see what each of them did to the search, and compare two settings side by side. Unsaved field weights sent from Index settings can be compared with the saved ones.
  - **Rules**, **Synonyms** and **Stopwords**: see [Rules and synonyms](rules-and-synonyms).
  - **Suggestions** and **Blocked suggestions**: see [Query suggestions](suggestions#managing-suggestions-in-the-admin).
  - **Index settings**: the index's field weights and tuning values; empty fields use the appsettings defaults. See [Per-index settings](configuration#per-index-settings).
  - **Searches**: searches set up in the admin for the Page Builder widgets; see [Searches](searches).
- **Search tuning** and **Search reports** row actions on Kentico's own Lucene index listing, shown to users who have Site search → View.

Permissions, assignable per role in **Roles**:

| Permission | Code name | Allows |
|---|---|---|
| View | (system) | Open every page read-only, run the query tester, view reports |
| Manage rules | `LuceneSuite.ManageRules` | Create, edit and delete rules |
| Manage synonyms, stopwords and suggestions | `LuceneSuite.ManageSynonyms` | Create, edit and delete synonyms and stopword sets; add, order and delete suggestions; block and unblock suggestions |
| Manage index settings | `LuceneSuite.ManageIndexSettings` | Save an index's Index settings (field weights and tuning values) |
| Manage searches | `LuceneSuite.ManageSearches` | Create, edit and delete [searches](searches) |
| Manage A/B tests | `LuceneSuite.ManageTests` | Create, edit, start, stop and delete [A/B tests](ab-tests), and apply a variant |
| Manage report segments | `LuceneSuite.ManageSegments` | Create, edit, enable, disable and delete [report segments](segments) |
| Manage relevance grades | `LuceneSuite.ManageRelevance` | Grade, add and delete searches on the [Relevance page](relevance-grades), draft grades with AI, and run [Review with AI](search-reports#ai-review) in Search reports |

The example store's [Search editor role](example-store-scenarios#search-editor-role) grants **View**, **Manage rules** and **Manage synonyms, stopwords and suggestions**.

A role holds only the permissions granted to it: **Manage rules** or **Manage synonyms, stopwords and suggestions** do not include **Manage index settings**, **Manage searches**, **Manage A/B tests**, **Manage report segments** or **Manage relevance grades**. Grant those in **Roles** to the roles that should change index settings, searches, tests, segments or relevance grades. Applying an A/B test variant can need more than **Manage A/B tests**: [A/B tests › Open the tests](ab-tests#open-the-tests).

## Next steps

- See how the layers of a search fit together, from the indexed document to the browser: [How the pieces fit](layers).
- Style the search page and change its markup: [Server components](components).
- Let editors place the search: [Widgets](widgets).
- Call search from your own code: [Custom search code](custom-search-code).
- See every feature working in one site: [Example store](example-store).
- Tune results: [Rules and synonyms](rules-and-synonyms).

### Related pages

- [Configuration](configuration)
- [Custom search code](custom-search-code)
- [Server components](components)
- [Widgets](widgets)
- [Analytics client contract](analytics-client-contract)
