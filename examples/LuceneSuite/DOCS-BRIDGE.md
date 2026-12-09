# Docs bridge: building the Heartwood sample

What to know before building `examples/LuceneSuite` (woodturning supply catalog, journal, global search, custom item autocomplete) that the Suite docs and the Kentico docs do not tell you, or tell you wrong. Each item is tagged by evidence strength: **[Certain]** (read in code or package), **[Likely]** (strong inference), **[Guessing]**.

Evidence sources: Suite source under `src/`, the reference host `F:\Personal\CommunityProjects\src` (read-only), and `Kentico.Xperience.Lucene.Core` 15.0.5 decompiled from the NuGet cache (paths below are the decompiled file names).

---

## 1. Suite docs: missing

1. **[Certain] `Url` exists only on web page documents.** `getting-started.md:21` says the widgets need the `Url` field, but not where it comes from. Kentico Lucene adds `Url` (stored, `~/…` relative path from `IWebPageUrlRetriever`) in `DefaultLuceneTaskProcessor.AddBaseProperties` only for `IndexEventWebPageItemModel`, and only when the strategy did not add a `Url` itself. Reusable items get none, so they render unlinked. `ContentTypeName`, `LanguageName` and `ItemGuid` are added (stored) to every document. Consequence for this sample: index **product pages**, not the product reusable items.
2. **[Certain] Reusable products need `FindItemsToReindex(IndexEventReusableItemModel)`.** No Suite doc covers pages that flatten linked reusable content. Kentico only raises the event when the index lists the product type under *Reusable content types* (`IndexedItemModelExtensions.IsIndexedByIndex`), and then indexes **only what `FindItemsToReindex` returns** (`DefaultLuceneTaskLogger.HandleReusableItemEvent`). The default returns the product item itself. The strategy returns null for it, which becomes a delete of the product GUID, so the product page is never refreshed. The reference host makes this mistake: `Search/DancingGoatSearchIndexingStrategy.cs` lists the product types but has no override, even though its comment in `SearchStartupExtensions.cs:92-95` says the event "reindexes the pages". Section 4.3 has the fix.
3. **[Certain] Facets need a non-null `FacetsConfigFactory()`.** `DefaultLuceneIndexingStrategy.FacetsConfigFactory()` returns `null`. With null, Kentico writes no taxonomy index, the Suite uses a plain searcher (`SuiteSearchService.cs:47-53`), `Facets` is always empty, and any `f.` filter throws `ArgumentException` (`SearchExecutor.cs:158-160`), which the widgets show as "This search could not be run". `samples.md:80` shows `=> new()` without saying it is required.
4. **[Certain] Multi-valued facet dimensions must be declared.** A product with several Activity tags adds several `FacetField("Activity", …)`. `FacetsConfig.Build` throws unless the strategy returns a config with `SetMultiValued("Activity", true)`. Only flat dimensions are rendered: `GetAllDims` returns top-level labels (`SearchExecutor.cs:174`). Price ranges must be indexed as string buckets (`FacetField("Price", "$50–$100")`), not as numbers. `FacetsConfigFactory()` runs on **every search** (`SuiteSearchService.cs:47`), so keep it cheap.
5. **[Certain] Showing image and price on results means overriding the results view, and the documented override does not compile.** `LuceneSuiteResultHit.Hit` (`Components/LuceneSuiteResultsViewComponent.cs:45-46`) exposes the raw stored fields (`hit.Hit.Fields["Image"]`). No doc says so. Item 2.3 covers the compile problem.
6. **[Certain] A copied view needs the site's own `_ViewImports.cshtml`.** The shipped views rely on the RCL's `Views/_ViewImports.cshtml` (`@using …Widgets.Components`, `@using …Widgets.Search`, `@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers` for `asp-append-version` and `~/` script URLs). The site's `Views/_ViewImports.cshtml` must have the same lines plus `@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets`.
7. **[Certain] The `ISuiteSearchService` docs leave out three things item autocomplete needs.**
   - **Stored fields:** every stored field comes back in `SuiteSearchHit.Fields` (`SearchExecutor.cs:425-436`). Keys are **case-sensitive** (default `Dictionary` comparer), and numeric stored fields come back as invariant strings.
   - **No prefix matching:** `DefaultSearchQueryFactory` builds whole-term queries (`QueryBuilder.CreateBooleanQuery`), so `gou` never matches `gouge`. Typo tolerance does not help either: it is off by default and skips words shorter than `MinWordLength` 4.
   - **A search per keystroke is logged as a submitted search, with a contact activity.** A request without `SearchId` is minted and recorded as submitted, and that logs a *Search performed* activity (`Analytics/SearchCaptureService.cs:59-63`). Autocomplete must send a client `SearchId` + `Sequence` with `IsSubmit = false` (from `createSearchTracker`), or set `TrackAnalytics = false`.
