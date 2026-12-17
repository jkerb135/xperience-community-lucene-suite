using CMS.ContentEngine;
using CMS.Websites;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Heartwood.Models;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Indexing;

/// <summary>
/// Indexes product pages (with their linked product flattened in) and journal articles into one
/// <see cref="IndexName"/> index as <see cref="HeartwoodDocument"/>s, with the stored fields and facets the storefront and header search read.
/// Both page types use the Listing card reusable field schema (<see cref="IListingCard"/>): a card title, summary or image set on the page
/// replaces the stored title, summary or image of its document.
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
    public const string TitleField = nameof(HeartwoodDocument.Title);

    /// <summary>Full-text body field (not stored).</summary>
    public const string BodyField = nameof(HeartwoodDocument.Body);

    /// <summary>Stored and faceted kind of hit: <see cref="ProductType"/> or <see cref="ArticleType"/>.</summary>
    public const string TypeField = nameof(HeartwoodDocument.Type);

    /// <summary>Facet dimension: project types (multi-valued).</summary>
    public const string ProjectFacet = "Project";

    /// <summary>Facet dimension: price bucket.</summary>
    public const string PriceRangeFacet = "Price range";

    /// <summary>Value of <see cref="TypeField"/> for product pages.</summary>
    public const string ProductType = "Product";

    /// <summary>Value of <see cref="TypeField"/> for journal articles.</summary>
    public const string ArticleType = "Journal";

    // An instance field: an invalid document class then fails each index run with a clear error instead of breaking the strategy type.
    // The content type facet lets the filter search show product-only filters only when products are in the results.
    private readonly SuiteDocumentWriter<HeartwoodDocument> writer = new() { IncludeContentTypeFacet = true };

    /// <summary>Returns the facet configuration of <see cref="HeartwoodDocument"/>, with Category and Project multi-valued.</summary>
    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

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
                    ? writer.Write(await MapProduct(productPage, product, page.LanguageName), item)
                    : null,
            ArticlePage.CONTENT_TYPE_NAME => await GetPage<ArticlePage>(page) is { } article
                ? writer.Write(await MapArticle(article, page.LanguageName), item)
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

    /// <summary>Builds the document of a product page from its linked product, with the page's listing card overrides.</summary>
    private async Task<HeartwoodDocument> MapProduct(ProductPage page, Product product, string languageName) => new()
    {
        Title = CardText(page.ListingCardTitle, product.ProductName),
        Body = $"{product.ProductBrand} {product.ProductSummary} {product.ProductDescription}",
        Summary = CardText(page.ListingCardSummary, product.ProductSummary) ?? string.Empty,
        Image = CardImage(page) ?? ImageUrl(product.ProductImage),
        Price = product.ProductPrice,
        Sku = product.ProductSku,
        InStock = product.ProductInStock,
        // The date field holds a calendar day; it is indexed as midnight UTC so day boundaries match the filter's UTC cutoff.
        AddedOn = DateTime.SpecifyKind(product.ProductAddedOn.Date, DateTimeKind.Utc),
        Type = ProductType,
        Brand = product.ProductBrand,
        PriceRange = PriceBucket(product.ProductPrice),
        Category = await TagTitles(product.ProductCategory, languageName),
        Projects = await TagTitles(product.ProductProjects, languageName),
    };

    /// <summary>Builds the document of a journal article, with its listing card overrides.</summary>
    private async Task<HeartwoodDocument> MapArticle(ArticlePage article, string languageName) => new()
    {
        Title = CardText(article.ListingCardTitle, article.ArticleTitle),
        Body = $"{article.ArticleSummary} {article.ArticleBody}",
        Summary = CardText(article.ListingCardSummary, article.ArticleSummary) ?? string.Empty,
        Image = CardImage(article) ?? ImageUrl(article.ArticleImage?.FirstOrDefault()?.ImageFile),
        Published = article.ArticleDate,
        Type = ArticleType,
        Projects = await TagTitles(article.ArticleProjects, languageName),
    };

    /// <summary>The listing card text when the page sets it (not blank), else the content type's own value.</summary>
    /// <param name="card">The page's listing card field.</param>
    /// <param name="own">The content type's own field.</param>
    private static string? CardText(string? card, string? own) => string.IsNullOrWhiteSpace(card) ? own : card;

    /// <summary>
    /// The relative URL of the file of the page's listing card image (a linked reusable <see cref="Image"/>), or null when the page sets none
    /// or the file has no URL. The image is loaded with the page, as a linked item.
    /// </summary>
    /// <param name="card">The page, through its listing card fields.</param>
    private static string? CardImage(IListingCard card) => ImageUrl(card.ListingCardImage?.FirstOrDefault()?.ImageFile);

    /// <summary>The relative URL of <paramref name="asset"/>, or null when the asset or its URL is missing.</summary>
    private static string? ImageUrl(ContentItemAsset? asset) => asset?.Url is { Length: > 0 } path ? path : null;

    /// <summary>The display names of <paramref name="tags"/> in <paramref name="languageName"/>, used as facet values; empty when there are none.</summary>
    private async Task<string[]> TagTitles(IEnumerable<TagReference>? tags, string languageName)
    {
        var identifiers = tags?.Select(tag => tag.Identifier).ToList() ?? [];
        return identifiers.Count == 0 ? [] : [.. (await taxonomy.RetrieveTags(identifiers, languageName)).Select(tag => tag.Title)];
    }

    /// <summary>Price facet buckets, as display strings so they facet like any other value.</summary>
    private static string PriceBucket(decimal price) => price switch
    {
        < 50 => "Under $50",
        < 150 => "$50 – $149",
        < 300 => "$150 – $299",
        _ => "$300 and up"
    };

    /// <summary>
    /// Retrieves one live page without caching, with its linked items up to two levels deep: a product page's product, an article's image
    /// and the listing card image.
    /// </summary>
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
}
