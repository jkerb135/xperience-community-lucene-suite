using Heartwood.Features.Search;
using Heartwood.Models;

namespace Heartwood.Features.Pages;

/// <summary>A category page and the products in its category.</summary>
/// <param name="Page">The category page.</param>
/// <param name="Results">The filtered products; null when the page has no category.</param>
public sealed record CategoryViewModel(CategoryPage Page, FilterResultsView? Results);

/// <summary>A product with the details its page shows.</summary>
/// <param name="Product">The product.</param>
/// <param name="Category">Category display name.</param>
/// <param name="Projects">Project type display names.</param>
/// <param name="ItemGuid">The product page's web page item GUID, which the index stores as the hit's item GUID.</param>
public sealed record ProductViewModel(Product Product, string Category, IReadOnlyList<string> Projects, Guid ItemGuid);

/// <summary>The journal page and its articles.</summary>
/// <param name="Page">The journal page.</param>
/// <param name="Results">The filtered articles, newest first by default.</param>
public sealed record JournalViewModel(JournalPage Page, FilterResultsView Results);

/// <summary>An article and the products it links to.</summary>
/// <param name="Page">The article page.</param>
/// <param name="Products">Linked products with their URLs and numbers.</param>
public sealed record ArticleViewModel(ArticlePage Page, IReadOnlyList<CatalogProduct> Products);
