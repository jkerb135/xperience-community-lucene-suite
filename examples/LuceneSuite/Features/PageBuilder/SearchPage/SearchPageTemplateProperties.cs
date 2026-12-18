using Heartwood.Features.PageBuilder.SearchPage;
using Heartwood.Models;

using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

[assembly: RegisterPageTemplate(SearchPageTemplateProperties.Identifier, "Search page", typeof(SearchPageTemplateProperties), SearchPageTemplateProperties.View,
    ContentTypeNames = [LandingPage.CONTENT_TYPE_NAME], IconClass = "xp-magnifier")]

namespace Heartwood.Features.PageBuilder.SearchPage;

/// <summary>Properties of the Search page template: the search its Lucene Suite widgets use unless they name their own.</summary>
public sealed class SearchPageTemplateProperties : IPageTemplateProperties
{
    /// <summary>Template identifier.</summary>
    public const string Identifier = "Heartwood.SearchPage";

    /// <summary>The template's view.</summary>
    public const string View = "~/Features/PageBuilder/SearchPage/_SearchPage.cshtml";

    /// <summary>The declared or stored search the page's widgets use when their own Search is "Use the page's search".</summary>
    [DropDownComponent(Label = "Search", ExplanationText = "Search the page's Lucene Suite widgets use unless a widget names its own.",
        DataProviderType = typeof(LuceneSuiteSearchOptionsProvider), Order = 1)]
    [RequiredValidationRule]
    public string Search { get; set; } = string.Empty;
}
