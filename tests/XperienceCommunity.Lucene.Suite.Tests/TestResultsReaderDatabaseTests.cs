using CMS.DataEngine;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class TestResultsReaderDatabaseTests
{
    private const string Index = "abtest-results";
    private static readonly DateOnly Day1 = new(2030, 4, 1);
    private static readonly DateOnly Day2 = new(2030, 4, 2);

    // Bug: the report sums another test's or out-of-range days, leaves out a variant without counts, or divides by zero (NaN or a crash)
    // instead of showing no rate.
    [DatabaseFact]
    public void Totals_SumEachVariantOverTheRunOrRange_WithNoRateAtAZeroDenominator()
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
        var days = services.GetRequiredService<IInfoProvider<TestDailyInfo>>();
        Cleanup();
        try
        {
            var test = new TestInfo { TestGuid = Guid.NewGuid(), IndexName = Index, DisplayName = "Results", Status = TestInfo.StatusRunning, LastModified = DateTime.UtcNow };
            tests.Set(test);
            foreach (string key in new[] { "b", "control", "c" })
            {
                variants.Set(new TestVariantInfo { TestID = test.TestID, VariantKey = key, DisplayName = key, TrafficPercent = key == "control" ? 34 : 33 });
            }

            var other = Guid.NewGuid();
            days.BulkInsert(new[]
            {
                new TestKpi(Day1, test.TestGuid, "control", Index, 10, 2, 4, 5, 9, 1, 2, 3),
                new TestKpi(Day2, test.TestGuid, "control", Index, 20, 1, 6, 6, 8, 2, 2, 4),
                new TestKpi(Day1, test.TestGuid, "b", Index, 8, 8, 0, 0, 0, 0, 0, 2),
                new TestKpi(Day1, other, "control", Index, 99, 0, 0, 0, 0, 0, 0, 9),
            }.Select(DailyRollupStore.ToInfo));
            var reader = new TestResultsReader(days, tests, variants);

            var run = reader.Read(test.TestGuid);
            var fromDay2 = reader.Read(test.TestGuid, from: Day2);

            Assert.Equal(
                [
                    new VariantTotals("control", 30, 3, 10, 11, 17, 3, 4, 7),
                    new VariantTotals("b", 8, 8, 0, 0, 0, 0, 0, 2),
                    new VariantTotals("c", 0, 0, 0, 0, 0, 0, 0, 0),
                ],
                run);
            Assert.Equal((10 / 30.0, 0.1, 0.1, 17 / 11.0), (run[0].ClickThroughRate, run[0].ZeroResultRate, run[0].ConversionRate, run[0].AverageClickPosition));
            Assert.Equal((0.0, 1.0, (double?)null), (run[1].ClickThroughRate, run[1].ZeroResultRate, run[1].AverageClickPosition));
            Assert.Equal(((double?)null, (double?)null, (double?)null, (double?)null), (run[2].ClickThroughRate, run[2].ZeroResultRate, run[2].ConversionRate, run[2].AverageClickPosition));
            Assert.Equal([20, 0, 0], fromDay2.Select(totals => totals.Searches));
            Assert.Equal([10, 8, 0], reader.Read(test.TestGuid, to: Day1).Select(totals => totals.Searches));
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>Deletes this class's tests, variants and daily counts with raw SQL.</summary>
    private static void Cleanup() =>
        Execute(
            $"""
            DELETE FROM LuceneSuite_TestDaily WHERE IndexName = '{Index}';
            DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.IndexName = '{Index}';
            DELETE FROM LuceneSuite_Test WHERE IndexName = '{Index}';
            """);
}
