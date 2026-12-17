using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace Heartwood.Features.Search;

/// <summary>What the Suite's tuning did to a search, as the results show it above the hits.</summary>
/// <param name="Banner">The "banner" text from the first fired rule whose custom data has one; null for none.</param>
/// <param name="Synonyms">Words that synonyms added to the search, each once.</param>
/// <param name="Stopwords">Words left out of the search as stopwords, each once.</param>
public sealed record RuleOutputView(string? Banner, IReadOnlyList<string> Synonyms, IReadOnlyList<string> Stopwords)
{
    /// <summary>Reads the rule output of a declared search's page model, which already holds the distinct synonyms and stopwords.</summary>
    /// <param name="page">The page's search; its lists are empty unless it ran.</param>
    /// <returns>The view.</returns>
    public static RuleOutputView From(SuiteSearchPage page) => new(BannerOf(page.RuleData), page.Synonyms, page.Stopwords);

    /// <summary>The banner of the first fired rule that has one.</summary>
    /// <param name="data">The fired rules' custom data, in run order.</param>
    /// <returns>The banner text; null when no rule's data is a JSON object with a non-blank string "banner".</returns>
    private static string? BannerOf(IEnumerable<SuiteRuleUserData> data) =>
        // A marketer adds a banner by giving a rule {"banner": "…"}.
        data.Select(rule => rule.Data.ValueKind == System.Text.Json.JsonValueKind.Object && rule.Data.TryGetProperty("banner", out var banner)
                && banner.ValueKind == System.Text.Json.JsonValueKind.String ? banner.GetString() : null)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
}
