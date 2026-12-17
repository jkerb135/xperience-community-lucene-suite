using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Websites;

using Kentico.Content.Web.Mvc;
using Kentico.Content.Web.Mvc.Routing;

using Heartwood.Models;

namespace Heartwood.Features.Pages;

/// <summary>A product page with its product, its catalog number (1-based, in tree order) and its category name.</summary>
/// <param name="Url">Relative URL of the product page.</param>
/// <param name="Product">The linked product.</param>
/// <param name="Category">Display name of the product's category.</param>
public sealed record CatalogProduct(string Url, Product Product, string Category);

/// <summary>A journal article with its URL.</summary>
/// <param name="Url">Relative URL of the article page.</param>
/// <param name="Article">The article page.</param>
public sealed record CatalogArticle(string Url, ArticlePage Article);

/// <summary>Reads the sample's catalog and journal through the content retriever (cached by Kentico per page and item).</summary>
/// <param name="content">Retrieves pages.</param>
/// <param name="taxonomy">Resolves tag display names.</param>
/// <param name="language">The page's language, which tag display names are read in.</param>
public sealed class Catalog(IContentRetriever content, ITaxonomyRetriever taxonomy, IPreferredLanguageRetriever language)
{
    /// <summary>Returns every product page with its product, numbered in content tree order.</summary>
    public async Task<IReadOnlyList<CatalogProduct>> Products(CancellationToken cancellationToken)
    {
        var pages = await content.RetrievePages<ProductPage>(
            new RetrievePagesParameters { LinkedItemsMaxLevel = 1 },
            query => query.OrderBy(nameof(WebPageFields.WebPageItemTreePath)),
            new RetrievalCacheSettings("products"),
            cancellationToken);

        var withProducts = pages.Where(page => page.ProductPageProduct.Any()).ToList();
        var categoryNames = await TagLookup(withProducts.SelectMany(page => page.ProductPageProduct.First().ProductCategory), cancellationToken);

        return withProducts.Select(page =>
        {
            var product = page.ProductPageProduct.First();
            string category = product.ProductCategory.Select(tag => categoryNames.GetValueOrDefault(tag.Identifier)).FirstOrDefault(name => name is not null) ?? string.Empty;
            return new CatalogProduct(page.GetUrl().RelativePath, product, category);
        }).ToList();
    }

    /// <summary>Returns every journal article, newest first.</summary>
    public async Task<IReadOnlyList<CatalogArticle>> Articles(CancellationToken cancellationToken)
    {
        var pages = await content.RetrievePages<ArticlePage>(
            new RetrievePagesParameters { LinkedItemsMaxLevel = 2 },
            query => query.OrderBy(OrderByColumn.Desc(nameof(ArticlePage.ArticleDate))),
            new RetrievalCacheSettings("articles"),
            cancellationToken);

        return pages.Select(page => new CatalogArticle(page.GetUrl().RelativePath, page)).ToList();
    }

    /// <summary>Returns the display names of <paramref name="tags"/>, in tag order; empty for no tags.</summary>
    public async Task<IReadOnlyList<string>> TagNames(IEnumerable<TagReference> tags, CancellationToken cancellationToken) =>
        [.. (await TagLookup(tags, cancellationToken)).Values];

    /// <summary>Maps tag identifiers to display names in the page's language; Kentico gives a tag's default title where it has no title in that language.</summary>
    private async Task<Dictionary<Guid, string>> TagLookup(IEnumerable<TagReference> tags, CancellationToken cancellationToken)
    {
        var identifiers = tags.Select(tag => tag.Identifier).Distinct().ToList();
        return identifiers.Count == 0
            ? []
            : (await taxonomy.RetrieveTags(identifiers, language.Get(), cancellationToken)).ToDictionary(tag => tag.Identifier, tag => tag.Title);
    }
}

/// <summary>Registers the sample's page features.</summary>
public static class CatalogRegistration
{
    /// <summary>Adds <see cref="Catalog"/> as a scoped service.</summary>
    public static IServiceCollection AddHeartwoodCatalog(this IServiceCollection services) => services.AddScoped<Catalog>();
}
