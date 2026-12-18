using CMS;

using Kentico.Content.Web.Mvc.Routing;
using Kentico.Web.Mvc;

using Heartwood.Intranet.Membership;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Widgets;

// Kentico discovers the page route and the content type mapping declared in this assembly.
[assembly: AssemblyDiscoverable]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features => features.UseWebPageRouting());
builder.Services.AddIntranetMembership();
builder.Services.AddControllersWithViews();

// Development only: the demo member roles and members, with the password from Heartwood:DemoMemberPassword.
builder.Services.AddHostedService<IntranetMemberSeeder>();

// The intranet's index. Heartwood registers the same strategy, because pages published in its admin are indexed there too.
builder.Services.AddKenticoLucene(lucene => lucene
        .RegisterStrategy<IntranetIndexingStrategy>(IntranetIndexingStrategy.StrategyName)
        .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
    builder.Configuration);
builder.Services.AddLuceneSuite();

// AddLuceneSuiteWidgets requires AddLuceneSuite first. The search page's components render the declared intranet search, with no filters.
builder.Services.AddLuceneSuiteWidgets();
builder.Services.AddLuceneSuiteSearch(SearchController.SearchName,
    SuiteSearchDefinition<IntranetDocument>.Create(IntranetIndexingStrategy.IndexName, _ => { }),
    o => o.SummaryField = nameof(IntranetDocument.Summary));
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

app.Run();
