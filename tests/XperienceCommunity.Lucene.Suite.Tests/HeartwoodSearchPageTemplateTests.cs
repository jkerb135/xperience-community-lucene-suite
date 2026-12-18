using System.Reflection;

using Heartwood.Features.PageBuilder.SearchPage;

using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's Search page template, registered from the example's code compiled into this assembly.</summary>
public sealed class HeartwoodSearchPageTemplateTests
{
    // Bug: the template is offered for every page type, or its Search drop-down offers "Use the page's search", which a template cannot use,
    // or lets the template be saved without a search.
    [Fact]
    public void SearchPageTemplate_IsForLandingPagesOnly_AndItsSearchIsARequiredDeclaredOrStoredSearch()
    {
        var registration = Assert.Single(typeof(HeartwoodSearchPageTemplateTests).Assembly.GetCustomAttributes<RegisterPageTemplateAttribute>(),
            attribute => attribute.Identifier == SearchPageTemplateProperties.Identifier);
        var search = typeof(SearchPageTemplateProperties).GetProperty(nameof(SearchPageTemplateProperties.Search))!;

        Assert.Equal(["Heartwood.LandingPage"], registration.ContentTypeNames);
        Assert.Equal(typeof(LuceneSuiteSearchOptionsProvider), search.GetCustomAttribute<DropDownComponentAttribute>()!.DataProviderType);
        Assert.NotNull(search.GetCustomAttribute<RequiredValidationRuleAttribute>());
    }
}
