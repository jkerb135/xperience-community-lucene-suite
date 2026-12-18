using System.Reflection;

using Heartwood.Features.PageBuilder.LandingPageTemplate;
using Heartwood.Features.PageBuilder.SearchPage;

using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's page templates, registered from the example's code compiled into this assembly.</summary>
public sealed class HeartwoodPageTemplateTests
{
    // Bug: a template is offered for every page type, or Search page is the only landing page template, so every new landing page is
    // forced onto it.
    [Fact]
    public void LandingPages_ChooseBetweenTheLandingAndSearchPageTemplates_AndNoOtherTypeGetsThem()
    {
        var registrations = typeof(HeartwoodPageTemplateTests).Assembly.GetCustomAttributes<RegisterPageTemplateAttribute>().ToList();

        Assert.Equal([LandingPageTemplateRegistration.Identifier, SearchPageTemplateProperties.Identifier],
            registrations.Select(registration => registration.Identifier).Order(StringComparer.Ordinal));
        Assert.All(registrations, registration => Assert.Equal(["Heartwood.LandingPage"], registration.ContentTypeNames));
    }

    // Bug: the Search page template's drop-down offers "Use the page's search", which a template cannot use, or lets the template be saved
    // without a search.
    [Fact]
    public void SearchPageTemplate_SearchIsARequiredDeclaredOrStoredSearch()
    {
        var search = typeof(SearchPageTemplateProperties).GetProperty(nameof(SearchPageTemplateProperties.Search))!;

        Assert.Equal(typeof(LuceneSuiteSearchOptionsProvider), search.GetCustomAttribute<DropDownComponentAttribute>()!.DataProviderType);
        Assert.NotNull(search.GetCustomAttribute<RequiredValidationRuleAttribute>());
    }
}