8. **[Certain] The Admin client is not embedded in Debug builds of a ProjectReference.** `getting-started.md:74` says the Admin package needs no registration. That holds for the NuGet package. This sample references the project, and the Admin csproj embeds `Client/dist` only when `Configuration != Debug`. A Debug run shows a blank Site search app unless `appsettings.Development.json` has `"CMSAdminClientModuleSettings": { "xperience-community-lucene-suite": { "Mode": "Proxy", "Port": 3011 } }` and `npm start` runs in `src/XperienceCommunity.Lucene.Suite.Admin/Client` (reference host `appsettings.Development.json`; `webpack.config.js` devServer port 3011). Running `-c Release` (needs Node) also works.
9. **[Certain] Did you mean and typo tolerance compete.** Did you mean only runs when `TotalHits` < *Did you mean below* (default 1). With typo tolerance on, a misspelling like `tnet` usually finds hits through the corrected variant, so no Did you mean line appears. To demo both, turn typo tolerance on per index in Index settings and demo Did you mean with words too short or too far off for typo correction (or raise *Did you mean below*). Did you mean "index terms" also skips stemmed fields (`DidYouMeanEngine.LiteralFields`). Use the `Standard` analyzer, not an English stemmer.
10. **[Certain] Suggestions stay `[]` on a fresh database.** A query needs 5 searches on 2 days plus a rollup run (`samples.md:390`). For a showcase, seed history with the seed runner (`docs/demo-data.md`, `LUCENESUITE_SEED_INDEX=<index>`, `LUCENESUITE_SEED_INDEXPATH` = the index folder). Start the site once first, so the module tables exist.
11. **[Certain] The repo-root `Directory.Build.props` applies to the example.** `examples/LuceneSuite` has its own `Directory.Packages.props` but no `Directory.Build.props`, so the root one sets `TreatWarningsAsErrors=true`, `Nullable=enable` and `ImplicitUsings`. Every nullable warning in sample code and Kentico-generated models fails the build. The example is also not in `XperienceCommunity.Lucene.Suite.slnx`, so the repo's build/test commands never build it: build it with `dotnet build examples/LuceneSuite`.

## 2. Suite docs: wrong or out of date

