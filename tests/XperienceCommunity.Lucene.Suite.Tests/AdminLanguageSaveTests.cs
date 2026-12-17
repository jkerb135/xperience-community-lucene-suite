using System.Globalization;

using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class AdminLanguageSaveTests
{
    // Bug: an editor whose admin language writes "1,5" saves 15, a date in another order, or another rule priority.
    [Fact]
    public void ASaveInGerman_StoresTheSameValuesAsInEnglish()
    {
        Assert.Equal(Save("en-US"), Save("de-DE"));
    }

    /// <summary>Maps one fixed edit of each kind to what is stored, with the admin language set to a culture.</summary>
    private static (StoredIndexSettings Settings, string? Search, int? Priority) Save(string culture)
    {
        var (current, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var settings = new IndexSettingsEditModel { FieldWeights = """{"Title":2.5,"Summary":1.5}""", TypoWeight = 0.75m, RuleMaxBoostFactor = 12.5m, SuggestionMaxResults = 1500 };

            var draft = SearchAdminTests.Journal();
            draft.Filters = """[{"field":"Price","kind":"range","min":1.5,"max":1500},{"field":"Added","kind":"range","min":"2026-01-01","max":"2026-06-30"}]""";
            var search = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);
            Assert.Empty(search.Errors);

            var priority = RuleListing.ParsePriority("set", "1500", out string? error);
            Assert.Null(error);

            return (IndexSettingsEditMapping.ToStored(settings), search.Json, priority?.Value);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (current, ui);
        }
    }
}
