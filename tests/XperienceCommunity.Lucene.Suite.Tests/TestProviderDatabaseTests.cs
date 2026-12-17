using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class TestProviderDatabaseTests
{
    private const string Index = "abtest-provider";

    // Bug: searches keep assigning visitors to a stopped test or by old percents because a test or variant change does not clear the cache,
    // or a draft is treated as running, or deleting a test leaves its variants behind.
    [DatabaseFact]
    public void RunningTest_IsCachedWithItsVariants_AndEveryTestOrVariantChangeClearsTheCache()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var tests = services.GetRequiredService<IInfoProvider<TestInfo>>();
        var variants = services.GetRequiredService<IInfoProvider<TestVariantInfo>>();
        var logger = new RecordingLogger<TestProvider>();
        var provider = new TestProvider(tests, variants, services.GetRequiredService<IProgressiveCache>(), TimeProvider.System, logger);
        Cleanup();
        try
        {
            var test = new TestInfo { IndexName = Index, DisplayName = "Ranking", Status = TestInfo.StatusDraft };
            tests.Set(test);
            var control = new TestVariantInfo { TestID = test.TestID, VariantKey = "control", DisplayName = "Current", TrafficPercent = 50 };
            var b = new TestVariantInfo { TestID = test.TestID, VariantKey = "b", DisplayName = "New", TrafficPercent = 50 };
            variants.Set(control);
            variants.Set(b);
            Assert.NotEqual(Guid.Empty, test.TestGuid);
            Assert.Null(provider.GetRunning(Index));

            // A Draft is read for viewing its variants, from its own index only.
            Assert.Equal(["b", "control"], provider.Get("ABTEST-PROVIDER", test.TestGuid)!.Variants.Select(variant => variant.Key));
            Assert.Null(provider.Get("abtest-elsewhere", test.TestGuid));

            test.Status = TestInfo.StatusRunning;
            tests.Set(test);
            var running = provider.GetRunning("ABTEST-PROVIDER");
            Assert.NotNull(running);
            Assert.Equal(test.TestGuid, running.TestGuid);
            Assert.Equal(["b:50", "control:50"], running.Variants.Select(variant => $"{variant.Key}:{variant.TrafficPercent}"));

            b.TrafficPercent = 10;
            variants.Set(b);
            control.TrafficPercent = 90;
            variants.Set(control);
            Assert.Equal(["b:10", "control:90"], provider.GetRunning(Index)!.Variants.Select(variant => $"{variant.Key}:{variant.TrafficPercent}"));

            // A split broken past the editor assigns nobody: the index searches without a test, and the skip is logged.
            Execute($"UPDATE LuceneSuite_TestVariant SET TrafficPercent = 20 WHERE VariantID = {b.VariantID}");
            CacheHelper.TouchKey($"{TestVariantInfo.OBJECT_TYPE}|all");
            Assert.Null(provider.GetRunning(Index));
            Assert.Contains($"{test.TestID} (variants)", Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message);
            control.TrafficPercent = 80;
            variants.Set(control);
            Assert.Equal(["b:20", "control:80"], provider.GetRunning(Index)!.Variants.Select(variant => $"{variant.Key}:{variant.TrafficPercent}"));

            // A variant's changes are read with the test; changes that cannot run (an unknown member) skip the test like a broken split.
            b.Changes = """{"rankingMethod":"Acme.Semantic","settings":{"synonymWeight":0.5}}""";
            variants.Set(b);
            var changes = provider.GetRunning(Index)!.ChangesOf("b");
            Assert.Equal(("Acme.Semantic", 0.5), (changes.RankingMethod, changes.Settings!.SynonymWeight));
            Assert.True(provider.GetRunning(Index)!.ChangesOf("control").IsEmpty);
            Assert.Equal(0.5, provider.Get(Index, test.TestGuid)!.ChangesOf("b").Settings!.SynonymWeight);
            b.Changes = """{"rankingMethods":"Acme.Semantic"}""";
            variants.Set(b);
            Assert.Null(provider.GetRunning(Index));
            b.Changes = null;
            variants.Set(b);

            test.Status = TestInfo.StatusStopped;
            tests.Set(test);
            Assert.Null(provider.GetRunning(Index));

            tests.Delete(test);
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_TestVariant WHERE TestID = {test.TestID}"));
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>Deletes this class's tests and their variants with raw SQL and clears the cached tests.</summary>
    private static void Cleanup()
    {
        Execute(
            $"""
            DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.IndexName = '{Index}';
            DELETE FROM LuceneSuite_Test WHERE IndexName = '{Index}';
            """);
        CacheHelper.TouchKey($"{TestInfo.OBJECT_TYPE}|all");
    }
}
