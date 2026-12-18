using CMS;

using Kentico.Content.Web.Mvc.Routing;
using Kentico.Web.Mvc;

using Heartwood.Intranet.Membership;

// Kentico discovers the page route and the content type mapping declared in this assembly.
[assembly: AssemblyDiscoverable]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddKentico(features => features.UseWebPageRouting());
builder.Services.AddIntranetMembership();
builder.Services.AddControllersWithViews();

// Development only: the demo member roles and members, with the password from Heartwood:DemoMemberPassword.
builder.Services.AddHostedService<IntranetMemberSeeder>();

var app = builder.Build();
app.InitKentico();

app.UseStaticFiles();
app.UseCookiePolicy();

// The member's cookie is read before Kentico's router checks a secured page's access.
app.UseAuthentication();
app.UseKentico();
app.UseAuthorization();

app.Kentico().MapRoutes();
app.MapControllers();

app.Run();
