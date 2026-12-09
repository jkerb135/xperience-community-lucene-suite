using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;

using LuceneSuiteExample.Features.Pages;
using LuceneSuiteExample.Models;

using Microsoft.AspNetCore.Mvc;

[assembly: RegisterWebPageRoute(LandingPage.CONTENT_TYPE_NAME, typeof(LandingPageController))]
[assembly: RegisterWebPageRoute(CategoryPage.CONTENT_TYPE_NAME, typeof(CategoryPageController))]
[assembly: RegisterWebPageRoute(ProductPage.CONTENT_TYPE_NAME, typeof(ProductPageController))]
[assembly: RegisterWebPageRoute(JournalPage.CONTENT_TYPE_NAME, typeof(JournalPageController))]
[assembly: RegisterWebPageRoute(ArticlePage.CONTENT_TYPE_NAME, typeof(ArticlePageController))]

namespace LuceneSuiteExample.Features.Pages;

/// <summary>Renders Page Builder landing pages (home and search).</summary>
/// <param name="content">Retrieves the current page.</param>
public sealed class LandingPageController(IContentRetriever content) : Controller
{
    /// <summary>Returns the landing page view; 404 when the current page cannot be retrieved.</summary>
    public async Task<IActionResult> Index() =>
        await content.RetrieveCurrentPage<LandingPage>() is { } page ? View(page) : NotFound();
}

/// <summary>Renders a category page with the products tagged with its category.</summary>
/// <param name="catalog">Loads the catalog.</param>
/// <param name="content">Retrieves the current page.</param>
public sealed class CategoryPageController(Catalog catalog, IContentRetriever content) : Controller
{
    /// <summary>Returns the category view with its numbered product list; 404 when the page is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await content.RetrieveCurrentPage<CategoryPage>(new RetrieveCurrentPageParameters { LinkedItemsMaxLevel = 1 }, cancellationToken) is not { } page)
        {
            return NotFound();
        }

        var categories = page.CategoryPageCategory.Select(tag => tag.Identifier).ToHashSet();
        var products = (await catalog.Products(cancellationToken))
            .Where(item => item.Product.ProductCategory.Any(tag => categories.Contains(tag.Identifier)))
            .ToList();

        return View(new CategoryViewModel(page, products));
    }
}

/// <summary>Renders a product detail page.</summary>
/// <param name="catalog">Resolves tag names and the product's index number.</param>
/// <param name="content">Retrieves the current page with its product.</param>
public sealed class ProductPageController(Catalog catalog, IContentRetriever content) : Controller
{
    /// <summary>Returns the product view; 404 when the page or its product is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await content.RetrieveCurrentPage<ProductPage>(new RetrieveCurrentPageParameters { LinkedItemsMaxLevel = 1 }, cancellationToken) is not { } page
            || page.ProductPageProduct.FirstOrDefault() is not { } product)
        {
            return NotFound();
        }

        var item = (await catalog.Products(cancellationToken)).FirstOrDefault(p => p.Product.SystemFields.ContentItemID == product.SystemFields.ContentItemID);
        var projects = await catalog.TagNames(product.ProductProjects, cancellationToken);

        return View(new ProductViewModel(product, item?.Category ?? string.Empty, projects));
    }
}

/// <summary>Renders the journal index with its articles, newest first.</summary>
/// <param name="catalog">Loads the articles.</param>
/// <param name="content">Retrieves the current page.</param>
public sealed class JournalPageController(Catalog catalog, IContentRetriever content) : Controller
{
    /// <summary>Returns the journal view; 404 when the page is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        await content.RetrieveCurrentPage<JournalPage>(cancellationToken: cancellationToken) is { } page
            ? View(new JournalViewModel(page, await catalog.Articles(cancellationToken)))
            : NotFound();
}

/// <summary>Renders a journal article with the products it mentions.</summary>
/// <param name="catalog">Resolves product URLs and numbers.</param>
/// <param name="content">Retrieves the current page with its image and products.</param>
public sealed class ArticlePageController(Catalog catalog, IContentRetriever content) : Controller
{
    /// <summary>Returns the article view; 404 when the page is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await content.RetrieveCurrentPage<ArticlePage>(new RetrieveCurrentPageParameters { LinkedItemsMaxLevel = 2 }, cancellationToken) is not { } page)
        {
            return NotFound();
        }

        var linked = page.ArticleProducts.Select(p => p.SystemFields.ContentItemID).ToHashSet();
        var products = (await catalog.Products(cancellationToken)).Where(p => linked.Contains(p.Product.SystemFields.ContentItemID)).ToList();

        return View(new ArticleViewModel(page, products));
    }
}
