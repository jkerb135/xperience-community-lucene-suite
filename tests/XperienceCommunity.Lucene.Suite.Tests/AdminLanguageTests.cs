using System.Globalization;

using CMS.Core;

using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The editor's admin language words the admin's text and leaves what is saved unchanged.</summary>
[Collection(AdminLanguageCollection.Name)]
public sealed class AdminLanguageTests
{
    // Bug: an editor whose admin language writes "1,5" saves 15, a date in another order, or another rule priority.
    [Fact]
    public void ASaveInGerman_StoresTheSameValuesAsInEnglish()
    {
        Assert.Equal(Save("en-US"), Save("de-DE"));
    }

    // Bug: a page text, a formatted message or a validator's failure reason stays English for an editor whose admin language has it.
    [Fact]
    public void AnEditorsAdminLanguage_WordsPageTexts_Messages_AndValidatorReasons()
    {
        var previous = LuceneSuiteAdminResources.Localization;
        LuceneSuiteAdminResources.Localization = new German();
        try
        {
            Assert.Equal("Erstellen Sie eine Suche.", SearchListingPage.EmptyText);
            Assert.Equal("Unbekannter Status 'x'.", RuleListing.UnknownStatus("x"));
            Assert.Equal(
                "Höchstens 1024 Bytes.",
                RuleJsonValidationRule.Message(RuleJsonSection.UserData, [ValidationTexts.UserDataTooLarge.At("actions.userData", 1024)]));

            // The client gets the worded reason at the same path; a message the admin wrote itself is kept.
            Assert.Equal(
                [new RuleError("actions.pins", "Höchstens 10 Pins."), new RuleError("name", "Schon da.")],
                LuceneSuiteAdminResources.Localized([ValidationTexts.TooManyPins.At("actions.pins", 10), new RuleError("name", "Schon da.")]));
        }
        finally
        {
            LuceneSuiteAdminResources.Localization = previous;
        }
    }

    /// <summary>Maps one fixed edit of each kind to what is stored, with the admin language set to a culture.</summary>
    /// <param name="culture">The culture of the request.</param>
    /// <returns>The stored index settings, search definition and rule priority.</returns>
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

    /// <summary>A German admin language with a few strings; keys it lacks fall back to English, as Kentico's do.</summary>
    private sealed class German : ILocalizationService
    {
        private static readonly Dictionary<string, string> Strings = new(StringComparer.OrdinalIgnoreCase)
        {
            ["lucenesuite.admin.searches.empty"] = "Erstellen Sie eine Suche.",
            ["lucenesuite.admin.rules.unknownstatus"] = "Unbekannter Status '{0}'.",
            ["lucenesuite.admin.validation.userdata.toolarge"] = "Höchstens {0} Bytes.",
            ["lucenesuite.admin.validation.pins.toomany"] = "Höchstens {0} Pins.",
        };

        /// <inheritdoc />
        public string GetString(string resourceKey, string? culture = null, bool useDefaultCulture = true) =>
            Strings.GetValueOrDefault(resourceKey) ?? AdminText.English.GetValueOrDefault(resourceKey) ?? resourceKey;

        /// <inheritdoc />
        public string LocalizeString(string inputText, string? culture = null, bool encode = false, bool useDefaultCulture = true) => inputText;

        /// <inheritdoc />
        public string LocalizeExpression(string inputText, string? culture = null, bool encode = false, Func<string, string, bool, string>? getStringMethod = null, bool useDefaultCulture = true) => inputText;
    }
}

/// <summary>Tests that change the admin language for the whole process run alone, so no other test reads it meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AdminLanguageCollection
{
    internal const string Name = "Admin language";
}
