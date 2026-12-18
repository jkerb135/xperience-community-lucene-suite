using CMS;

using Kentico.Content.Web.Mvc.Routing;
using Kentico.Web.Mvc;

using Heartwood.Intranet.Membership;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Pdf;
using XperienceCommunity.Lucene.Suite.Widgets;

// Kentico discovers the page route and the content type mapping declared in this assembly.
[assembly: AssemblyDiscoverable]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features => features.UseWebPageRouting());
builder.Services.AddIntranetMembership();
builder.Services.AddControllersWithViews();

// Development only: the demo member roles and members, with the password from Heartwood:DemoMemberPassword.
builder.Services.AddHostedService<IntranetMemberSeeder>();

// The intranet's indexes, of pages and of documents. Heartwood registers the same strategies, because content published in its admin is indexed
// there too.
builder.Services.AddKenticoLucene(lucene => lucene
        .RegisterStrategy<IntranetIndexingStrategy>(IntranetIndexingStrategy.StrategyName)
        .RegisterStrategy<DocumentsIndexingStrategy>(DocumentsIndexingStrategy.StrategyName)
        .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
    builder.Configuration);
builder.Services.AddLuceneSuite();

// The documents strategy indexes the text of each document's PDF file.
builder.Services.AddLuceneSuitePdf();

// AddLuceneSuiteWidgets requires AddLuceneSuite first. The search page calls the federated search over the pages and documents searches.
builder.Services.AddLuceneSuiteWidgets();
builder.Services.AddIntranetSearch();
builder.Services.AddHostedService<IntranetIndexSeeder>();

var app = builder.Build();
app.InitKentico();

app.UseStaticFiles();
app.UseCookiePolicy();

// The member's cookie is read before Kentico's router checks a secured page's access.
app.UseAuthentication();

// Applies the sign-in post's limit; WebApplication routes first, so the action's policy is known here.
app.UseRateLimiter();
app.UseKentico();
app.UseAuthorization();

app.Kentico().MapRoutes();
app.MapControllers();

// One request answers the pages and the documents a member may open, one group each; the search page renders both.
app.MapLuceneSuiteSearch(IntranetSearch.EverythingApiPath, IntranetSearch.EverythingSearchName);

app.Run();
