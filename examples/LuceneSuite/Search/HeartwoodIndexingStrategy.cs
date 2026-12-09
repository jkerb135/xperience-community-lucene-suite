using System.Globalization;

using CMS.ContentEngine;
using CMS.Websites;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using LuceneSuiteExample.Models;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

namespace LuceneSuiteExample.Search;

/// <summary>
/// Indexes product pages (with their linked product flattened in) and journal articles into one
/// <see cref="IndexName"/> index, with the stored fields and facets the storefront and autocomplete read.
/// </summary>
/// <param name="contentRetriever">Retrieves the indexed pages with their linked items.</param>
/// <param name="executor">Runs the reverse lookup from a changed product to the pages that link it.</param>
/// <param name="taxonomy">Resolves tag identifiers to display names for facet values.</param>
public sealed class HeartwoodIndexingStrategy(
    IContentRetriever contentRetriever,
    IContentQueryExecutor executor,
    ITaxonomyRetriever taxonomy) : DefaultLuceneIndexingStrategy
{
    /// <summary>Name of the sample's single index.</summary>
    public const string IndexName = "Heartwood";

    /// <summary>Name the strategy is registered under.</summary>
    public const string StrategyName = "Heartwood";

    /// <summary>Full-text title field (stored), weighted highest.</summary>
    public const string TitleField = "Title";

    /// <summary>Full-text body field (not stored).</summary>
    public const string BodyField = "Body";

    /// <summary>Stored summary shown under a result.</summary>
    public const string SummaryField = "Summary";

    /// <summary>Stored relative image URL.</summary>
    public const string ImageField = "Image";

    /// <summary>Stored, formatted price (products only).</summary>
    public const string PriceField = "Price";

    /// <summary>Stored and faceted kind of hit: <see cref="ProductType"/> or <see cref="ArticleType"/>.</summary>
    public const string TypeField = "Type";

    /// <summary>Facet dimension: product category.</summary>
    public const string CategoryFacet = "Category";

    /// <summary>Facet dimension: project types (multi-valued).</summary>
    public const string ProjectFacet = "Project";

    /// <summary>Facet dimension: brand.</summary>
    public const string BrandFacet = "Brand";

    /// <summary>Facet dimension: price bucket.</summary>
    public const string PriceRangeFacet = "Price range";

    /// <summary>Value of <see cref="TypeField"/> for product pages.</summary>
    public const string ProductType = "Product";

    /// <summary>Value of <see cref="TypeField"/> for journal articles.</summary>
    public const string ArticleType = "Journal";

    private static readonly FacetsConfig facets = CreateFacets();

    /// <summary>Returns the shared facet configuration; Project is multi-valued because products carry several.</summary>
    public override FacetsConfig FacetsConfigFactory() => facets;

    /// <summary>
    /// Maps a product page or article page to a document. Returns null for every other item, including the
    /// reusable product itself: products are indexed only through the pages that link them.
    /// </summary>
    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item)
    {
        if (item is not IndexEventWebPageItemModel page)
        {
            return null;
        }

        return page.ContentTypeName switch
        {
            ProductPage.CONTENT_TYPE_NAME => await GetPage<ProductPage>(page) is { } productPage
                && productPage.ProductPageProduct?.FirstOrDefault() is { } product
                    ? await MapProduct(product, page.LanguageName)
                    : null,
            ArticlePage.CONTENT_TYPE_NAME => await GetPage<ArticlePage>(page) is { } article
                ? await MapArticle(article, page.LanguageName)
                : null,
            _ => null
        };
    }

    /// <summary>
    /// When a reusable product changes, returns the product pages that link it so their documents are rebuilt;
    /// without this override Kentico only reindexes the product item, which maps to no document.
    /// </summary>
    public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem)
    {
        var query = new ContentItemQueryBuilder()
            .ForContentType(ProductPage.CONTENT_TYPE_NAME, type => type
                .ForWebsite(HeartwoodConstants.ChannelName)
                .Linking(nameof(ProductPage.ProductPageProduct), [changedItem.ItemID]))
            .InLanguage(changedItem.LanguageName);

        var pages = await executor.GetWebPageResult(query, row => row, new ContentQueryExecutionOptions { ForPreview = false });

        return pages.Select(page => new IndexEventWebPageItemModel(
            page.WebPageItemID,
            page.WebPageItemGUID,
            changedItem.LanguageName,
            ProductPage.CONTENT_TYPE_NAME,
            page.WebPageItemName,
            page.ContentItemIsSecured,
            page.ContentItemContentTypeID,
            page.ContentItemCommonDataContentLanguageID,
            HeartwoodConstants.ChannelName,
            page.WebPageItemTreePath,
            page.WebPageItemOrder)).ToList();
    }

    /// <summary>Builds the document of a product page from its linked product.</summary>
    private async Task<Document> MapProduct(Product product, string languageName)
    {
        var document = new Document
        {
            new TextField(TitleField, product.ProductName, Field.Store.YES),
            new TextField(BodyField, $"{product.ProductBrand} {product.ProductSummary} {product.ProductDescription}", Field.Store.NO),
            new StoredField(SummaryField, product.ProductSummary ?? string.Empty),
            new StoredField(PriceField, product.ProductPrice.ToString("C0", CultureInfo.GetCultureInfo("en-US"))),
            new StoredField(TypeField, ProductType),
            new FacetField(TypeField, ProductType),
            new FacetField(BrandFacet, product.ProductBrand),
            new FacetField(PriceRangeFacet, PriceBucket(product.ProductPrice))
        };

        AddImage(document, product.ProductImage);
        await AddTags(document, CategoryFacet, product.ProductCategory, languageName);
        await AddTags(document, ProjectFacet, product.ProductProjects, languageName);

        return document;
    }

    /// <summary>Builds the document of a journal article.</summary>
    private async Task<Document> MapArticle(ArticlePage article, string languageName)
    {
        var document = new Document
        {
            new TextField(TitleField, article.ArticleTitle, Field.Store.YES),
            new TextField(BodyField, $"{article.ArticleSummary} {article.ArticleBody}", Field.Store.NO),
            new StoredField(SummaryField, article.ArticleSummary ?? string.Empty),
            new StoredField(TypeField, ArticleType),
            new FacetField(TypeField, ArticleType)
        };

        AddImage(document, article.ArticleImage?.FirstOrDefault()?.ImageFile);
        await AddTags(document, ProjectFacet, article.ArticleProjects, languageName);

        return document;
    }

    /// <summary>Stores the relative URL of <paramref name="asset"/>; adds nothing when the asset is missing.</summary>
    private static void AddImage(Document document, ContentItemAsset? asset)
    {
        if (asset?.Url is { Length: > 0 } path)
        {
            document.Add(new StoredField(ImageField, path));
        }
    }

    /// <summary>Adds one facet value per tag, using the tag's display name in <paramref name="languageName"/>.</summary>
    private async Task AddTags(Document document, string dimension, IEnumerable<TagReference>? tags, string languageName)
    {
        var identifiers = tags?.Select(tag => tag.Identifier).ToList() ?? [];
        if (identifiers.Count == 0)
        {
            return;
        }

        foreach (var tag in await taxonomy.RetrieveTags(identifiers, languageName))
        {
            document.Add(new FacetField(dimension, tag.Title));

            // Facet values are not retrievable from hits; the category is also stored for the autocomplete view.
            if (dimension == CategoryFacet)
            {
                document.Add(new StoredField(CategoryFacet, tag.Title));
            }
        }
    }

    /// <summary>Price facet buckets, as display strings so they facet like any other value.</summary>
    private static string PriceBucket(decimal price) => price switch
    {
        < 50 => "Under $50",
        < 150 => "$50 – $149",
        < 300 => "$150 – $299",
        _ => "$300 and up"
    };

    /// <summary>Retrieves one live page with its linked items one level deep, without caching.</summary>
    private async Task<T?> GetPage<T>(IndexEventWebPageItemModel page)
        where T : IWebPageFieldsSource, new()
    {
        var result = await contentRetriever.RetrievePagesByGuids<T>(
            [page.ItemGuid],
            new RetrievePagesParameters
            {
                LanguageName = page.LanguageName,
                LinkedItemsMaxLevel = 2,
                ChannelName = page.WebsiteChannelName,
                IsForPreview = false
            },
            RetrievePagesQueryParameters.Default,
            RetrievalCacheSettings.CacheDisabled);

        return result.FirstOrDefault();
    }

    /// <summary>Creates the facet configuration with the multi-valued dimension declared.</summary>
    private static FacetsConfig CreateFacets()
    {
        var config = new FacetsConfig();
        config.SetMultiValued(ProjectFacet, true);

        return config;
    }
}
