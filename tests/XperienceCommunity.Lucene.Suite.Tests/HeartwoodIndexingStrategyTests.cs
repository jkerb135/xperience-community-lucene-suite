using CMS.ContentEngine;
using CMS.Websites;

using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;
using Heartwood.Models;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's indexing strategy mapping retrieved product pages with membership access, as Kentico's page check applies it.</summary>
public sealed class HeartwoodIndexingStrategyTests
{
    private const string ProductText = "Payroll handbook";

    // Bug: a role-secured page is indexed as open to any member, its access is narrowed or widened by its product's, or secured pages are
    // indexed (and searchable by everyone) while secured items are off and no search filters by access.
    [Theory]
    [InlineData(true, true, new[] { "role:HR", "role:Billing" })]
    [InlineData(true, false, null)]
    [InlineData(false, false, new[] { "public" })]
    public async Task ProductPage_HasThePagesOwnAccess(bool pageSecured, bool includeSecured, string[]? tokens)
    {
        var document = await Map(Page(pageSecured, productSecured: false, cardTitle: null), pageSecured, includeSecured);

        Assert.Equal(tokens, document?.GetValues(SuiteAccess.FieldName));
        Assert.True(document is null || Text(document).Contains(ProductText));
    }

    // Bug: a secured product's text is searchable through the page that links it, by visitors Kentico would show the page without it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecuredLinkedProduct_IsLeftOutOfThePageDocument_ThePageKeepsItsAccess(bool pageSecured)
    {
        var document = await Map(Page(pageSecured, productSecured: true, cardTitle: "Staff handbook"), pageSecured, includeSecured: true);

        Assert.NotNull(document);
        Assert.Contains("Staff handbook", Text(document));
        Assert.DoesNotContain(ProductText, Text(document));
        Assert.Equal(pageSecured ? ["role:HR", "role:Billing"] : ["public"], document.GetValues(SuiteAccess.FieldName));
        Assert.Null(await Map(Page(pageSecured, productSecured: true, cardTitle: null), pageSecured, includeSecured: true));
    }

    // Bug: the British English category and journal pages search the dollar index, which holds no en-GB page, and list nothing.
    [Theory]
    [InlineData("en-GB", "HeartwoodUK")]
    [InlineData("en", "Heartwood")]
    [InlineData("de", "Heartwood")]
    public void CategoryAndJournalPages_SearchTheirMarketsIndex(string language, string indexName)
    {
        Assert.Equal(indexName, HeartwoodSearches.ShopFor(language).IndexName);
        Assert.Equal(indexName, HeartwoodSearches.JournalFor(language).IndexName);
    }

    // Bug: a British English page is priced in dollars or dollar buckets, lists a product the UK does not sell, or an English or German page
    // is priced in pounds or loses that product.
    [Theory]
    [InlineData(105, 105d, "£", "£40 – £119")]
    [InlineData(0, null, null, null)]
    public async Task BritishEnglishPage_IsPricedInPounds_AndLeavesOutAProductWithoutAGbpPrice(int gbp, double? price, string? symbol, string? bucket)
    {
        var page = Page(pageSecured: false, productSecured: false, cardTitle: null);
        page.ProductPageProduct.Single().ProductPrice = 129;
        page.ProductPageProduct.Single().ProductPriceGBP = gbp;

        var british = await Map(page, pageSecured: false, includeSecured: false, language: "en-GB");

        Assert.Equal((price, symbol, bucket), (british?.GetField("Price").GetDoubleValue(), british?.Get("CurrencySymbol"), british?.GetField(HeartwoodIndexingStrategy.PriceRangeFacet).GetStringValue()));
        foreach (string language in new[] { "en", "de" })
        {
            var other = await Map(page, pageSecured: false, includeSecured: false, language: language);
            Assert.Equal((129d, "$", "$50 – $149"), (other!.GetField("Price").GetDoubleValue(), other.Get("CurrencySymbol"), other.GetField(HeartwoodIndexingStrategy.PriceRangeFacet).GetStringValue()));
        }
    }

    // Bug: English pages are written to the British English index (or British English pages to the main one), so a search there shows the
    // other language's text and prices.
    [Fact]
    public void EachMarketsIndex_HoldsOnlyItsOwnLanguages()
    {
        string[] site = ["en", "de", "en-GB"];

        Assert.Equal(["en", "de"], HeartwoodMarket.UnitedStates.Languages(site));
        Assert.Equal(["en-GB"], HeartwoodMarket.UnitedKingdom.Languages(site));
    }

    // Bug: a site with an embedding generator gets no embeddings for its products (the title and body are not marked for embedding, or the
    // strategy writes without the generator), or a site without one fails to index.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProductPage_HoldsTheEmbeddingOfItsText_OnlyWithAGenerator(bool registered)
    {
        var embeddings = new FakeEmbeddings(_ => [1, 0]);

        var document = await Map(Page(pageSecured: false, productSecured: false, cardTitle: null), pageSecured: false, includeSecured: false, embeddings: registered ? embeddings : null);

        Assert.Equal(registered, document!.GetField(SuiteEmbedding.FieldName) is not null);
        Assert.Equal(registered ? 1 : 0, embeddings.Calls.Count(call => call.Text.Contains(ProductText) && call.Purpose == SuiteEmbeddingPurpose.Document));
    }

    /// <summary>A product page secured to HR and Billing (or public), linking one product secured to HR (or public).</summary>
    private static ProductPage Page(bool pageSecured, bool productSecured, string? cardTitle) => new()
    {
        ListingCardTitle = cardTitle!,
        SystemFields = new WebPageFields { ContentItemIsSecured = pageSecured, ContentItemRequiredMemberRoleNames = pageSecured ? ["HR", "Billing"] : [] },
        ProductPageProduct =
        [
            new Product
            {
                ProductName = ProductText,
                ProductDescription = ProductText,
                SystemFields = new ContentItemFields { ContentItemIsSecured = productSecured, ContentItemRequiredMemberRoleNames = productSecured ? ["HR"] : [] },
            },
        ],
    };

    /// <summary>Maps <paramref name="page"/> in <paramref name="language"/> as the strategy does after retrieving it, with <paramref name="embeddings"/> as the site's generator.</summary>
    private static Task<Document?> Map(
        ProductPage page, bool pageSecured, bool includeSecured, string language = "en", IEmbeddingGenerator<string, Embedding<float>>? embeddings = null)
    {
        var options = Options.Create(new LuceneSearchOptions { IncludeSecuredItems = includeSecured });
        var strategy = new HeartwoodIndexingStrategy(null!, null!, null!, options, NullLogger<HeartwoodIndexingStrategy>.Instance, TestAccess.Embeddings(embeddings));
        var item = new IndexEventWebPageItemModel(1, Guid.NewGuid(), language, ProductPage.CONTENT_TYPE_NAME, "payroll", pageSecured, 1, 1, "Heartwood", "/shop/payroll", 0);
        return strategy.Map(page, item, TestAccess.For(HeartwoodIndexingStrategy.IndexName));
    }

    /// <summary>Every string value of the document, stored or not.</summary>
    private static string Text(Document document) => string.Join(" ", document.Fields.Select(field => field.GetStringValue()));
}
