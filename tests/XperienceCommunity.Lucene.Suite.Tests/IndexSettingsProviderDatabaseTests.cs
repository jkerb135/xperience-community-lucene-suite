using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class IndexSettingsProviderDatabaseTests
{
    private const string Index = "indexsettings-test";
    private const string OtherIndex = "indexsettings-other";

    [DatabaseFact]
    public void IndexWithoutARow_GetsExactlyTheAppsettingsValues()
    {
        var (_, provider, _) = Setup();
        try
        {
            var settings = provider.Get(Index);

            Assert.Equal(EffectiveIndexSettings.Defaults(Options(), Index) with { FieldWeights = settings.FieldWeights }, settings);
            Assert.Equal([new("Title", 3f), new("Content", 1f)], settings.FieldWeights);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void PartialRow_MergesPerColumn_AndStoresUnsetColumnsAsNull()
    {
        var (infos, provider, _) = Setup();
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = Index, SynonymWeight = 0.5 });

            var settings = provider.Get(Index);

            Assert.Equal(0.5, settings.SynonymWeight);
            Assert.Equal((12, 20.0, 9, 6, 3), (settings.SynonymMaxExpansions, settings.RuleMaxBoostFactor, settings.FacetValuesPerDimension, settings.SuggestionMaxResults, settings.SuggestionMinInputLength));
            Assert.Equal([new("Title", 3f), new("Content", 1f)], settings.FieldWeights);
            Assert.Equal(1, Scalar(
                $"""
                SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND SynonymWeight = 0.5
                AND FieldWeights IS NULL AND SynonymMaxExpansions IS NULL AND RuleMaxBoostFactor IS NULL
                AND FacetValuesPerDimension IS NULL AND SuggestionMaxResults IS NULL AND SuggestionMinInputLength IS NULL
                """));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void Row_RoundTripsEveryColumn_AndNullStaysNull()
    {
        var (infos, _, _) = Setup();
        try
        {
            var row = new IndexSettingsInfo
            {
                IndexName = Index,
                FieldWeights = """{"Title":2}""",
                SynonymWeight = 0.25,
                SynonymMaxExpansions = 4,
                RuleMaxBoostFactor = 50,
                FacetValuesPerDimension = 7,
                SuggestionMaxResults = 5,
                SuggestionMinInputLength = 3,
            };
            infos.Set(row);
            var stored = infos.Get().WhereEquals(nameof(IndexSettingsInfo.IndexSettingsID), row.IndexSettingsID).First();

            Assert.NotEqual(Guid.Empty, stored.IndexSettingsGuid);
            Assert.NotEqual(default, stored.LastModified);
            Assert.Equal(
                (Index, (string?)"""{"Title":2}""", (double?)0.25, (int?)4, (double?)50, (int?)7, (int?)5, (int?)3),
                (stored.IndexName, stored.FieldWeights, stored.SynonymWeight, stored.SynonymMaxExpansions, stored.RuleMaxBoostFactor, stored.FacetValuesPerDimension, stored.SuggestionMaxResults, stored.SuggestionMinInputLength));

            stored.FieldWeights = null;
            stored.SynonymWeight = null;
            stored.SuggestionMinInputLength = null;
            infos.Set(stored);
            var cleared = infos.Get().WhereEquals(nameof(IndexSettingsInfo.IndexSettingsID), row.IndexSettingsID).First();

            Assert.Equal(((string?)null, (double?)null, (int?)null, (int?)4), (cleared.FieldWeights, cleared.SynonymWeight, cleared.SuggestionMinInputLength, cleared.SynonymMaxExpansions));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND FieldWeights IS NULL AND SynonymWeight IS NULL AND SuggestionMinInputLength IS NULL"));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void InvalidColumns_FallBackAlone_AndAreLoggedOnceByName()
    {
        var (_, provider, logger) = Setup();
        try
        {
            // A raw insert can hold values the editor would reject.
            Execute(
                $$"""
                INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, FieldWeights, SynonymWeight, FacetValuesPerDimension, SuggestionMaxResults, LastModified)
                VALUES (NEWID(), '{{Index}}', '{"Title":0}', 2.5, 5, 99, SYSUTCDATETIME())
                """);

            var settings = provider.Get(Index);

            Assert.Equal([new("Title", 3f), new("Content", 1f)], settings.FieldWeights);
            Assert.Equal(0.7, settings.SynonymWeight);
            Assert.Equal(5, settings.FacetValuesPerDimension);
            Assert.Equal(6, settings.SuggestionMaxResults);
            var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
            Assert.Contains(Index, warning.Message);
            Assert.Contains("fieldWeights, synonymWeight, suggestionMaxResults", warning.Message);
            Assert.DoesNotContain("2.5", warning.Message);
            Assert.DoesNotContain("99", warning.Message);

            CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
            provider.Get(Index);
            Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void SavedFieldWeights_ReplaceTheAppsettingsList_InSavedOrder()
    {
        var (infos, provider, _) = Setup();
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = Index, FieldWeights = """{"Summary":2,"Title":5}""" });

            Assert.Equal([new("Summary", 2f), new("Title", 5f)], provider.Get(Index).FieldWeights);
            Assert.Equal([new("Summary", 2f), new("Title", 5f)], provider.Get(Index.ToUpperInvariant()).FieldWeights);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void UpdateAndDelete_AreSeenOnTheNextRead_AndAnotherIndexRowIsIgnored()
    {
        var (infos, provider, _) = Setup();
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = OtherIndex, SynonymMaxExpansions = 2, FieldWeights = """{"Other":1}""" });
            var row = new IndexSettingsInfo { IndexName = Index, SynonymMaxExpansions = 5 };
            infos.Set(row);
            Assert.Equal(5, provider.Get(Index).SynonymMaxExpansions);
            Assert.Equal([new("Title", 3f), new("Content", 1f)], provider.Get(Index).FieldWeights);

            row.SynonymMaxExpansions = 8;
            infos.Set(row);
            Assert.Equal(8, provider.Get(Index).SynonymMaxExpansions);

            infos.Delete(row);
            Assert.Equal(12, provider.Get(Index).SynonymMaxExpansions);
            Assert.Equal(2, provider.Get(OtherIndex).SynonymMaxExpansions);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void Validate_ChecksOnlySavedSettings_AndNamesEachInvalidOne()
    {
        _ = KenticoServices.Value;
        Assert.Empty(IndexSettingsSerializer.Validate(new IndexSettingsInfo { IndexName = "articles" }));

        var errors = IndexSettingsSerializer.Validate(new IndexSettingsInfo
        {
            IndexName = " ",
            FieldWeights = """{"title":0}""",
            SynonymWeight = 0,
            SynonymMaxExpansions = 51,
            RuleMaxBoostFactor = 1,
            FacetValuesPerDimension = 0,
            SuggestionMaxResults = 21,
            SuggestionMinInputLength = 0,
        });

        Assert.Equal(
            ["indexName", "fieldWeights.title", "synonymWeight", "synonymMaxExpansions", "ruleMaxBoostFactor", "facetValuesPerDimension", "suggestionMaxResults", "suggestionMinInputLength"],
            errors.Select(error => error.Path));
    }

    [DatabaseFact]
    public void Merge_NaNOrBlankSavedValues_AreHandledPerSetting()
    {
        _ = KenticoServices.Value;
        var row = new IndexSettingsInfo { IndexName = Index, FieldWeights = "  ", SynonymWeight = double.NaN, SuggestionMaxResults = 4 };

        var (settings, invalid) = IndexSettingsProvider.Merge(row, Options(), Index);

        Assert.Equal(["synonymWeight"], invalid);
        Assert.Equal(0.7, settings.SynonymWeight);
        Assert.Equal(4, settings.SuggestionMaxResults);
        Assert.Equal([new("Title", 3f), new("Content", 1f)], settings.FieldWeights);
    }

    [DatabaseFact]
    public void DidYouMeanBelow_IsSavedPerIndex_ZeroIsKept_NullAndInvalidFallBackToAppsettings()
    {
        var (infos, provider, logger) = Setup();
        try
        {
            var row = new IndexSettingsInfo { IndexName = Index, SuggestionDidYouMeanBelow = 0 };
            infos.Set(row);

            Assert.Equal((0, 1), (provider.Get(Index).SuggestionDidYouMeanBelow, provider.Get(OtherIndex).SuggestionDidYouMeanBelow));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND SuggestionDidYouMeanBelow = 0 AND SuggestionMinInputLength IS NULL"));

            row.SuggestionDidYouMeanBelow = 1000;
            infos.Set(row);
            Assert.Equal(1000, provider.Get(Index).SuggestionDidYouMeanBelow);

            row.SuggestionDidYouMeanBelow = null;
            infos.Set(row);
            Assert.Equal(1, provider.Get(Index).SuggestionDidYouMeanBelow);
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND SuggestionDidYouMeanBelow IS NULL"));

            // A raw update can hold a value the editor would reject; only that setting falls back, by name.
            Execute($"UPDATE LuceneSuite_IndexSettings SET SuggestionDidYouMeanBelow = 1001, SuggestionMaxResults = 4 WHERE IndexName = '{Index}'");
            CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
            var settings = provider.Get(Index);
            Assert.Equal((1, 4), (settings.SuggestionDidYouMeanBelow, settings.SuggestionMaxResults));
            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("suggestionDidYouMeanBelow", StringComparison.Ordinal));
            Assert.Equal("suggestionDidYouMeanBelow", Assert.Single(IndexSettingsSerializer.Validate(new IndexSettingsInfo { IndexName = Index, SuggestionDidYouMeanBelow = -1 })).Path);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void TypoRow_EnablesOnlyItsIndex_AndUnsetTypoValuesComeFromAppsettings()
    {
        var (infos, provider, _) = Setup();
        try
        {
            infos.Set(new IndexSettingsInfo { IndexName = Index, TypoEnabled = true, TypoWeight = 0.25 });

            Assert.Equal(new TypoSettings(true, 4, 8, 0.25, 50), provider.Get(Index).Typos);
            Assert.Equal(new TypoSettings(false, 4, 8, 0.5, 50), provider.Get(OtherIndex).Typos);
            Assert.Equal(1, Scalar(
                $"""
                SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND TypoEnabled = 1 AND TypoWeight = 0.25
                AND TypoMinWordLength IS NULL AND TypoTwoEditMinLength IS NULL
                """));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void TypoColumns_RoundTrip_AndNullStaysNull()
    {
        var (infos, _, _) = Setup();
        try
        {
            var row = new IndexSettingsInfo { IndexName = Index, TypoEnabled = false, TypoMinWordLength = 5, TypoTwoEditMinLength = 9, TypoWeight = 0.75 };
            infos.Set(row);
            var stored = infos.Get().WhereEquals(nameof(IndexSettingsInfo.IndexSettingsID), row.IndexSettingsID).First();

            Assert.Equal(((bool?)false, (int?)5, (int?)9, (double?)0.75), (stored.TypoEnabled, stored.TypoMinWordLength, stored.TypoTwoEditMinLength, stored.TypoWeight));

            stored.TypoEnabled = null;
            stored.TypoWeight = null;
            infos.Set(stored);
            var cleared = infos.Get().WhereEquals(nameof(IndexSettingsInfo.IndexSettingsID), row.IndexSettingsID).First();

            Assert.Equal(((bool?)null, (double?)null, (int?)5), (cleared.TypoEnabled, cleared.TypoWeight, cleared.TypoMinWordLength));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void InvalidTypoColumns_FallBackAlone_IncludingTheTwoEditPairRule()
    {
        _ = KenticoServices.Value;
        var options = Options();

        // Each out-of-range value falls back alone; the valid enabled flag stays in force.
        var (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsInfo { IndexName = Index, TypoEnabled = true, TypoMinWordLength = 2, TypoTwoEditMinLength = 31, TypoWeight = 0 }, options, Index);
        Assert.Equal(new TypoSettings(true, 4, 8, 0.5, 50), settings.Typos);
        Assert.Equal(["typoMinWordLength", "typoTwoEditMinLength", "typoWeight"], invalid);

        // A saved two-edit length below the saved minimum falls back; the minimum stays.
        (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsInfo { IndexName = Index, TypoMinWordLength = 6, TypoTwoEditMinLength = 5 }, options, Index);
        Assert.Equal((6, 8), (settings.Typos.MinWordLength, settings.Typos.TwoEditMinLength));
        Assert.Equal(["typoTwoEditMinLength"], invalid);

        // A saved minimum above the default two-edit length cannot stand with it.
        (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsInfo { IndexName = Index, TypoMinWordLength = 10 }, options, Index);
        Assert.Equal((4, 8), (settings.Typos.MinWordLength, settings.Typos.TwoEditMinLength));
        Assert.Equal(["typoMinWordLength"], invalid);

        // Both saved and conflicting: the two-edit length falls back first, then the minimum when it still conflicts.
        (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsInfo { IndexName = Index, TypoMinWordLength = 10, TypoTwoEditMinLength = 9 }, options, Index);
        Assert.Equal((4, 8), (settings.Typos.MinWordLength, settings.Typos.TwoEditMinLength));
        Assert.Equal(["typoTwoEditMinLength", "typoMinWordLength"], invalid);

        // A valid saved pair stands even above the defaults.
        (settings, invalid) = IndexSettingsProvider.Merge(new IndexSettingsInfo { IndexName = Index, TypoMinWordLength = 10, TypoTwoEditMinLength = 12 }, options, Index);
        Assert.Equal((10, 12), (settings.Typos.MinWordLength, settings.Typos.TwoEditMinLength));
        Assert.Empty(invalid);
    }

    [DatabaseFact]
    public void Validate_NamesInvalidTypoValues()
    {
        _ = KenticoServices.Value;

        Assert.Empty(IndexSettingsSerializer.Validate(new IndexSettingsInfo { IndexName = "articles", TypoEnabled = true, TypoMinWordLength = 6, TypoTwoEditMinLength = 6, TypoWeight = 1 }));
        Assert.Equal(
            ["typoMinWordLength", "typoTwoEditMinLength", "typoWeight"],
            IndexSettingsSerializer.Validate(new IndexSettingsInfo { IndexName = "articles", TypoMinWordLength = 21, TypoTwoEditMinLength = 2, TypoWeight = double.NaN }).Select(error => error.Path));
        Assert.Equal(
            ["typoTwoEditMinLength"],
            IndexSettingsSerializer.Validate(new IndexSettingsInfo { IndexName = "articles", TypoMinWordLength = 7, TypoTwoEditMinLength = 6 }).Select(error => error.Path));
    }

    private static (IInfoProvider<IndexSettingsInfo> Infos, IndexSettingsProvider Provider, RecordingLogger Logger) Setup()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var infos = services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        var logger = new RecordingLogger();
        Cleanup();
        return (infos, new IndexSettingsProvider(infos, services.GetRequiredService<IProgressiveCache>(), Microsoft.Extensions.Options.Options.Create(Options()), TimeProvider.System, logger), logger);
    }

    internal static SuiteSearchOptions Options()
    {
        var options = new SuiteSearchOptions { FacetValuesPerDimension = 9 };
        options.SearchFields[Index] = new() { ["Title"] = 3f, ["Content"] = 1f };
        options.Synonyms.Weight = 0.7;
        options.Synonyms.MaxExpansions = 12;
        options.Rules.MaxBoostFactor = 20;
        options.Suggestions.MaxResults = 6;
        options.Suggestions.MinInputLength = 3;
        return options;
    }

    private static void Cleanup()
    {
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName IN ('{Index}', '{OtherIndex}')");
        CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
    }

    private sealed class RecordingLogger : ILogger<IndexSettingsProvider>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
