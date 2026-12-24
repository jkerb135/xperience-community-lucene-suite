using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class StopwordProviderDatabaseTests
{
    private const string Index = "stopword-test";
    private const string OtherIndex = "stopword-other";

    [DatabaseFact]
    public void Stopwords_AreCachedPerIndex_SkipDisabledOtherIndexAndInvalidRows_AndEveryChangeClearsTheCache()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var infos = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        var logger = new RecordingLogger();
        var provider = new StopwordProvider(infos, services.GetRequiredService<IProgressiveCache>(), Options.Create(new SuiteSearchOptions()), TimeProvider.System, logger);
        Cleanup();
        try
        {
            var shopping = Set(Index, "Shopping", """["Buy","cheap"]""");
            infos.Set(shopping);
            infos.Set(Set(Index, "Articles", """["the"]"""));
            infos.Set(Set(Index, "Disabled", """["online"]""", enabled: false));
            infos.Set(Set(OtherIndex, "Other", """["matrix"]"""));

            Assert.Equal(["buy", "cheap", "the"], Words(provider.GetStopwords(Index)));
            Assert.Equal(["buy", "cheap", "the"], Words(provider.GetStopwords("STOPWORD-TEST")));

            shopping.Words = """["buy","cheap","sale"]""";
            infos.Set(shopping);
            Assert.Equal(["buy", "cheap", "sale", "the"], Words(provider.GetStopwords(Index)));

            // A raw insert bypasses Kentico, so the cached set stays until the dependency is touched.
            Execute(
                $"""
                INSERT INTO LuceneSuite_StopwordSet (StopwordSetGuid, IndexName, Name, Words, PublishedFromUtc, LastModified)
                VALUES (NEWID(), '{Index}', 'Broken', '["a","b c"]', '1970-01-01', SYSUTCDATETIME())
                """);
            int invalidId = Scalar($"SELECT MAX(StopwordSetID) FROM LuceneSuite_StopwordSet WHERE IndexName = '{Index}'");
            Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning);

            CacheHelper.TouchKey($"{StopwordSetInfo.OBJECT_TYPE}|all");
            Assert.Equal(["buy", "cheap", "sale", "the"], Words(provider.GetStopwords(Index)));
            var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
            Assert.Contains($"{invalidId} (words[1])", warning.Message);

            infos.Delete(shopping);
            Assert.Equal(["the"], Words(provider.GetStopwords(Index)));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void StopwordSetInfo_RoundTripsItsColumns()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var infos = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        Cleanup();
        try
        {
            var set = Set(Index, "Shopping", """["buy"]""");
            infos.Set(set);
            var stored = infos.Get().WhereEquals(nameof(StopwordSetInfo.StopwordSetID), set.StopwordSetID).First();

            Assert.NotEqual(Guid.Empty, stored.StopwordSetGuid);
            Assert.NotEqual(default, stored.LastModified);
            Assert.Equal((Index, "Shopping", """["buy"]""", (DateTime?)DateTime.UnixEpoch), (stored.IndexName, stored.Name, stored.Words, stored.PublishedFromUtc));
            Assert.Equal(["buy"], stored.ToWords().Words);
        }
        finally
        {
            Cleanup();
        }
    }

    private static StopwordSetInfo Set(string index, string name, string words, bool enabled = true) => new()
    {
        IndexName = index,
        Name = name,
        Words = words,
        PublishedFromUtc = enabled ? DateTime.UnixEpoch : null,
    };

    // The set exposes membership only, so the words are probed by name.
    private static string[] Words(StopwordSet set) =>
        new[] { "buy", "cheap", "sale", "the", "online", "matrix", "a" }.Where(set.Contains).Order(StringComparer.Ordinal).ToArray();

    private static void Cleanup()
    {
        Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName IN ('{Index}', '{OtherIndex}')");
        CacheHelper.TouchKey($"{StopwordSetInfo.OBJECT_TYPE}|all");
    }

    private sealed class RecordingLogger : ILogger<StopwordProvider>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
