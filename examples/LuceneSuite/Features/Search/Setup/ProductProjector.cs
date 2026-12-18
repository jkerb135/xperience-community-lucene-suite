using System.Globalization;

using CMS.ContentEngine;
using CMS.DataEngine;

using Heartwood.Indexing;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;

namespace Heartwood.Features.Search.Setup;

/// <summary>What the store's search endpoints send for a product hit.</summary>
/// <param name="Title">Product name.</param>
/// <param name="Url">Product page path; null when the stored URL is missing or unsafe.</param>
/// <param name="Image">Product image path; null when the product has none or it is unsafe.</param>
/// <param name="Price">Price as the store shows it in the product's language and its market's currency, for example "$130", "130 $" or "£105"; null when the product has none.</param>
/// <param name="Brand">Brand name; null when the product has none.</param>
/// <param name="InStock">Whether the product can ship now.</param>
/// <param name="Category">The product's first category, as the header search shows it; null when the product has none.</param>
public sealed record ProductCard(string? Title, string? Url, string? Image, string? Price, string? Brand, bool InStock, string? Category);

/// <summary>
/// Projects product page hits of the Heartwood index for the store's search endpoints, from the indexed document and the cached content languages: it runs no content queries.
/// Registered for <c>ProductPage</c> in <c>Program.cs</c>; article hits use <see cref="ListingCardProjector"/>.
/// </summary>
/// <param name="languages">Reads the formatting culture of a hit's content language (Kentico caches the lookup).</param>
public sealed class ProductProjector(IInfoProvider<ContentLanguageInfo> languages) : SuiteHitProjector<HeartwoodDocument, ProductCard>
{
    /// <summary>One card per hit, in the same order.</summary>
    /// <param name="hits">The page's product hits, in rank order.</param>
    /// <param name="context">The request, for safe links.</param>
    /// <param name="cancellationToken">Not used: projection reads no content.</param>
    /// <returns>The cards.</returns>
    public override ValueTask<IReadOnlyList<ProductCard?>> ProjectAsync(IReadOnlyList<SuiteSearchHit<HeartwoodDocument>> hits, SuiteProjectionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<ProductCard?>>([.. hits.Select(hit => Card(hit.Document, context))]);

    /// <summary>The card of one product.</summary>
    /// <param name="document">The product's indexed document.</param>
    /// <param name="context">The request, for safe links.</param>
    /// <returns>The card.</returns>
    private ProductCard Card(HeartwoodDocument document, SuiteProjectionContext context) => new(
        document.Title,
        context.Link(document.Url),
        context.Link(document.Image),
        // The symbol comes from the indexed document, so each market's index shows its own currency whatever the visitor's locale.
        document.Price is { } price ? HeartwoodFormat.FormatPrice(price, Culture(document), document.CurrencySymbol ?? HeartwoodMarket.UnitedStates.Symbol) : null,
        document.Brand,
        document.InStock == true,
        document.Category.FirstOrDefault());

    /// <summary>
    /// The culture a hit's price is written in: the formatting culture of the document's content language, so a German product shows a German
    /// price on every endpoint. The store's endpoints have no language in their route, so their request culture is the channel's primary
    /// language whatever language the hits are in.
    /// </summary>
    /// <param name="document">The product's indexed document.</param>
    /// <returns>The culture; the request culture when the document has no language or its language has no valid culture.</returns>
    private CultureInfo Culture(HeartwoodDocument document)
    {
        if (document.LanguageName is not { Length: > 0 } name || languages.Get(name)?.ContentLanguageCultureFormat is not { Length: > 0 } format)
        {
            return CultureInfo.CurrentCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(format);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.CurrentCulture;
        }
    }
}
