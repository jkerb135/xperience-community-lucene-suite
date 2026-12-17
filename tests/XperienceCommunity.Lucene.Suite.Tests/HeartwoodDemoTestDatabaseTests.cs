using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Heartwood.Features.Search.AbTesting;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's demo A/B test, seeded on startup in Development, against the database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class HeartwoodDemoTestDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 2, 9, 14, 0, TimeSpan.Zero);

    // Bug: the demo test is seeded outside Development or when switched off, a restart adds a second copy or overwrites an editor's changes,
    // or the seeded numbers do not produce the verdicts the docs describe (a significant click-through gain, an even no-result rate, too few
    // conversions).
    [DatabaseFact]
    public async Task DemoTest_IsSeededOnceInDevelopment_AndItsResultsShowEachVerdict()
    {
        var services = Install();
        Cleanup();
        try
        {
            await Seeder(services, Environments.Production).StartAsync(CancellationToken.None);
            await Seeder(services, Environments.Development, seed: "false").StartAsync(CancellationToken.None);
            Assert.Equal((0, 0), Counts());

            await Seeder(services, Environments.Development).StartAsync(CancellationToken.None);
            Assert.Equal((1, 2 * DemoTestSeeder.RunDays), Counts());

            var test = services.GetRequiredService<IInfoProvider<TestInfo>>().Get().WhereEquals(nameof(TestInfo.TestGuid), DemoTestSeeder.TestGuid).First();
            Assert.Equal((DemoTestSeeder.Name, "Stopped", Now.UtcDateTime.AddDays(-21), Now.UtcDateTime.AddDays(-7)),
                (test.DisplayName, test.Status, test.StartedUtc!.Value, test.StoppedUtc!.Value));
            Assert.Equal(["""{"rankingMethod":"Heartwood.TitleFirst"}"""],
                Strings($"SELECT ISNULL(Changes, '') FROM LuceneSuite_TestVariant WHERE TestID = {test.TestID} AND VariantKey = 'b'"));

            var totals = new TestResultsReader(
                services.GetRequiredService<IInfoProvider<TestDailyInfo>>(),
                services.GetRequiredService<IInfoProvider<TestInfo>>(),
                services.GetRequiredService<IInfoProvider<TestVariantInfo>>()).Read(DemoTestSeeder.TestGuid);
            Assert.Equal([(1104, 342, 6), (1096, 395, 14)], totals.Select(variant => (variant.Searches, variant.ClickedSearches, variant.ConvertedSearches)));
            var compared = Assert.Single(TestSignificance.Compare(totals, TestSignificance.FullDays(test.StartedUtc.Value, test.StoppedUtc.Value)));
            Assert.Equal((SignificanceVerdict.SignificantlyHigher, SignificanceVerdict.NotSignificant, SignificanceVerdict.TooFewEvents),
                (compared.ClickThrough.Verdict, compared.NoResult.Verdict, compared.Conversion.Verdict));

            // An editor renames the test and a day's count changes; the next start leaves both as they are.
            Execute($"UPDATE LuceneSuite_Test SET DisplayName = 'Renamed' WHERE TestID = {test.TestID}");
            Execute($"UPDATE LuceneSuite_TestDaily SET Searches = 1 WHERE TestGuid = '{DemoTestSeeder.TestGuid}' AND VariantKey = 'b'");
            CacheHelper.TouchKey($"{TestInfo.OBJECT_TYPE}|all");
            await Seeder(services, Environments.Development).StartAsync(CancellationToken.None);

            Assert.Equal((1, 2 * DemoTestSeeder.RunDays), Counts());
            Assert.Equal(["Renamed"], Strings($"SELECT DisplayName FROM LuceneSuite_Test WHERE TestGuid = '{DemoTestSeeder.TestGuid}'"));
            Assert.Equal(DemoTestSeeder.RunDays,
                Scalar($"SELECT SUM(Searches) FROM LuceneSuite_TestDaily WHERE TestGuid = '{DemoTestSeeder.TestGuid}' AND VariantKey = 'b'"));
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>The seeder in the given environment at <see cref="Now"/>, with the given <c>Heartwood:SeedDemoTests</c> value (unset by default).</summary>
    private static DemoTestSeeder Seeder(IServiceProvider services, string environment, string? seed = null) => new(
        services.GetRequiredService<IInfoProvider<TestInfo>>(),
        services.GetRequiredService<IInfoProvider<TestVariantInfo>>(),
        services.GetRequiredService<IInfoProvider<TestDailyInfo>>(),
        new HostingEnvironment { EnvironmentName = environment },
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Heartwood:SeedDemoTests"] = seed }).Build(),
        new ManualClock(Now),
        NullLogger<DemoTestSeeder>.Instance);

    /// <summary>The demo test's stored tests and daily rows.</summary>
    private static (int Tests, int Days) Counts() => (
        Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE TestGuid = '{DemoTestSeeder.TestGuid}'"),
        Scalar($"SELECT COUNT(*) FROM LuceneSuite_TestDaily WHERE TestGuid = '{DemoTestSeeder.TestGuid}'"));

    /// <summary>Installs the Suite's tables and returns Kentico's services.</summary>
    private static IServiceProvider Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        return services;
    }

    /// <summary>Deletes the demo test, its variants and its daily rows, and clears the cached tests.</summary>
    private static void Cleanup()
    {
        Execute(
            $"""
            DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.TestGuid = '{DemoTestSeeder.TestGuid}';
            DELETE FROM LuceneSuite_Test WHERE TestGuid = '{DemoTestSeeder.TestGuid}';
            DELETE FROM LuceneSuite_TestDaily WHERE TestGuid = '{DemoTestSeeder.TestGuid}';
            """);
        CacheHelper.TouchKey($"{TestInfo.OBJECT_TYPE}|all");
        CacheHelper.TouchKey($"{TestVariantInfo.OBJECT_TYPE}|all");
    }
}
