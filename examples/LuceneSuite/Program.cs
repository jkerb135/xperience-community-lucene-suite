using CMS;
using CMS.EmailEngine;

using Kentico.Activities.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Web.Mvc;
using Kentico.Xperience.ComponentRegistry;

using Heartwood;
using Heartwood.Development;
using Heartwood.Features.Burl;
using Heartwood.Features.Pages;
using Heartwood.Features.Search;
using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;
using Heartwood.Intranet.Search;
using Heartwood.Resources;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Pdf;
using XperienceCommunity.Lucene.Suite.Widgets;

[assembly: AssemblyDiscoverable]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features =>
{
    features.UsePageBuilder(new PageBuilderOptions { ContentTypeNames = [.. HeartwoodConstants.PageBuilderContentTypes] });
    features.UseWebPageRouting();

    // Page visit and Landing page logging; the Suite logs its own search activities on the server.
    features.UseActivityTracking();
});

// Base URL for links in system emails, such as the admin's password reset link.
builder.Services.Configure<SystemEmailOptions>(builder.Configuration.GetSection("SystemEmailOptions"));

builder.Services.AddAuthentication();
builder.Services.AddControllersWithViews();

// The Component Registry admin pages (referenced package) read their data from this service.
builder.Services.AddComponentRegistry();
builder.Services.AddHeartwoodCatalog();
builder.Services.AddScoped<FilterSearch>();
builder.Services.AddScoped<PageLanguage>();
builder.Services.AddHeartwoodSearch(builder.Configuration);

// Burl, the store's chat assistant: its Heartwood:Burl limits and its rate limiter policy.
builder.Services.AddBurl();

// The store's own wording of the Suite's visitor strings: a German set (Resources/HeartwoodSearchStrings.de.resx). Keys it leaves out stay English.
builder.Services.AddLuceneSuiteStrings<HeartwoodSearchStrings>();

// Every index built with the Heartwood strategy holds HeartwoodDocument, and the intranet's indexes IntranetDocument and StaffFileDocument, so
// searches set up in the admin know their fields.
builder.Services.AddLuceneSuiteStrategyDocument<HeartwoodIndexingStrategy, HeartwoodDocument>();
builder.Services.AddLuceneSuiteStrategyDocument<IntranetIndexingStrategy, IntranetDocument>();
builder.Services.AddLuceneSuiteStrategyDocument<DocumentsIndexingStrategy, StaffFileDocument>();

// The intranet's documents strategy, registered here too, indexes the text of each document's PDF file.
builder.Services.AddLuceneSuitePdf();

// Hits of the store's search endpoints: product pages carry a product card (image, price, brand, stock), and every other type with the
// Listing card schema (journal articles) carries a listing card. A content type's own projector wins over its schema's, so products keep theirs.
// The British English index holds the same kind of pages, so its hits project the same way.
foreach (string index in new[] { HeartwoodIndexingStrategy.IndexName, HeartwoodMarket.BritishIndexName })
{
    builder.Services.AddLuceneSuiteProjector<ProductProjector, Heartwood.Models.ProductPage>(index);
    builder.Services.AddLuceneSuiteSchemaProjector<ListingCardProjector>(index, Heartwood.Models.IListingCard.REUSABLE_FIELD_SCHEMA_NAME);
}
builder.AddSampleManagementApi();

// Development only, with Heartwood__Mcp__Key set: the Suite's MCP server for an AI assistant, behind that key as a bearer token.
builder.AddHeartwoodSuiteMcp();

var app = builder.Build();
app.InitKentico();

app.UseStaticFiles();
app.UseCookiePolicy();
app.UseAuthentication();

// The Management API middleware must run before UseKentico, which would otherwise route its requests as pages.
app.UseSampleManagementApi();
app.UseKentico();

// The Management API's endpoints carry authorization metadata, which fails the request without this middleware.
app.UseAuthorization();

// After routing (UseKentico), so the limiter sees which endpoint a request is for; only Burl's endpoint has a policy.
app.UseRateLimiter();

app.Kentico().MapRoutes();

// Suite browser endpoints: search and click beacons, query-text suggestions and Did you mean.
app.MapLuceneSuiteEvents();
app.MapLuceneSuiteSuggestions();

// The store's JSON search, used by the wishlist page. Listing saved products is not a visitor search, so it is not tracked.
// 20 per page because the wishlist holds at most 20 products (MAX_ITEMS in wwwroot/js/heartwood-wishlist.js), so one page lists them all.
app.MapLuceneSuiteSearch(HeartwoodSearches.StoreApiPath, HeartwoodSearches.Store, o =>
{
    o.Track = false;
    o.PageSize = 20;
});

// The JavaScript search page's search (/search/js): the declared store search, recorded under its name, "Store", in Search reports.
app.MapLuceneSuiteSearch(HeartwoodSearches.SearchApiPath, HeartwoodSearchRegistration.StoreSearchName);

// The header's item suggestions: the store search again, as a type-ahead endpoint (the last typed word also matches title prefixes).
// Keystrokes are recorded only as steps of the search the header's tracker started, under the name "Header search" in Search reports.
// British English pages type ahead over their own index, recorded as "Header search en-GB" in the HeartwoodUK index's reports.
Action<SuiteSearchEndpointOptions> headerOptions = o =>
{
    o.PageSize = 6;
    o.UseTypeAhead(HeartwoodIndexingStrategy.TitleField);
};
app.MapLuceneSuiteSearch(HeartwoodSearches.HeaderApiPath, HeartwoodSearches.Store, headerOptions).WithName("Header search");
app.MapLuceneSuiteSearch(HeartwoodSearches.BritishHeaderApiPath, HeartwoodSearches.StoreBritish, headerOptions).WithName("Header search en-GB");

// The sections page (/search/sections): products from the shop search, recorded under "Shop sections" in Search reports.
app.MapLuceneSuiteSearch(HeartwoodSearches.ShopApiPath, HeartwoodSearches.Shop, o => o.UseSearch<ProductSectionSearch>()).WithName("Shop sections");

// Its journal section follows the products' text. The endpoint tracks searches like any other; the section's requests carry the
// Lucene-Suite-Record: off header, so the visitor's search is recorded once, under "Shop sections", and nothing under this name.
app.MapLuceneSuiteSearch(HeartwoodSearches.JournalApiPath, HeartwoodSearches.Journal, o =>
{
    o.PageSize = 4;
    o.UseSearch<ArticleSectionSearch>();
}).WithName("Journal sections");

// Burl at /burl/ask: answers from the declared store search through one read-only search tool, when a chat client is registered.
app.MapBurl(HeartwoodSearchRegistration.StoreSearchName, HeartwoodSearches.Store);

// Attribute-routed sample controllers.
app.MapControllers();
app.MapSampleMcp();
app.MapHeartwoodSuiteMcp();

app.Run();
