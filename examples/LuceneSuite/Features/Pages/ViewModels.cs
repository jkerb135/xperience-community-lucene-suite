using LuceneSuiteExample.Models;

namespace LuceneSuiteExample.Features.Pages;

/// <summary>A category page and the products in its category.</summary>
/// <param name="Page">The category page.</param>
/// <param name="Products">Products tagged with the page's category, in catalog order.</param>
public sealed record CategoryViewModel(CategoryPage Page, IReadOnlyList<CatalogProduct> Products);

/// <summary>A product with the details its page shows.</summary>
/// <param name="Product">The product.</param>
/// <param name="Category">Category display name.</param>
/// <param name="Projects">Project type display names.</param>
public sealed record ProductViewModel(Product Product, string Category, IReadOnlyList<string> Projects);

/// <summary>The journal page and its articles.</summary>
/// <param name="Page">The journal page.</param>
/// <param name="Articles">Articles, newest first.</param>
public sealed record JournalViewModel(JournalPage Page, IReadOnlyList<CatalogArticle> Articles);

/// <summary>An article and the products it links to.</summary>
/// <param name="Page">The article page.</param>
/// <param name="Products">Linked products with their URLs and numbers.</param>
public sealed record ArticleViewModel(ArticlePage Page, IReadOnlyList<CatalogProduct> Products);
