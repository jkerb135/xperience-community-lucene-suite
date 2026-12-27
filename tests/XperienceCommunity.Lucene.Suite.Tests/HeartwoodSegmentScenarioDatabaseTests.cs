using System.Text.Json;

using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;
using CMS.Modules;

using Heartwood.Features.Search.Rules;
using Heartwood.Features.Search.Segments;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's demo segments and Woodturners rule, seeded on startup in Development, against the database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class HeartwoodSegmentScenarioDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 2, 9, 14, 0, TimeSpan.Zero);
    private static readonly Guid Item = new("5d0c1e7a-2b9f-4c36-8a41-e6f3b72d9c05");

    // Bug: the segments are seeded outside Development or when switched off, a restart adds second copies or more history, history is written
    // for days outside the seeded 28 or for another index, a segment's counts aren't its share, or the all-searches rows change.
    [DatabaseFact]
    public async Task DemoSegments_AreSeededOnceInDevelopment_WithAShareOfTheSeededDaysOnly()
    {
        var services = Install();
        Cleanup();
        try
        {
            // The store's all-searches history: the first seeded day, the last one, the day before the first, the seeding day and another index.
            Execute(
                """
                INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                    LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9)
                VALUES ('2030-04-04', 'Heartwood', 'chisel', 10, 0, 10, 5, 6, 20, 1, 1, 9, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0),
                       ('2030-05-01', 'Heartwood', 'gouge', 3, 0, 3, 0, 0, 0, 0, 0, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0),
                       ('2030-04-03', 'Heartwood', 'chisel', 50, 0, 50, 0, 0, 0, 0, 0, 50, 50, 0, 0, 0, 0, 0, 0, 0, 0, 0),
                       ('2030-05-02', 'Heartwood', 'chisel', 50, 0, 50, 0, 0, 0, 0, 0, 50, 50, 0, 0, 0, 0, 0, 0, 0, 0, 0),
                       ('2030-04-10', 'Other', 'chisel', 50, 0, 50, 0, 0, 0, 0, 0, 50, 50, 0, 0, 0, 0, 0, 0, 0, 0, 0);
                """);
            Execute($"INSERT INTO LuceneSuite_ItemDaily (Day, IndexName, ItemGuid, ClickedSearches, ClickPositionSum, Conversions) VALUES ('2030-04-10', 'Heartwood', '{Item}', 10, 30, 2)");
            string allSearches = Totals(0);

            await Seeder(services, Environments.Production).StartAsync(CancellationToken.None);
            await Seeder(services, Environments.Development, seed: "false").StartAsync(CancellationToken.None);
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Segment WHERE SegmentGuid IN ({Guids})"));

            var log = new RecordingLogger<DemoSegmentSeeder>();
            await Seeder(services, Environments.Development, log: log).StartAsync(CancellationToken.None);
            await Seeder(services, Environments.Development, log: log).StartAsync(CancellationToken.None);
            Assert.Empty(log.Exceptions);

            CacheHelper.TouchKey($"{SegmentInfo.OBJECT_TYPE}|all");
            Assert.Equal([("Heartwood searchers", true, new DateTime(2030, 4, 4)), ("Signed-in members", true, new DateTime(2030, 4, 4))],
                services.GetRequiredService<IInfoProvider<SegmentInfo>>().Get()
                    .WhereIn(nameof(SegmentInfo.SegmentGuid), new[] { DemoSegmentSeeder.SignedInMembers.Guid, DemoSegmentSeeder.HeartwoodSearchers.Guid })
                    .OrderBy(nameof(SegmentInfo.DisplayName))
                    .ToList()
                    .Select(segment => (segment.DisplayName, segment.Enabled, segment.RecordedSinceUtc!.Value)));
            // 20 %: the 3 gouge searches round down to none, so only the chisel day remains; 35 %: both seeded days.
            Assert.Equal("2030-04-04|chisel|2|1|0|4|1", Totals(SegmentId(DemoSegmentSeeder.SignedInMembers)));
            Assert.Equal("2030-04-04|chisel|3|1|0|7|3,2030-05-01|gouge|1|0|0|0|1", Totals(SegmentId(DemoSegmentSeeder.HeartwoodSearchers)));
            Assert.Equal("2|6|0", Items(SegmentId(DemoSegmentSeeder.SignedInMembers)));
            Assert.Equal("3|10|0", Items(SegmentId(DemoSegmentSeeder.HeartwoodSearchers)));
            Assert.Equal(allSearches, Totals(0));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the Woodturners rule isn't created (its role is missing when the rule is saved), or it fires without the role assumed, or not with it.
    [DatabaseFact]
    public async Task WoodturnersRule_FiresOnlyWhenTheQueryTesterAssumesTheRole()
    {
        var services = Install();
        Cleanup();
        try
        {
            var rules = new SuiteRuleService(services.GetRequiredService<IInfoProvider<RuleInfo>>(), new KnownIndexes("Heartwood"),
                new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]),
                new RuleNames(services.GetRequiredService<IInfoProvider<ContactGroupInfo>>(), services.GetRequiredService<IInfoProvider<MemberRoleInfo>>(), new CustomerDataPlatformGuard(false)));
            WoodturnersRuleSeeder Seeder(string environment) => new(services.GetRequiredService<IInfoProvider<MemberRoleInfo>>(), rules,
                new HostingEnvironment { EnvironmentName = environment }, new ConfigurationBuilder().Build(), NullLogger<WoodturnersRuleSeeder>.Instance);

            await Seeder(Environments.Production).StartAsync(CancellationToken.None);
            Assert.Null(await rules.GetAsync(WoodturnersRuleSeeder.RuleGuid));

            await Seeder(Environments.Development).StartAsync(CancellationToken.None);
            await Seeder(Environments.Development).StartAsync(CancellationToken.None);
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_MemberRole WHERE MemberRoleName = '{WoodturnersRuleSeeder.RoleName}'"));

            var stored = services.GetRequiredService<IInfoProvider<RuleInfo>>().Get().WhereEquals(nameof(RuleInfo.RuleGuid), WoodturnersRuleSeeder.RuleGuid).Single();
            var parsed = RuleSerializer.Parse(new RuleMetadata(stored.RuleID, "Heartwood", stored.Priority, Publication.Always), stored.Conditions, stored.Actions);
            Assert.Empty(parsed.Errors);
            bool Fires(params string[] roles)
            {
                var request = new SuiteSearchRequest
                {
                    IndexName = "Heartwood",
                    Query = "bowl",
                    IsAdminSearch = true,
                    AssumedConditions = roles.Length == 0 ? null
                        : [new("LuceneSuite.MemberRole", JsonSerializer.SerializeToElement(new { memberRoles = roles }))],
                };
                return RuleEngine.Evaluate([parsed.Definition!], RuleInput.Of(request, Now.UtcDateTime, services)).FiredRuleIds.Count > 0;
            }

            Assert.True(Fires(WoodturnersRuleSeeder.RoleName));
            Assert.False(Fires("Carvers"));
            Assert.False(Fires());
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>The seeded segments' GUIDs as a SQL list.</summary>
    private static string Guids => $"'{DemoSegmentSeeder.SignedInMembers.Guid}', '{DemoSegmentSeeder.HeartwoodSearchers.Guid}'";

    /// <summary>The segment seeder in the given environment at <see cref="Now"/>, with the given <c>Heartwood:SeedDemoSegments</c> value (unset by default).</summary>
    private static DemoSegmentSeeder Seeder(IServiceProvider services, string environment, string? seed = null, RecordingLogger<DemoSegmentSeeder>? log = null) => new(
        services.GetRequiredService<IInfoProvider<SegmentInfo>>(),
        services.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
        services.GetRequiredService<IInfoProvider<ItemDailyInfo>>(),
        new HostingEnvironment { EnvironmentName = environment },
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Heartwood:SeedDemoSegments"] = seed }).Build(),
        new ManualClock(Now),
        log ?? (ILogger<DemoSegmentSeeder>)NullLogger<DemoSegmentSeeder>.Instance);

    /// <summary>The ID of a seeded segment.</summary>
    private static int SegmentId(DemoSegmentSeeder.Seeded seeded) => Scalar($"SELECT SegmentID FROM LuceneSuite_Segment WHERE SegmentGuid = '{seeded.Guid}'");

    /// <summary>A segment's query rows: day, query, searches, clicked searches, conversions, position sum and sessions, comma-separated.</summary>
    private static string Totals(int segmentId) => string.Join(',', Strings(
        $"""
        SELECT CONVERT(nvarchar, Day, 23) + '|' + QueryText + '|' + CONCAT_WS('|', Searches, ClickedSearches, Conversions, ClickPositionSum, SessionCount)
        FROM LuceneSuite_SearchDaily WHERE SegmentID = {segmentId} AND Day BETWEEN '2030-04-01' AND '2030-05-31' ORDER BY Day, IndexName, QueryText
        """));

    /// <summary>A segment's item row on 2030-04-10: clicked searches, position sum and the number of other rows.</summary>
    private static string Items(int segmentId) => string.Join('|',
        Scalar($"SELECT SUM(ClickedSearches) FROM LuceneSuite_ItemDaily WHERE SegmentID = {segmentId} AND ItemGuid = '{Item}'"),
        Scalar($"SELECT CAST(SUM(ClickPositionSum) AS int) FROM LuceneSuite_ItemDaily WHERE SegmentID = {segmentId} AND ItemGuid = '{Item}'"),
        Scalar($"SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE SegmentID = {segmentId} AND ItemGuid <> '{Item}'"));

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

    /// <summary>Deletes the seeded segments, the test's daily rows, the Woodturners rule and role, and clears the cached objects.</summary>
    private static void Cleanup()
    {
        Execute(
            $"""
            DELETE FROM LuceneSuite_SearchDaily WHERE Day BETWEEN '2030-04-01' AND '2030-05-31';
            DELETE FROM LuceneSuite_ItemDaily WHERE Day BETWEEN '2030-04-01' AND '2030-05-31';
            DELETE FROM LuceneSuite_Segment WHERE SegmentGuid IN ({Guids});
            DELETE FROM LuceneSuite_Rule WHERE RuleGuid = '{WoodturnersRuleSeeder.RuleGuid}';
            DELETE FROM CMS_MemberRole WHERE MemberRoleName = '{WoodturnersRuleSeeder.RoleName}';
            """);
        CacheHelper.TouchKey($"{SegmentInfo.OBJECT_TYPE}|all");
        CacheHelper.TouchKey($"{RuleInfo.OBJECT_TYPE}|all");
        CacheHelper.TouchKey($"{MemberRoleInfo.OBJECT_TYPE}|all");
    }
}
