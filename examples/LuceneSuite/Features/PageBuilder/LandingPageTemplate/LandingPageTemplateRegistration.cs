using Heartwood.Features.PageBuilder.LandingPageTemplate;
using Heartwood.Models;

using Kentico.PageBuilder.Web.Mvc.PageTemplates;

[assembly: RegisterPageTemplate(LandingPageTemplateRegistration.Identifier, "Landing page", null, LandingPageTemplateRegistration.View,
    ContentTypeNames = [LandingPage.CONTENT_TYPE_NAME], IconClass = "xp-layout")]

namespace Heartwood.Features.PageBuilder.LandingPageTemplate;

/// <summary>The plain Landing page template: one editable area and no properties, beside the Search page template.</summary>
public static class LandingPageTemplateRegistration
{
    /// <summary>Template identifier.</summary>
    public const string Identifier = "Heartwood.LandingPage";

    /// <summary>The template's view.</summary>
    public const string View = "~/Features/PageBuilder/LandingPageTemplate/_LandingPage.cshtml";
}
