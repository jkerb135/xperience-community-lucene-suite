using CMS;
using CMS.EmailEngine;

using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Web.Mvc;
using Kentico.Xperience.ComponentRegistry;

using LuceneSuiteExample;
using LuceneSuiteExample.Features.Pages;
using LuceneSuiteExample.Features.Search;
using LuceneSuiteExample.ManagementApi;
using LuceneSuiteExample.Search;

using XperienceCommunity.Lucene.Suite.Widgets;

[assembly: AssemblyDiscoverable]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features =>
{
    features.UsePageBuilder(new PageBuilderOptions { ContentTypeNames = [.. HeartwoodConstants.PageBuilderContentTypes] });
    features.UseWebPageRouting();
});

// Base URL for links in system emails, such as the admin's password reset link.
builder.Services.Configure<SystemEmailOptions>(builder.Configuration.GetSection("SystemEmailOptions"));

builder.Services.AddAuthentication();
builder.Services.AddControllersWithViews();

// The Component Registry admin pages (referenced package) read their data from this service.
builder.Services.AddComponentRegistry();
builder.Services.AddHeartwoodCatalog();
builder.Services.AddStorefrontSearch();
builder.Services.AddHeartwoodSearch(builder.Configuration);
builder.AddSampleManagementApi();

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

app.Kentico().MapRoutes();

// Suite browser endpoints: search and click beacons, query-text suggestions and Did you mean.
app.MapLuceneSuiteEvents();
app.MapLuceneSuiteSuggestions();

// Attribute-routed sample controllers, including the item autocomplete.
app.MapControllers();
app.MapSampleMcp();

app.Run();
