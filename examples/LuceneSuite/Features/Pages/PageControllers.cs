using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;
using Kentico.PageBuilder.Web.Mvc;
using Kentico.PageBuilder.Web.Mvc.PageTemplates;

using Heartwood.Features.Pages;
using Heartwood.Features.Search;
using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;
using Heartwood.Models;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Search;

[assembly: RegisterWebPageRoute(LandingPage.CONTENT_TYPE_NAME, typeof(LandingPageController))]
[assembly: RegisterWebPageRoute(CategoryPage.CONTENT_TYPE_NAME, typeof(CategoryPageController))]
[assembly: RegisterWebPageRoute(ProductPage.CONTENT_TYPE_NAME, typeof(ProductPageController))]
[assembly: RegisterWebPageRoute(JournalPage.CONTENT_TYPE_NAME, typeof(JournalPageController))]
[assembly: RegisterWebPageRoute(ArticlePage.CONTENT_TYPE_NAME, typeof(ArticlePageController))]

namespace Heartwood.Features.Pages;

/// <summary>Renders Page Builder landing pages (home and search).</summary>
/// <param name="content">Retrieves the current page.</param>
/// <param name="pageBuilder">Tells whether the current page uses a page template.</param>
public sealed class LandingPageController(IContentRetriever content, IPageBuilderDataContextRetriever pageBuilder) : Controller
{
    /// <summary>
    /// Returns the page's template with the page as its model, or the landing page view for a page without a template; 404 when the current page
    /// cannot be retrieved.
    /// </summary>
    public async Task<IActionResult> Index()
    {
        if (await content.RetrieveCurrentPage<LandingPage>() is not { } page)
        {
            return NotFound();
        }

        // Pages created before the Search page template existed have none and keep the plain view.
        return pageBuilder.Retrieve().Configuration.PageTemplate is null ? View(page) : new TemplateResult(page);
    }
}

/// <summary>Renders a category page: the products in its category, with brand, price, sort and (for some categories) project filters.</summary>
/// <param name="catalog">Resolves the page's category tags to their names.</param>
/// <param name="content">Retrieves the current page.</param>
/// <param name="search">Runs the shop's registered-filter search.</param>
public sealed class CategoryPageController(Catalog catalog, IContentRetriever content, FilterSearch search) : Controller
{
    /// <summary>Returns the category view with its filtered products; 404 when the page is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await content.RetrieveCurrentPage<CategoryPage>(new RetrieveCurrentPageParameters { LinkedItemsMaxLevel = 1 }, cancellationToken) is not { } page)
        {
            return NotFound();
        }

        // A page without a category lists nothing, rather than an unfiltered index.
        var categories = await catalog.TagNames(page.CategoryPageCategory, cancellationToken);
        if (categories.Count == 0)
        {
            return View(new CategoryViewModel(page, null));
        }

        // The page's own category is a filter value like any other, so filters can depend on it; the URL cannot replace it.
        var values = Request.Query
            .Where(pair => !string.Equals(pair.Key, HeartwoodSearches.CategoryFilter, StringComparison.OrdinalIgnoreCase))
            .Append(new(HeartwoodSearches.CategoryFilter, new StringValues([.. categories])));
        var shop = HeartwoodSearches.ShopFor(search.LanguageName);
        var results = await search.RunAsync(shop, values, new SuiteSearchRequest { IndexName = shop.IndexName },
            Url, Request.PathBase + Request.Path, HeartwoodSearches.CategoryFilter, cancellationToken);

        return View(new CategoryViewModel(page, results));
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

        // The page's own GUID is the item GUID the index stores for it, so a conversion credits the hit that linked here.
        return View(new ProductViewModel(product, item?.Category ?? string.Empty, projects, page.SystemFields.WebPageItemGUID));
    }
}

/// <summary>Renders the journal index: its articles, newest first, with date, year and project filters.</summary>
/// <param name="content">Retrieves the current page.</param>
/// <param name="search">Runs the journal's registered-filter search.</param>
public sealed class JournalPageController(IContentRetriever content, FilterSearch search) : Controller
{
    /// <summary>Request value of the journal's default sort.</summary>
    private const string DefaultSort = "newest";

    /// <summary>Returns the journal view; 404 when the page is missing.</summary>
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await content.RetrieveCurrentPage<JournalPage>(cancellationToken: cancellationToken) is not { } page)
        {
            return NotFound();
        }

        // Newest first unless the visitor picked another order.
        var values = Request.Query.ContainsKey("sort") ? Request.Query : Request.Query.Append(new("sort", DefaultSort));
        var journal = HeartwoodSearches.JournalFor(search.LanguageName);
        var articlesOnly = new SuiteSearchRequest
        {
            IndexName = journal.IndexName,
            Facets = new Dictionary<string, IReadOnlyList<string>> { [HeartwoodIndexingStrategy.TypeField] = [HeartwoodIndexingStrategy.ArticleType] },
        };

        return View(new JournalViewModel(page, await search.RunAsync(journal, values, articlesOnly, Url, Request.PathBase + Request.Path, cancellationToken: cancellationToken)));
    }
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
