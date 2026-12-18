using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Indexing;

/// <summary>
/// One document of the Heartwood index: a product page (with its linked product flattened in) or a journal article.
/// Product-only properties are null for articles. Written by <see cref="HeartwoodIndexingStrategy"/> and read back from
/// search hits with <c>Hits.Bind&lt;HeartwoodDocument&gt;()</c>.
/// </summary>
public sealed class HeartwoodDocument : SuiteDocument
{
    /// <summary>
    /// Product name or article title; searched with the highest weight and embedded for the Hybrid ranking method. Searches created in the
    /// admin may show it to visitors.
    /// </summary>
    [SuiteTextField(Display = true, Semantic = true)]
    public string? Title { get; init; }

    /// <summary>Brand, summary and description text of a product, or the summary and body of an article; searched and embedded, not stored.</summary>
    [SuiteTextField(Stored = false, Semantic = true)]
    public string? Body { get; init; }

    /// <summary>Short summary shown under a result, including by searches created in the admin.</summary>
    [SuiteStoredField(Display = true)]
    public string? Summary { get; init; }

    /// <summary>Relative image URL; null when the item has none.</summary>
    [SuiteStoredField]
    public string? Image { get; init; }

    /// <summary>Price in the index's market currency; null for articles and product pages without a product.</summary>
    public decimal? Price { get; init; }

    /// <summary>The currency symbol <see cref="Price"/> is shown with ("$" or "£"); null when there is no price.</summary>
    [SuiteStoredField]
    public string? CurrencySymbol { get; init; }

    /// <summary>Publication date of a journal article; null for products. Filtered and sorted on the journal page, and filtered by year in the store search.</summary>
    public DateTime? Published { get; init; }

    /// <summary>Product SKU, matched exactly by the SKU filter (quick order, wishlist); null for articles.</summary>
    [SuiteKeywordField]
    public string? Sku { get; init; }

    /// <summary>Whether the product can ship now; null for articles. The "In stock only" filter.</summary>
    public bool? InStock { get; init; }

    /// <summary>Day the product joined the catalog; null for articles. The "New arrivals" filter.</summary>
    public DateTime? AddedOn { get; init; }

    /// <summary>Kind of hit, <see cref="HeartwoodIndexingStrategy.ProductType"/> or <see cref="HeartwoodIndexingStrategy.ArticleType"/>; also the Section facet.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Type { get; init; }

    /// <summary>Product brand facet; null for articles.</summary>
    [SuiteKeywordField(Facet = true)]
    public string? Brand { get; init; }

    /// <summary>Price bucket facet in the market's currency ("Under $50", "Under £40" …); null when there is no price.</summary>
    [SuiteKeywordField(HeartwoodIndexingStrategy.PriceRangeFacet, Facet = true, Stored = false)]
    public string? PriceRange { get; init; }

    /// <summary>Product category tag titles; empty for articles.</summary>
    [SuiteKeywordField(Facet = true)]
    public string[] Category { get; init; } = [];

    /// <summary>Project type tag titles.</summary>
    [SuiteKeywordField(HeartwoodIndexingStrategy.ProjectFacet, Facet = true)]
    public string[] Projects { get; init; } = [];
}
