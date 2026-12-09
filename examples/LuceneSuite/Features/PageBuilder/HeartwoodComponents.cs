using CMS.Websites;

using Kentico.Content.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Websites.FormAnnotations;

using LuceneSuiteExample.Features.PageBuilder;
using LuceneSuiteExample.Features.Pages;
using LuceneSuiteExample.Models;

using Microsoft.AspNetCore.Mvc;

[assembly: RegisterSection(HeartwoodComponents.BandSection, "Band (full width)", typeof(BandSectionProperties), "~/Views/Shared/Sections/_Band.cshtml", IconClass = "xp-l-rows-2")]
[assembly: RegisterSection(HeartwoodComponents.SidebarSection, "Sidebar and main", null, "~/Views/Shared/Sections/_Sidebar.cshtml", IconClass = "xp-l-cols-30-70")]
[assembly: RegisterWidget(HeartwoodComponents.HeroWidget, typeof(HeroWidget), "Hero: featured article and category index", typeof(HeroWidgetProperties), IconClass = "xp-l-article-map")]
[assembly: RegisterWidget(HeartwoodComponents.SearchSwitcherWidget, "Search interface switcher", null, "~/Views/Search/_Head.cshtml", IconClass = "xp-magnifier")]
[assembly: RegisterWidget(HeartwoodComponents.ShelfWidget, typeof(ShelfWidget), "Product shelf", typeof(ShelfWidgetProperties), IconClass = "xp-l-grid-3-2")]

namespace LuceneSuiteExample.Features.PageBuilder;

/// <summary>Identifiers of the sample's Page Builder sections and widgets.</summary>
public static class HeartwoodComponents
{
    /// <summary>Full-width section with an optional heading.</summary>
    public const string BandSection = "Heartwood.Band";

    /// <summary>Two zones: a 3-column sidebar and a 9-column main area (filters beside results).</summary>
    public const string SidebarSection = "Heartwood.Sidebar";

    /// <summary>Featured article photo panel beside the numbered category index.</summary>
    public const string HeroWidget = "Heartwood.Hero";

    /// <summary>Search heading with links to the same search in the other search interfaces.</summary>
    public const string SearchSwitcherWidget = "Heartwood.SearchSwitcher";

    /// <summary>Product panels from one category.</summary>
    public const string ShelfWidget = "Heartwood.Shelf";
}

/// <summary>Properties of <see cref="HeartwoodComponents.BandSection"/>.</summary>
public sealed class BandSectionProperties : ISectionProperties
{
    /// <summary>Heading set in the section's title rule; empty for none.</summary>
    [TextInputComponent(Label = "Heading", Order = 1)]
    public string? Heading { get; set; }
}

/// <summary>Properties of <see cref="HeroWidget"/>.</summary>
public sealed class HeroWidgetProperties : IWidgetProperties
{
    /// <summary>The journal article featured in the photo panel.</summary>
    [WebPageSelectorComponent(Label = "Featured article", MaximumPages = 1, Order = 1)]
    public IEnumerable<WebPageRelatedItem> Article { get; set; } = [];
}

/// <summary>Properties of <see cref="ShelfWidget"/>.</summary>
public sealed class ShelfWidgetProperties : IWidgetProperties
{
    /// <summary>The category page whose products the shelf shows.</summary>
    [WebPageSelectorComponent(Label = "Category", MaximumPages = 1, Order = 1)]
    public IEnumerable<WebPageRelatedItem> Category { get; set; } = [];

    /// <summary>How many products to show.</summary>
    [NumberInputComponent(Label = "Products shown", Order = 2)]
    public int Count { get; set; } = 4;
}

/// <summary>View model of <see cref="HeroWidget"/>.</summary>
/// <param name="Article">The featured article, or null when none is selected.</param>
/// <param name="Categories">Category pages with their URLs and product counts, in tree order.</param>
public sealed record HeroViewModel(CatalogArticle? Article, IReadOnlyList<(string Url, string Title, int Count)> Categories);

/// <summary>View model of <see cref="ShelfWidget"/>.</summary>
/// <param name="Title">Category title.</param>
/// <param name="Url">Category page URL.</param>
/// <param name="Products">Products shown.</param>
public sealed record ShelfViewModel(string Title, string Url, IReadOnlyList<CatalogProduct> Products);

/// <summary>Renders the home page hero: the featured article and the numbered category index.</summary>
/// <param name="catalog">Loads articles and products.</param>
/// <param name="content">Loads category pages.</param>
public sealed class HeroWidget(Catalog catalog, IContentRetriever content) : ViewComponent
{
    /// <summary>Builds the hero for the selected article.</summary>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<HeroWidgetProperties> widget)
    {
        Guid? articleGuid = widget.Properties.Article.FirstOrDefault()?.WebPageGuid;
        var article = (await catalog.Articles(HttpContext.RequestAborted)).FirstOrDefault(a => a.Article.SystemFields.WebPageItemGUID == articleGuid);
        var products = await catalog.Products(HttpContext.RequestAborted);
        var categories = await content.RetrievePages<CategoryPage>(
            new RetrievePagesParameters(),
            query => query.OrderBy(nameof(WebPageFields.WebPageItemOrder)),
            new RetrievalCacheSettings("categories"),
            HttpContext.RequestAborted);

        var index = categories.Select(category =>
        {
            var tags = category.CategoryPageCategory.Select(tag => tag.Identifier).ToHashSet();
            return (category.GetUrl().RelativePath, category.CategoryPageTitle, products.Count(p => p.Product.ProductCategory.Any(tag => tags.Contains(tag.Identifier))));
        }).ToList();

        return View("~/Views/Shared/Widgets/_Hero.cshtml", new HeroViewModel(article, index));
    }
}

/// <summary>Renders numbered product panels from one category.</summary>
/// <param name="catalog">Loads products.</param>
/// <param name="content">Loads the selected category page.</param>
public sealed class ShelfWidget(Catalog catalog, IContentRetriever content) : ViewComponent
{
    /// <summary>Builds the shelf; renders nothing when no category is selected.</summary>
    public async Task<IViewComponentResult> InvokeAsync(ComponentViewModel<ShelfWidgetProperties> widget)
    {
        if (widget.Properties.Category.FirstOrDefault()?.WebPageGuid is not Guid guid
            || (await content.RetrievePagesByGuids<CategoryPage>([guid], cancellationToken: HttpContext.RequestAborted)).FirstOrDefault() is not { } category)
        {
            return Content(string.Empty);
        }

        var tags = category.CategoryPageCategory.Select(tag => tag.Identifier).ToHashSet();
        var products = (await catalog.Products(HttpContext.RequestAborted))
            .Where(p => p.Product.ProductCategory.Any(tag => tags.Contains(tag.Identifier)))
            .Take(Math.Clamp(widget.Properties.Count, 1, 12))
            .ToList();

        return View("~/Views/Shared/Widgets/_Shelf.cshtml", new ShelfViewModel(category.CategoryPageTitle, category.GetUrl().RelativePath, products));
    }
}
