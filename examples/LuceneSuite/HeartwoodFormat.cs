using System.Globalization;

using Heartwood.Indexing;
using Heartwood.Models;

namespace Heartwood;

/// <summary>Writes prices and dates the way the store shows them, in the culture of the visitor's page language.</summary>
public static class HeartwoodFormat
{
    /// <summary>
    /// Formats a whole price with the number style of <paramref name="culture"/>: "$1,234" in en-US, "1.234 $" in de-DE. Prices are never
    /// converted; only the separators and the symbol's position follow the culture.
    /// </summary>
    /// <param name="price">The price in the currency of <paramref name="symbol"/>.</param>
    /// <param name="culture">The culture whose number format is used, usually the page's.</param>
    /// <param name="symbol">The price's currency symbol, from the market that priced it; US dollars by default.</param>
    /// <returns>The display text.</returns>
    public static string FormatPrice(decimal price, CultureInfo culture, string symbol = "$")
    {
        // The culture's currency is replaced by the price's own, so a German page shows dollars in German number style, never euros.
        var format = (NumberFormatInfo)culture.NumberFormat.Clone();
        format.CurrencySymbol = symbol;
        return price.ToString("C0", format);
    }

    /// <summary>A product's price in the market of the page language, formatted by <see cref="FormatPrice"/>: pounds on British English pages, dollars on every other.</summary>
    /// <param name="product">The product.</param>
    /// <param name="languageName">The page's language code name.</param>
    /// <param name="culture">The culture whose number format is used, usually the page's.</param>
    /// <returns>The display text; null when the product is not sold in that market.</returns>
    public static string? FormatProductPrice(Product product, string? languageName, CultureInfo culture)
    {
        var market = HeartwoodMarket.For(languageName);
        return market.Price(product) is { } price ? FormatPrice(price, culture, market.Symbol) : null;
    }

    /// <summary>
    /// Formats a date without a weekday: "December 14, 2026" in English, "14. Dezember 2026" in German, and the culture's long date pattern
    /// in any other language.
    /// </summary>
    /// <param name="date">The date; its time of day is not shown.</param>
    /// <param name="culture">The culture whose month names and pattern are used, usually the page's.</param>
    /// <returns>The display text.</returns>
    public static string FormatDate(DateTime date, CultureInfo culture) => date.ToString(culture.TwoLetterISOLanguageName switch
    {
        "en" => "MMMM d, yyyy",
        "de" => "d. MMMM yyyy",
        _ => culture.DateTimeFormat.LongDatePattern
    }, culture);
}
