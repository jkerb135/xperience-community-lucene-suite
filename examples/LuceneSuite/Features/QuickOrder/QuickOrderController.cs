using Heartwood.Features.Pages;
using Heartwood.Indexing;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace Heartwood.Features.QuickOrder;

/// <summary>
/// Quick order: a visitor who knows a SKU goes straight to its product. The lookup reads the catalog through Kentico's
/// content retriever, not the Lucene index, so it records itself with <see cref="ISearchEventRecorder"/> to appear in Search reports.
/// </summary>
/// <param name="catalog">The store's products with their page URLs.</param>
/// <param name="recorder">Records the lookup as a search on the Heartwood index.</param>
/// <param name="clock">Measures the lookup's response time.</param>
public sealed class QuickOrderController(Catalog catalog, ISearchEventRecorder recorder, TimeProvider clock) : Controller
{
    /// <summary>Longest SKU the form accepts; longer input is cut before the lookup.</summary>
    public const int MaxSkuLength = 64;

    /// <summary>Shows the empty form.</summary>
    [HttpGet("/quick-order")]
    public IActionResult Index() => View(new QuickOrderModel(null, null));

    /// <summary>
    /// Looks the SKU up and redirects to its product page, or shows the form again with a message.
    /// Records one search for any non-empty SKU: one hit when found, none otherwise.
    /// </summary>
    /// <param name="sku">The SKU typed by the visitor.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    [HttpPost("/quick-order")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Find(string? sku, CancellationToken cancellationToken)
    {
        string text = (sku ?? string.Empty).Trim();
        if (text.Length > MaxSkuLength)
        {
            text = text[..MaxSkuLength];
        }

        // Nothing typed: nothing was searched, so nothing is recorded.
        if (text.Length == 0)
        {
            return View("Index", new QuickOrderModel(null, "Enter a SKU, for example HW-TT-103."));
        }

        long started = clock.GetTimestamp();
        var product = (await catalog.Products(cancellationToken))
            .FirstOrDefault(p => string.Equals(p.Product.ProductSku, text, StringComparison.OrdinalIgnoreCase));

        // A submitted search on the index the store's search uses, so reports show quick order next to typed searches.
        recorder.Record(new SearchRecord
        {
            IndexName = HeartwoodIndexingStrategy.IndexName,
            Query = text,
            TotalHits = product is null ? 0 : 1,
            Elapsed = clock.GetElapsedTime(started),
            IsSubmit = true,
        });

        return product is null
            ? View("Index", new QuickOrderModel(text, $"No product has SKU {text}."))
            : Redirect(product.Url);
    }
}

/// <summary>The quick order form.</summary>
/// <param name="Sku">The SKU to show in the box again; null for an empty form.</param>
/// <param name="Message">Why the lookup gave no product; null when there is nothing to say.</param>
public sealed record QuickOrderModel(string? Sku, string? Message);