1. **[Certain] `public-api.md:42`** says `SuiteWidgetsOptions` settings are "bound from `LuceneSuite:Widgets`". In the code, `AddLuceneSuiteWidgets` only calls `AddOptions<SuiteWidgetsOptions>()…Configure(configure)` with no configuration binding (`LuceneSuiteWidgetsServiceCollectionExtensions.cs:56-66`). `configuration.md:191` is right: delegate only.
2. **[Certain] `samples.md:170` and `samples.md:479`:** the JSON sample returns `Url` raw and the JS assigns `a.href = hit.url`. Kentico stores `~/products/tent` (`BaseDocumentProperties.URL` doc comment; `AddBaseProperties` uses `RelativePath`), so the browser link resolves relative to the current path and breaks. The results component resolves `~/` (`LuceneSuiteResultsViewComponent.cs:98`); the samples do not. Fix in the sample: `Url = url is not null && url.StartsWith("~/") ? url[1..] : url` (with a path base, use `Url.Content`/`LinkGenerator`).
3. **[Certain] `widgets.md:104` ("Copy a view into the site at the same path and edit it")** fails for the results view. `Views/Shared/Components/LuceneSuiteResults/Default.cshtml:8` calls `XperienceCommunity.Lucene.Suite.Analytics.QueryScrubber.Normalize`. `QueryScrubber` is `internal` (`src/XperienceCommunity.Lucene.Suite/Analytics/QueryScrubber.cs:6`), with `InternalsVisibleTo` only for Tests, Admin and Widgets. A copy compiled into the site fails with CS0122. Workaround: drop the `data-lucene-suite-query` attribute, or fill it with your own trimmed, lower-cased, ≤100-char `Model.Search.Url.Query`. It only feeds the activity text; the beacon still works.
4. **[Certain] `samples.md:319` (sample c) wraps `new DefaultSearchQueryFactory(options)`.** That public constructor reads `LuceneSuite:SearchFields` only (`DefaultSearchQueryFactory.cs:16-22`; also `public-api.md` row for `ISearchQueryFactory`). Once it is registered, field weights saved in **Index settings** in the admin are silently ignored, and the Query tester's draft comparison is disabled. Sample (c) does not warn about this. Section 4.4 decorates the registered default instead.
5. **[Likely] `samples.md:92` indexes `page.Name` as `Body`.** That is a placeholder that only works because the strategy writes nothing else. Do not copy it: index real text into `Body`.

## 3. Kentico docs: missing or wrong

0. **[Certain] Referencing `Kentico.Xperience.Lucene` without calling `AddKenticoLucene` stops startup.** `LuceneSearchModule.OnInit` resolves `LuceneModuleInstaller` from DI and throws `InvalidOperationException: No service for type 'Kentico.Xperience.Lucene.Core.LuceneModuleInstaller'` in `InitKentico()`. Register Lucene before you write a strategy, even with no strategy at all.
0. **[Certain] `dotnet run --urls …` fails on an Xperience host.** Kentico parses the command line itself (for `--kxp-codegen` and similar) and rejects unknown options (`Option 'urls' is unknown`). Use `ASPNETCORE_URLS` or `launchSettings.json` instead.
0. **[Certain] A database created by `kentico-xperience-dbmanager` without `--license-file` has no license.** Every page and every Management API call then fails with `You don't have a valid license. License status: NotAvailable`. Pass `--license-file` when creating the database, or paste the key in **Settings → License** (`CMSLicenseKey`).

