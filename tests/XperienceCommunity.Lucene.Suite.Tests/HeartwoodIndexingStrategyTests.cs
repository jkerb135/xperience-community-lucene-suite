using CMS.ContentEngine;
using CMS.Websites;

using Heartwood.Indexing;
using Heartwood.Models;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;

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

    // Bug: the UK index shows a product in dollars or dollar buckets, lists a product the UK does not sell, or the US index loses that product.
    [Theory]
    [InlineData(105, 105d, "£", "£40 – £119")]
    [InlineData(0, null, null, null)]
    public async Task UkIndex_PricesAProductInPounds_AndLeavesOutOneWithoutAGbpPrice(int gbp, double? price, string? symbol, string? bucket)
    {
        var page = Page(pageSecured: false, productSecured: false, cardTitle: null);
        page.ProductPageProduct.Single().ProductPrice = 129;
        page.ProductPageProduct.Single().ProductPriceGBP = gbp;

        var uk = await Map(page, pageSecured: false, includeSecured: false, uk: true);
        var us = await Map(page, pageSecured: false, includeSecured: false);

        Assert.Equal((price, symbol, bucket), (uk?.GetField("Price").GetDoubleValue(), uk?.Get("CurrencySymbol"), uk?.GetField(HeartwoodIndexingStrategy.PriceRangeFacet).GetStringValue()));
        Assert.Equal((129d, "$", "$50 – $149"), (us!.GetField("Price").GetDoubleValue(), us.Get("CurrencySymbol"), us.GetField(HeartwoodIndexingStrategy.PriceRangeFacet).GetStringValue()));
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

    /// <summary>Maps <paramref name="page"/> as the strategy does after retrieving it: the US index's strategy, or the UK market's when <paramref name="uk"/> is true.</summary>
    private static Task<Document?> Map(ProductPage page, bool pageSecured, bool includeSecured, bool uk = false)
    {
        var options = Options.Create(new LuceneSearchOptions { IncludeSecuredItems = includeSecured });
        var strategy = uk
            ? new HeartwoodUkIndexingStrategy(null!, null!, null!, options, NullLogger<HeartwoodIndexingStrategy>.Instance)
            : new HeartwoodIndexingStrategy(null!, null!, null!, options, NullLogger<HeartwoodIndexingStrategy>.Instance);
        var item = new IndexEventWebPageItemModel(1, Guid.NewGuid(), "en", ProductPage.CONTENT_TYPE_NAME, "payroll", pageSecured, 1, 1, "Heartwood", "/shop/payroll", 0);
        return strategy.Map(page, item);
    }

    /// <summary>Every string value of the document, stored or not.</summary>
    private static string Text(Document document) => string.Join(" ", document.Fields.Select(field => field.GetStringValue()));
}
