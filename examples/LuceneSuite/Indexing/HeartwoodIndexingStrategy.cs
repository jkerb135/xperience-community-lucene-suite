using CMS.ContentEngine;
using CMS.Websites;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Heartwood.Models;

using Lucene.Net.Documents;
using Lucene.Net.Facet;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

namespace Heartwood.Indexing;

/// <summary>
/// Indexes product pages (with their linked product flattened in) and journal articles into one
/// <see cref="IndexName"/> index as <see cref="HeartwoodDocument"/>s, with the stored fields and facets the storefront and header search read.
/// Both page types use the Listing card reusable field schema (<see cref="IListingCard"/>): a card title, summary or image set on the page
/// replaces the stored title, summary or image of its document. Each document records who may see it: the page's own membership access, as
/// Kentico's page check uses it. Secured linked items (a product, an image) are checked separately by Kentico, so their content is left out
/// of the page's document. Secured pages are indexed only when <c>CMSLuceneSearch:IncludeSecuredItems</c> is on. Prices are those of the
/// page language's <see cref="HeartwoodMarket"/>, so the same strategy writes the UK market's index from the British English pages, in pounds,
/// and leaves out the products the market does not sell. With an embedding generator registered, each document also holds the embedding of its
/// title and body, for the Hybrid ranking method.
/// </summary>
/// <param name="contentRetriever">Retrieves the indexed pages with their linked items.</param>
/// <param name="executor">Runs the reverse lookup from a changed product to the pages that link it.</param>
/// <param name="taxonomy">Resolves tag identifiers to display names for facet values.</param>
/// <param name="searchOptions">Kentico Lucene's options; they say whether secured pages are indexed.</param>
/// <param name="suiteOptions">The Suite's options; their semantic settings say whether secured pages are embedded.</param>
/// <param name="logger">Receives the writer's warnings about a secured page written without access and a document written without an embedding.</param>
/// <param name="embeddings">The site's embedding generator, or null when none is registered and documents are written without embeddings.</param>
public sealed class HeartwoodIndexingStrategy(
    IContentRetriever contentRetriever,
    IContentQueryExecutor executor,
    ITaxonomyRetriever taxonomy,
    IOptions<LuceneSearchOptions> searchOptions,
    IOptions<SuiteSearchOptions> suiteOptions,
    ILogger<HeartwoodIndexingStrategy> logger,
    IEmbeddingGenerator<string, Embedding<float>>? embeddings = null) : DefaultLuceneIndexingStrategy
{
    /// <summary>Name of the store's index of English and German pages.</summary>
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
    private readonly SuiteDocumentWriter<HeartwoodDocument> writer = new() { IncludeContentTypeFacet = true, Logger = logger, Embeddings = embeddings, Semantic = suiteOptions.Value.Semantic };

    /// <summary>Returns the facet configuration of <see cref="HeartwoodDocument"/>, with Category and Project multi-valued.</summary>
    public override FacetsConfig FacetsConfigFactory() => writer.CreateFacetsConfig();

    /// <summary>
    /// Maps a product page or article page to a document. Returns null for every other item, including the
    /// reusable product itself: products are indexed only through the pages that link them.
    /// </summary>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="context">The index the document is for.</param>
    /// <param name="cancellationToken">Cancels the content queries and the embedding request.</param>
    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventWebPageItemModel page)
        {
            return null;
        }

        IWebPageFieldsSource? retrieved = page.ContentTypeName switch
        {
            ProductPage.CONTENT_TYPE_NAME => await GetPage<ProductPage>(page, cancellationToken),
            ArticlePage.CONTENT_TYPE_NAME => await GetPage<ArticlePage>(page, cancellationToken),
            _ => null
        };

        return await Map(retrieved, item, cancellationToken);
    }

    /// <summary>
    /// Writes the document of a retrieved product page (with its first linked product that is not secured) or article page. Returns null for
    /// any other page, a product page with neither such a product nor a listing card title, a product page whose product has no price in the
    /// page language's market, and, while secured items are not indexed, a secured page.
    /// </summary>
    /// <param name="page">The retrieved page, or null when it was not found.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="cancellationToken">Cancels the tag queries and the embedding request.</param>
    internal async Task<Document?> Map(IWebPageFieldsSource? page, IIndexEventItemModel item, CancellationToken cancellationToken = default)
    {
        HeartwoodDocument? document = page switch
        {
            ProductPage productPage => await MapProduct(
                productPage, productPage.ProductPageProduct?.FirstOrDefault(product => !SuiteAccess.IsSecured(product)), item.LanguageName, cancellationToken),
            ArticlePage article => await MapArticle(article, item.LanguageName, cancellationToken),
            _ => null
        };

        // Until secured items are indexed there is no access filter on searches, so secured pages stay out.
        return document is null || (document.Access != SuiteAccess.Public && !searchOptions.Value.IncludeSecuredItems)
            ? null
            : await writer.WriteAsync(document, item, cancellationToken);
    }

    /// <summary>
    /// When a reusable product changes, returns the product pages that link it so their documents are rebuilt;
    /// without this override Kentico only reindexes the product item, which maps to no document.
    /// </summary>
    /// <param name="changedItem">The reusable item that changed.</param>
    /// <param name="context">The index being updated.</param>
    /// <param name="cancellationToken">Cancels the content query.</param>
    public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)
    {
        var query = new ContentItemQueryBuilder()
            .ForContentType(ProductPage.CONTENT_TYPE_NAME, type => type
                .ForWebsite(HeartwoodConstants.ChannelName)
                .Linking(nameof(ProductPage.ProductPageProduct), [changedItem.ItemID]))
            .InLanguage(changedItem.LanguageName);

        // Secured pages too: one that may not be indexed then maps to no document, which removes it.
        var pages = await executor.GetWebPageResult(query, row => row, new ContentQueryExecutionOptions { ForPreview = false, IncludeSecuredItems = true }, cancellationToken);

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

    /// <summary>
    /// Builds the document of a product page from its linked product, with the page's listing card overrides and the price of the market of
    /// <paramref name="languageName"/>; without a product (none linked, or only secured ones) it holds the listing card text alone, and is null
    /// when the card has no title. Null too when the product has no price in the market, which does not sell it.
    /// </summary>
    private async Task<HeartwoodDocument?> MapProduct(ProductPage page, Product? product, string languageName, CancellationToken cancellationToken)
    {
        var market = HeartwoodMarket.For(languageName);
        decimal? price = product is null ? null : market.Price(product);
        return (product is null && string.IsNullOrWhiteSpace(page.ListingCardTitle)) || (product is not null && price is null) ? null : new()
        {
            Access = SuiteAccess.Of(page),
            Title = CardText(page.ListingCardTitle, product?.ProductName),
            Body = product is null ? null : $"{product.ProductBrand} {product.ProductSummary} {product.ProductDescription}",
            Summary = CardText(page.ListingCardSummary, product?.ProductSummary) ?? string.Empty,
            Image = CardImage(page) ?? ImageUrl(product?.ProductImage),
            Price = price,
            CurrencySymbol = price is null ? null : market.Symbol,
            Sku = product?.ProductSku,
            InStock = product?.ProductInStock,
            // The date field holds a calendar day; it is indexed as midnight UTC so day boundaries match the filter's UTC cutoff.
            AddedOn = product is null ? null : DateTime.SpecifyKind(product.ProductAddedOn.Date, DateTimeKind.Utc),
            Type = ProductType,
            Brand = product?.ProductBrand,
            PriceRange = price is { } value ? market.PriceBucket(value) : null,
            Category = await TagTitles(product?.ProductCategory, languageName, cancellationToken),
            Projects = await TagTitles(product?.ProductProjects, languageName, cancellationToken),
        };
    }

    /// <summary>Builds the document of a journal article, with its listing card overrides.</summary>
    private async Task<HeartwoodDocument> MapArticle(ArticlePage article, string languageName, CancellationToken cancellationToken) => new()
    {
        Access = SuiteAccess.Of(article),
        Title = CardText(article.ListingCardTitle, article.ArticleTitle),
        Body = $"{article.ArticleSummary} {article.ArticleBody}",
        Summary = CardText(article.ListingCardSummary, article.ArticleSummary) ?? string.Empty,
        Image = CardImage(article) ?? ImageUrl(Unsecured(article.ArticleImage)?.ImageFile),
        Published = article.ArticleDate,
        Type = ArticleType,
        Projects = await TagTitles(article.ArticleProjects, languageName, cancellationToken),
    };

    /// <summary>The listing card text when the page sets it (not blank), else the content type's own value.</summary>
    /// <param name="card">The page's listing card field.</param>
    /// <param name="own">The content type's own field.</param>
    private static string? CardText(string? card, string? own) => string.IsNullOrWhiteSpace(card) ? own : card;

    /// <summary>
    /// The relative URL of the file of the page's listing card image (a linked reusable <see cref="Image"/>), or null when the page sets none
    /// or the file has no URL. The image is loaded with the page, as a linked item; a secured image is left out.
    /// </summary>
    /// <param name="card">The page, through its listing card fields.</param>
    private static string? CardImage(IListingCard card) => ImageUrl(Unsecured(card.ListingCardImage)?.ImageFile);

    /// <summary>The first of <paramref name="images"/> that is not secured, or null when there is none.</summary>
    private static Image? Unsecured(IEnumerable<Image>? images) => images?.FirstOrDefault(image => !SuiteAccess.IsSecured(image));

    /// <summary>The relative URL of <paramref name="asset"/>, or null when the asset or its URL is missing.</summary>
    private static string? ImageUrl(ContentItemAsset? asset) => asset?.Url is { Length: > 0 } path ? path : null;

    /// <summary>The display names of <paramref name="tags"/> in <paramref name="languageName"/>, used as facet values; empty when there are none.</summary>
    private async Task<string[]> TagTitles(IEnumerable<TagReference>? tags, string languageName, CancellationToken cancellationToken)
    {
        var identifiers = tags?.Select(tag => tag.Identifier).ToList() ?? [];
        return identifiers.Count == 0 ? [] : [.. (await taxonomy.RetrieveTags(identifiers, languageName, cancellationToken)).Select(tag => tag.Title)];
    }

    /// <summary>
    /// Retrieves one live page without caching, with its linked items up to two levels deep: a product page's product, an article's image
    /// and the listing card image. Secured pages and linked items are included, so their access is known; <see cref="Map"/> decides what is indexed.
    /// </summary>
    private async Task<T?> GetPage<T>(IndexEventWebPageItemModel page, CancellationToken cancellationToken)
        where T : IWebPageFieldsSource, new()
    {
        var result = await contentRetriever.RetrievePagesByGuids<T>(
            [page.ItemGuid],
            new RetrievePagesParameters
            {
                LanguageName = page.LanguageName,
                LinkedItemsMaxLevel = 2,
                ChannelName = page.WebsiteChannelName,
                IsForPreview = false,
                IncludeSecuredItems = true
            },
            RetrievePagesQueryParameters.Default,
            RetrievalCacheSettings.CacheDisabled,
            cancellationToken);

        return result.FirstOrDefault();
    }
}