1. **[Certain] No Lucene 15.x documentation exists on docs.kentico.com.** The integration is documented only by a link to the GitHub repo (https://docs.kentico.com/documentation/developers-and-admins/third-party-integrations.html). The behaviors in 1.1-1.4 were read from the decompiled 15.0.5 package: `Url` only for pages, base fields stored, reusable events gated by `IncludedReusableContentTypes`, null facets config means no taxonomy index.
2. **[Certain] Management API pipeline order: the docs and the reference host disagree.** https://docs.kentico.com/documentation/developers-and-admins/api/management-api/configure-management-mcp-server.html places `UseKenticoManagementApi()` after `UseAuthentication()` and **before** `UseKentico()`/`UseAuthorization()`. The reference host calls it after `MapRoutes()`/`MapLuceneSuite*()` (`Program.cs:137-145`). Follow the docs order.
3. **[Certain] The Management MCP and the Component Registry MCP are two different servers.** The Management MCP is the npm stdio server `@kentico/management-api-mcp@latest`, configured with `MANAGEMENT_API_URL=http://localhost:41413/kentico-api/management` and `MANAGEMENT_API_SECRET` (≥ 32 chars) (same doc URL). `Kentico.Xperience.ComponentRegistry.MCP` 1.0.1 is an in-app HTTP MCP. Its README (NuGet cache `kentico.xperience.componentregistry.mcp/1.0.1/README.md`) asks for `AddComponentRegistry()` and `app.MapMcp("/mcp")`. `AddComponentRegistry()` lives in the transitive base package `Kentico.Xperience.ComponentRegistry` (namespace `Kentico.Xperience.ComponentRegistry`), not in `.Admin` or `.MCP`. It is required whenever `.Admin` is referenced: without it the admin's component viewer fails with `Unable to resolve service for type 'IComponentRegistryReadService'` (seen in this sample). The README omits the `using`. `app.MapMcp("/mcp")` (ModelContextProtocol.AspNetCore) is needed. The reference host does not call it (`Program.cs:103-111`), so its component-registry MCP endpoint is never mapped.
4. **[Likely] Page Builder edits over the Management API fetch the page through the channel URL.** The reference host had to set `UrlResolveOptions.UseSSL = false` for its HTTP dev port (`Program.cs:99-101`, with comment). The Kentico docs do not mention it. For this sample: website channel domain `localhost:41413` and `UseSSL = false` in Development.
5. **[Certain] The Management API cannot create Lucene indexes.** Data records of custom module classes are "currently not supported" (https://docs.kentico.com/documentation/developers-and-admins/api/management-api/reference-management-mcp-capabilities.html). Create the index in the admin (Search app) or in code (`ILuceneIndexManager.AddIndex(LuceneIndexModel)` + `ILuceneClient.Rebuild`, as `SearchStartupExtensions.cs:130-160` does). Other limits on that page: page preset templates are not supported, and creating a language variant copies neither field values nor Page Builder content.
6. **[Certain] Asset uploads read files from `~/assets/managementapiuploads`** (override: `ManagementApiOptions.AssetUploadDirectoryPath`). Copy product images there before calling `upload_asset`/creating items (https://docs.kentico.com/documentation/developers-and-admins/api/management-api/use-management-mcp-server.html#upload-assets). CI serialization is off for MCP calls; with content versioning on, every call creates a version.
7. **[Certain] `IContentRetriever` in an indexing strategy needs explicit `ChannelName`, `LanguageName` and `IsForPreview = false`.** The strategy runs on the Lucene queue thread with no HTTP context; without them it throws `InvalidOperationException` (https://docs.kentico.com/documentation/developers-and-admins/api/content-item-api/content-retriever-api.html#request-context-requirements). The reference strategy does this correctly (`DancingGoatSearchIndexingStrategy.cs:82-98`).
8. **[Certain] Generated models come after the content model.** Types created over the Management API have no C# classes until you run `dotnet run -- --kxp-codegen --type "PageContentTypes"` (and `ReusableContentTypes`, `ReusableFieldSchemas`). Item 1.11 applies to the output: `TreatWarningsAsErrors`. **[Guessing]** You may need `<NoWarn>` for CS1591/nullable warnings in the generated folder.

## 4. Implementation guidance

### 4.1 `Program.cs` order (verified against Suite code and Kentico docs)

```csharp
builder.Services.AddKentico(features =>
{
    features.UsePageBuilder(new PageBuilderOptions { ContentTypeNames = [/* search, landing, journal pages */] });
    features.UseWebPageRouting();
    features.UseActivityTracking(); // only if search activities should be visible on contacts
});
builder.Services.AddControllersWithViews();

builder.Services.AddKenticoLucene(l => l.RegisterStrategy<HeartwoodIndexingStrategy>(HeartwoodIndexingStrategy.Name), builder.Configuration);
builder.Services.AddLuceneSuite(o => o.SearchFields["Heartwood"] = new() { ["Title"] = 3f, ["Body"] = 1f });
// AddLuceneSuiteWidgets throws if AddLuceneSuite was not called first (it checks ISearchInteractionLogger).
builder.Services.AddLuceneSuiteWidgets(o => o.SuggestionIndexes = ["Heartwood"]);
// optional prefix decorator, see 4.4, AFTER AddLuceneSuite

if (builder.Environment.IsDevelopment())
{
    builder.Services.Configure<UrlResolveOptions>(o => o.UseSSL = false);
    builder.Services.AddKenticoManagementApi(o => o.Secret = builder.Configuration["XBYK_MANAGEMENT_SECRET"]); // >= 32 chars, never committed
    builder.Services.AddComponentRegistry(); // using Kentico.Xperience.ComponentRegistry;
    builder.Services.AddComponentRegistryMcpServices().AddMcpServer().WithHttpTransport().WithComponentRegistryTools();
}

var app = builder.Build();
app.InitKentico();
app.UseStaticFiles();            // serves /_content/XperienceCommunity.Lucene.Suite.Widgets/*
app.UseCookiePolicy();
app.UseAuthentication();
if (app.Environment.IsDevelopment()) app.UseKenticoManagementApi();
app.UseKentico();
app.UseAuthorization();

app.Kentico().MapRoutes();
app.MapLuceneSuiteEvents();      // POST /lucenesuite/events, GET /lucenesuite/events/settings
app.MapLuceneSuiteSuggestions(); // GET /lucenesuite/suggest, /lucenesuite/suggest/did-you-mean
app.MapControllers();            // the sample's autocomplete controller (attribute-routed)
if (app.Environment.IsDevelopment()) app.MapMcp("/mcp");
app.Run();
```

Also needed: the Admin proxy settings (1.8), and the activity-script `logPageVisit: !Context.Request.Query.ContainsKey("q")` in the layout (`configuration.md`, Search page privacy).

### 4.2 Index configuration

- One index `Heartwood` with the `Standard` analyzer. It includes the website channel path `/%`, the content types product page and journal article page, all languages, and **Reusable content types = the product type(s)** (1.2). Create it in the admin or in a startup seeder (3.5).
- Content model: link products from product pages with one reference field (for example `ProductPageProduct`). Facet sources (category, activity, brand) should be **taxonomy fields** on the product, so their values are clean.

### 4.3 Strategy: the fields the widgets and autocomplete read

| Field | Lucene type | Why |
|---|---|---|
| `Title` | `TextField`, `Store.YES` | Results title, `SearchFields` boost 3, rule editor title, seed runner title |
| `Body` | `TextField`, `Store.NO` | Full text, `SearchFields` boost 1 |
| `Summary` | `StoredField` | Results **Summary field** |
| `Image` | `StoredField` | Asset URL (`/getContentAsset/…`) for result cards and autocomplete |
| `Price` | `StoredField` (formatted string) | Display only |
| `Type` | `FacetField` + `StoredField("Type", …)` | Facet ("Product", "Journal") and autocomplete partial choice (or use the stored base `ContentTypeName`) |
| `Category`, `Activity`, `Brand`, `PriceRange` | `FacetField` | Facets; `Activity` multi-valued |
| `Url`, `ItemGuid`, `ContentTypeName`, `LanguageName` | added by Kentico | Do **not** add `Url` yourself unless you want absolute URLs |

```csharp
private static readonly FacetsConfig Facets = CreateFacets();
private static FacetsConfig CreateFacets() { var c = new FacetsConfig(); c.SetMultiValued("Activity", true); return c; }
public override FacetsConfig FacetsConfigFactory() => Facets; // called per search, keep it cheap

// [Likely, not compiled] Reindex every product page that links the changed product.
public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changed)
{
    var query = new ContentItemQueryBuilder()
        .ForContentType(ProductPage.CONTENT_TYPE_NAME, q => q
            .ForWebsite(ChannelName)
            .Linking(nameof(ProductPage.ProductPageProduct), [changed.ItemID]))
        .InLanguage(changed.LanguageName);
    var pages = await executor.GetWebPageResult(query, c => c, new ContentQueryExecutionOptions { ForPreview = false });
    return pages.Select(p => new IndexEventWebPageItemModel(p.WebPageItemID, p.WebPageItemGUID, changed.LanguageName, p.ContentTypeName,
        p.WebPageItemName, p.ContentItemIsSecured, p.ContentItemContentTypeID, p.ContentItemCommonDataContentLanguageID, ChannelName, p.WebPageItemTreePath, p.WebPageItemOrder)).ToList();
}
```

`MapToLuceneDocumentOrNull` must still return `null` for the product reusable item. Products come into the index only through their pages. Use `IContentRetriever.RetrievePagesByGuids<ProductPage>(…, LinkedItemsMaxLevel = 1, ChannelName, LanguageName, IsForPreview = false)` as in the reference strategy.

### 4.4 Custom item autocomplete on `ISuiteSearchService`

- **Endpoint:** an attribute-routed MVC controller (`[HttpGet("/autocomplete")]`) that returns `PartialView("_Autocomplete", hits)`. A minimal-API endpoint cannot render Razor partials without extra plumbing. The partial chooses `_ProductHit` or `_PageHit` per hit from the stored `ContentTypeName` (or `Type`).
- **Request:** `new SuiteSearchRequest { IndexName = "Heartwood", Query = q, PageSize = 6, SearchId = searchId, Sequence = sequence, IsSubmit = false }`, with `searchId`/`sequence` from `createSearchTracker(settings).beforeSend(text, false)` in `lucene-suite.js`. Alternatively set `TrackAnalytics = false`, but then nothing reaches the reports (1.7). Catch `ArgumentException` → 400. Let `InvalidOperationException` (missing `SearchFields`) surface as 500. `ISuiteSearchService` is a synchronous singleton.
- **Fields:** `hit.Fields.GetValueOrDefault("Title")?.FirstOrDefault()` (case-sensitive keys). Strip the leading `~` of `Url` (2.2). Render all text HTML-encoded (Razor does).
- **Prefix matching:** register a decorator **after** `AddLuceneSuite`, so admin field weights still apply (2.4):
  ```csharp
  var inner = builder.Services.Last(d => d.ServiceType == typeof(ISearchQueryFactory));
  builder.Services.Replace(ServiceDescriptor.Singleton<ISearchQueryFactory>(sp =>
      new PrefixSearchQueryFactory((ISearchQueryFactory)inner.ImplementationFactory!(sp)))); // adds PrefixQuery on the last word (samples.md (c))
  ```
  **[Likely]** The default is registered with an `ImplementationFactory` (`LuceneSuiteServiceCollectionExtensions.cs:31`), so this works. It affects the results page too, which is acceptable for a catalog. The Query tester's draft comparison becomes disabled.
- **Clicks:** send `sendClick(settings.eventsUrl, { searchId, sequence, itemGuid, position, query, title })` before navigating, so autocomplete clicks count in the reports.
- Keep the Suite's query-suggestion box separate (`<vc:lucene-suite-search-box index-name="Heartwood" action-url="/search" />` in the layout). Mixing both lists in one combobox needs your own JS, because `lucene-suite-suggest.js` binds to `form[data-lucene-suite-suggest]`.

### 4.5 Page Builder and the Management API

- Widget identifiers: `XperienceCommunity.LuceneSuite.SearchBox`, `.SearchResults`, `.SearchFilters` (`PageBuilder/LuceneSuiteWidgets.cs:86,120,142`).
- Properties: SearchBox `ResultsPage` (web page related items, max 1), `Label`, `Placeholder`, `SuggestionsIndex`. Results `IndexName` (required), `TitleField`, `UrlField`, `SummaryField`. Filters `IndexName` (required), `DimensionLabels` (`Type = Type\nActivity = Activity`). Read the exact JSON shape from `get_page_builder_components` before `add_page_builder_widget`.
- If an editable area or section restricts widgets, allow the three identifiers (`widgets.md:54`).
- Order of operations: content types/schemas/taxonomies → codegen → build → channel (domain `localhost:41413`) → assets into `~/assets/managementapiuploads` → reusable products → pages (product pages link products) → Page Builder widgets → create and rebuild the index → seed search history (1.10).
- A widget that points to a missing index renders nothing for visitors, and editors see "Lucene Suite: choose an existing index…". Create the index **before** the widgets, or the drop-downs have no options (`LuceneIndexOptionsProvider` lists live indexes).

## 5. Management API behaviors found while seeding

- **[Certain] Tag display names are stored HTML-encoded.** `POST /tags` and `PATCH /tags/{id}` with `displayName: "Tents & Shelter"` store and return `Tents &amp; Shelter`, which a Razor view then encodes again. The sample avoids `&` in tag names.
- **[Certain] `PATCH` endpoints accept only `application/merge-patch+json`;** `application/json` returns 415.
- **[Certain] An asset field value needs `Name` with the extension** (`tent-orange.jpg`). With `Name: "tent-orange"` the item is rejected with "Files of the '' type are not allowed." The upload response's `fileName` is the right value.
- **[Certain] Assets upload only from `ManagementApiOptions.AssetUploadDirectoryPath`** (`~/`-relative or absolute). The sample sets it to `~/seed/images`.
- **[Certain] Pages at the channel root need a root scope.** A new website channel has a root scope with an empty `allowedContentTypes`, and `POST /web-pages` with `parentWebPageId: null` fails with `WebPage.ContentTypeNotAllowedUnderParent` until `PATCH /channels/{id}/scopes/{scopeId}` lists the types.
- **[Certain] Items and pages created through the API are published immediately** when no workflow applies (`versionStatus: Published`); there is no publish endpoint.
- **[Certain] The OpenAPI document is served at `/kentico-api/management/v1/openapi.json`,** which makes scripted seeding (this sample's `seed/*.py`) cheaper than one MCP call per field.
- **[Certain] The code generator prompts for confirmation** and fails under a redirected console with "Cannot read keys"; pass `--skip-confirmation`.

## 6. Lucene index behaviors found while seeding

- **A Lucene index whose channel is deleted blocks every content write.** Creating any content item fails with `There must exist a channel for which the paths are configured.` until the index (in **Search > Lucene**) is deleted or pointed at an existing channel. Delete the index before deleting its channel.
- **Content items can be left in Draft.** When a `POST /content-items` fails after the insert, the item exists as `InitialDraft`. Rerunning a seed that reuses items by code name must publish them; `seed/content.py` resends the text fields with `PATCH`, which publishes the variant.
- **On Kentico.Xperience.Lucene 15.0.5, faceted search can fail after a rebuild with `IndexOutOfRangeException` in `FastTaxonomyFacetCounts.Count`. Fixed in 15.0.6, the Suite's minimum version.** Each generation lives in `App_Data/LuceneSearch/<index>/i-g<generation>-p_<published>`, with its facet taxonomy in the matching `..._taxonomy` folder. Before anything is published, 15.0.5 opens search readers on the `p_False` folders the rebuild writes to. When the rebuild publishes, the taxonomy rename can then fail after the document rename succeeded, and nothing undoes it: documents end in `p_True`, taxonomy stays in `p_False_taxonomy`. 15.0.5 then looks for `p_True_taxonomy`, the first faceted search creates it empty, and the documents' facet ordinals overflow it. The Suite logs the search as unavailable. 15.0.6 releases the readers before publishing, undoes a half-done publish and finds the taxonomy folder by its own name; on Windows it also reads an index left split by 15.0.5. Recovery on 15.0.5 (or on other storage that 15.0.6 doesn't heal): stop the site, delete the empty `p_True_taxonomy`, rename `p_False_taxonomy` to `p_True_taxonomy`, start the site.
- **Pages created in bulk through the Management API may not reach the index.** Live indexing hit SQL deadlocks (`Proc_CMS_ContentItemReference_GetLinkedItems`) while the seed ran. Rebuild the index after seeding.
