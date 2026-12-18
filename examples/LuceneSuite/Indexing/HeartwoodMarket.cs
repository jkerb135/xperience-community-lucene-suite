using System.Globalization;

using Heartwood.Models;

namespace Heartwood.Indexing;

/// <summary>
/// A market the store sells to: the index that holds its pages, its currency symbol and its price buckets. British English pages are the UK
/// market, with their own index and prices in pounds; every other language is the US market, priced in dollars.
/// </summary>
/// <param name="IndexName">The market's index.</param>
/// <param name="Symbol">The currency symbol its prices are shown with.</param>
/// <param name="Price">The product's price in the market's currency; null when the product is not sold there.</param>
/// <param name="Buckets">The lower bounds of the price buckets after the first, ascending, in whole units of the currency.</param>
public sealed record HeartwoodMarket(string IndexName, string Symbol, Func<Product, decimal?> Price, int[] Buckets)
{
    /// <summary>Code name of the British English content language, the UK market's only language.</summary>
    public const string BritishEnglish = "en-GB";

    /// <summary>Name of the UK market's index, which holds the British English pages.</summary>
    public const string BritishIndexName = "HeartwoodUK";

    /// <summary>The United States: the Heartwood index, prices in US dollars. English and German pages are priced here.</summary>
    public static readonly HeartwoodMarket UnitedStates = new(HeartwoodIndexingStrategy.IndexName, "$", product => product.ProductPrice, [50, 150, 300]);

    /// <summary>
    /// The United Kingdom: the British English pages, priced in pounds from the product's own GBP price, never converted. A product without one
    /// (the generated property reads an empty field as 0) is not sold in the UK.
    /// </summary>
    public static readonly HeartwoodMarket UnitedKingdom = new(BritishIndexName, "£", product => product.ProductPriceGBP > 0 ? product.ProductPriceGBP : null, [40, 120, 240]);

    /// <summary>The market of a content language: the UK for British English, the US for every other language.</summary>
    /// <param name="languageName">The language's code name, for example "en-GB"; null or empty for none.</param>
    /// <returns>The market.</returns>
    public static HeartwoodMarket For(string? languageName) =>
        string.Equals(languageName, BritishEnglish, StringComparison.OrdinalIgnoreCase) ? UnitedKingdom : UnitedStates;

    /// <summary>The languages the market's index holds: of the site's languages, those whose market it is.</summary>
    /// <param name="siteLanguages">The code names of the site's content languages.</param>
    /// <returns>The code names, in the order given.</returns>
    public string[] Languages(IEnumerable<string> siteLanguages) => [.. siteLanguages.Where(language => For(language) == this)];

    /// <summary>The price facet value of <paramref name="price"/>: "Under $50", "$50 – $149" … "$300 and up" in the market's currency.</summary>
    /// <param name="price">A price in the market's currency.</param>
    /// <returns>The bucket's display text.</returns>
    public string PriceBucket(decimal price)
    {
        int above = Buckets.Count(bound => price >= bound);
        return above switch
        {
            0 => $"Under {Amount(Buckets[0])}",
            _ when above == Buckets.Length => $"{Amount(Buckets[^1])} and up",
            _ => $"{Amount(Buckets[above - 1])} – {Amount(Buckets[above] - 1)}",
        };
    }

    /// <summary>A whole amount with the market's symbol, for example "£40".</summary>
    /// <param name="amount">The amount.</param>
    /// <returns>The text.</returns>
    private string Amount(int amount) => Symbol + amount.ToString(CultureInfo.InvariantCulture);
}
