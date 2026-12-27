using System.Text.Json;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using Flag = XperienceCommunity.Lucene.Suite.Tests.RuleEvaluationSearchTests.FlagCondition;
using FlagProperties = XperienceCommunity.Lucene.Suite.Tests.RuleEvaluationSearchTests.FlagProperties;

[assembly: RegisterRuleCondition<XperienceCommunity.Lucene.Suite.Tests.SuiteRuleServiceDatabaseTests.UnreadableCondition>("Tests.Service.Unreadable", "Unreadable settings")]

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SuiteRuleServiceDatabaseTests
{
    private const string Index = "service-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly Guid Machine = new("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid Grinder = new("bbbbbbbb-0000-0000-0000-000000000002");

    // The machine outranks the grinder on "espresso" (two title hits), so a pin of the grinder shows the rule fired.
    private static readonly IndexSearcher Searcher = Build(
        [new StringField(BaseDocumentProperties.ITEM_GUID, Machine.ToString(), Field.Store.YES), new TextField("Title", "Espresso Machines espresso", Field.Store.YES)],
        [new StringField(BaseDocumentProperties.ITEM_GUID, Grinder.ToString(), Field.Store.YES), new TextField("Title", "Espresso Grinders", Field.Store.YES)]);

    // Bug: a rule saved from code is stored in a shape the engine misreads (wrong group logic, lost custom condition), or a search keeps the
    // cached rule after an update until the site restarts.
    [DatabaseFact]
    public async Task Create_WithPresetAndCustomConditionsInTwoGroups_FiresOnSearch_AndAnUpdateTakesEffectAtOnce()
    {
        var (service, infos) = Install();
        await LeaveTestContext();
        Cleanup();
        try
        {
            var rule = new SuiteRule
            {
                IndexName = Index,
                Name = "Grinder first",
                PublishedFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Match = RuleMatch.All,
                Groups =
                [
                    new SuiteRuleGroup { Match = RuleMatch.Any, Conditions = [SuiteRuleCondition.QueryText(RuleAnchoring.Contains, "espresso"), SuiteRuleCondition.Facet("Type", "None")] },
                    new SuiteRuleGroup { Conditions = [SuiteRuleCondition.Of<Flag, FlagProperties>(new() { Matches = true })] },
                ],
                Actions = [SuiteRuleAction.Pin(Grinder, 1)],
            };
            var search = new Search(infos);

            var created = await service.CreateAsync(rule);
            int id = Scalar($"SELECT RuleID FROM LuceneSuite_Rule WHERE RuleGuid = '{created.Rule!.Guid}'");
            var fired = search.Run("espresso");

            Assert.Equal([id], fired.FiredRuleIds);
            Assert.Equal(Grinder, fired.Hits[0].ItemGuid);

            var updated = await service.UpdateAsync(rule with
            {
                Guid = created.Rule.Guid,
                Groups = [rule.Groups[0], new SuiteRuleGroup { Conditions = [SuiteRuleCondition.Of<Flag, FlagProperties>(new() { Matches = false })] }],
            });
            var notFired = search.Run("espresso");

            Assert.True(updated.Succeeded);
            Assert.Empty(notFired.FiredRuleIds);
            Assert.Equal(Machine, notFired.Hits[0].ItemGuid);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: validation stops at the first error, reports a path the developer cannot find in the model, or saves part of an invalid rule.
    [DatabaseFact]
    public async Task Validate_ReturnsEveryErrorAtOnce_WithPathsIntoTheModel_AndCreateSavesNothing()
    {
        var (service, _) = Install();
        await LeaveTestContext();
        Cleanup();
        try
        {
            var rule = new SuiteRule
            {
                IndexName = "no-such-index",
                Name = " ",
                Groups =
                [
                    new SuiteRuleGroup
                    {
                        Conditions =
                        [
                            SuiteRuleCondition.QueryText(RuleAnchoring.Contains, " "),
                            SuiteRuleCondition.Of<UnregisteredCondition>(),
                            SuiteRuleCondition.Of<UnreadableCondition, UnreadableProperties>(new()),
                        ],
                    },
                    .. Enumerable.Range(0, 25).Select(_ => new SuiteRuleGroup()),
                ],
                Actions = [SuiteRuleAction.Pin(Grinder, 301)],
            };
            (string, string)[] expected =
            [
                ("actions[0].properties.position", "oneto"),
                ("groups", "groups.toomany"),
                ("groups[0].conditions[0].properties.pattern", "pattern.empty"),
                ("groups[0].conditions[1]", "rule.type.unregistered"),
                ("groups[0].conditions[2].properties", "wrongtype"),
                ("indexName", "rule.index.unknown"),
                ("name", "requiredmaxlength"),
            ];
            int before = Scalar("SELECT COUNT(*) FROM LuceneSuite_Rule");

            var errors = await service.ValidateAsync(rule);
            var created = await service.CreateAsync(rule);

            Assert.Equal(expected, errors.Select(error => (error.Path, error.Code)).Order());
            Assert.Contains(errors, error => error.Message == "Required, at most 200 characters.");
            Assert.Equal((false, (SuiteRule?)null), (created.Succeeded, created.Rule));
            Assert.Equal(expected, created.Errors.Select(error => (error.Path, error.Code)).Order());
            Assert.Equal(before, Scalar("SELECT COUNT(*) FROM LuceneSuite_Rule"));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: an update creates a second rule or changes the GUID, an unknown or taken GUID is written anyway, or delete reports success twice.
    [DatabaseFact]
    public async Task Update_KeepsTheGuid_UnknownOrTakenGuidsFail_AndDeleteIsFalseTheSecondTime()
    {
        var (service, _) = Install();
        await LeaveTestContext();
        Cleanup();
        try
        {
            var rule = new SuiteRule
            {
                IndexName = Index,
                Name = "Coffee",
                Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.QueryText(RuleAnchoring.Is, "coffee")] }],
                Actions = [SuiteRuleAction.Hide(Machine)],
            };
            var guid = (await service.CreateAsync(rule)).Rule!.Guid;

            var updated = await service.UpdateAsync(rule with
            {
                Guid = guid,
                Name = "Grinders",
                Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.QueryText(RuleAnchoring.Contains, "  Coffee  GRINDER ")] }],
            });
            var loaded = await service.GetAsync(guid);

            Assert.Equal(guid, updated.Rule!.Guid);
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Rule WHERE IndexName = '{Index}'"));
            Assert.Equal("Grinders", loaded!.Name);
            var pattern = Assert.IsType<QueryTextConditionProperties>(Assert.Single(Assert.Single(loaded.Groups).Conditions).Properties).Pattern;
            Assert.Equal("coffee grinder", pattern);
            Assert.Equal([guid], (await service.ListAsync(Index)).Select(listed => listed.Guid));

            var unknown = await service.UpdateAsync(rule with { Guid = Guid.NewGuid() });
            var taken = await service.CreateAsync(rule with { Guid = guid });

            Assert.Equal([("guid", "rule.unknown")], unknown.Errors.Select(error => (error.Path, error.Code)));
            Assert.Equal([("guid", "rule.guidtaken")], taken.Errors.Select(error => (error.Path, error.Code)));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Rule WHERE IndexName = '{Index}'"));

            Assert.Equal((true, false), (await service.DeleteAsync(guid), await service.DeleteAsync(guid)));
            Assert.Null(await service.GetAsync(guid));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: two creates with one GUID at once (web-farm instances seeding at their first start) both pass the GUID check and store the rule twice.
    [DatabaseFact]
    public async Task ConcurrentCreates_WithOneGuid_StoreOneRule_AndTheOtherIsRefused()
    {
        var (service, _) = Install();
        await LeaveTestContext();
        Cleanup();
        try
        {
            var rule = new SuiteRule
            {
                Guid = Guid.NewGuid(),
                IndexName = Index,
                Name = "Seeded",
                Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.QueryText(RuleAnchoring.Is, "coffee")] }],
                Actions = [SuiteRuleAction.Hide(Machine)],
            };

            // Each create starts without the test's Kentico context, as two editors' requests would: Kentico's ambient context is not safe
            // to share between threads, and two tasks that inherit it write to the same container at once.
            Task<SuiteRuleResult> Create()
            {
                using (ExecutionContext.SuppressFlow())
                {
                    return Task.Run(() => service.CreateAsync(rule));
                }
            }

            var results = await Task.WhenAll(Create(), Create());

            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Rule WHERE RuleGuid = '{rule.Guid}'"));
            Assert.Single(results, result => result.Succeeded);
            Assert.Equal([("guid", "rule.guidtaken")], results.Single(result => !result.Succeeded).Errors.Select(error => (error.Path, error.Code)));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a developer's update drops (or rewrites) a condition of a package that is no longer installed.
    [DatabaseFact]
    public async Task Get_KeepsAnEntryWhoseTypeIsNoLongerRegistered_AndUpdateWritesItBackUnchanged()
    {
        var (service, infos) = Install();
        await LeaveTestContext();
        Cleanup();
        try
        {
            var guid = (await service.CreateAsync(new SuiteRule
            {
                IndexName = Index,
                Name = "Tea",
                Groups = [new SuiteRuleGroup { Conditions = [SuiteRuleCondition.QueryText(RuleAnchoring.Is, "tea"), SuiteRuleCondition.Of<Flag, FlagProperties>(new() { Matches = true })] }],
                Actions = [SuiteRuleAction.Hide(Grinder)],
            })).Rule!.Guid;
            string stored = Stored(infos, guid);
            var withoutTests = new SuiteRuleService(infos, new KnownIndexes(Index), new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]), KnownNames.Every);

            var loaded = (await withoutTests.GetAsync(guid))!;
            var kept = loaded.Groups[0].Conditions[1];
            var updated = await withoutTests.UpdateAsync(loaded with { Name = "Tea renamed" });

            Assert.Equal((null, "Tests.Eval.Flag"), (kept.Type, kept.Identifier));
            Assert.True(Assert.IsType<JsonElement>(kept.Properties).GetProperty("matches").GetBoolean());
            Assert.True(updated.Succeeded);
            Assert.Equal(stored, Stored(infos, guid));
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>The service with this assembly's rule types, on the test database with the Suite's tables installed.</summary>
    private static (SuiteRuleService Service, IInfoProvider<RuleInfo> Infos) Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var infos = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        return (new SuiteRuleService(infos, new KnownIndexes(Index), Registry(), KnownNames.Every), infos);
    }

    private static RuleTypeRegistry Registry() => new([typeof(SuiteRuleServiceDatabaseTests).Assembly, typeof(RuleTypeRegistry).Assembly]);

    private static string Stored(IInfoProvider<RuleInfo> infos, Guid guid) =>
        infos.Get().WhereEquals(nameof(RuleInfo.RuleGuid), guid).Single().Conditions;

    private static void Cleanup()
    {
        Execute($"DELETE FROM LuceneSuite_Rule WHERE IndexName = '{Index}'");
        CacheHelper.TouchKey($"{RuleInfo.OBJECT_TYPE}|all");
    }

    private static IndexSearcher Build(params Document[] documents)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (var document in documents)
            {
                writer.AddDocument(document);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>Searches the in-memory index with the stored rules, read through the Suite's cached rule provider.</summary>
    /// <param name="infos">The stored rules.</param>
    private sealed class Search(IInfoProvider<RuleInfo> infos)
    {
        private readonly SuiteSearchService service = Create(infos);

        public SuiteSearchResponse Run(string query)
        {
            var request = new SuiteSearchRequest { IndexName = Index, Query = query, TrackAnalytics = false };
            return service.SearchWithRules(request, executor => executor.Search(request, Analyzer, Searcher));
        }

        private static SuiteSearchService Create(IInfoProvider<RuleInfo> infos)
        {
            var options = new SuiteSearchOptions();
            options.SearchFields[Index] = new() { ["Title"] = 1f };
            var services = new ServiceCollection().AddSingleton(Registry()).AddSingleton(Options.Create(options)).BuildServiceProvider();
            var rules = new RuleProvider(infos, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(options), TimeProvider.System, NullLogger<RuleProvider>.Instance);
            return new SuiteSearchService(null!, null!, services, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options),
                rules, FixedSynonyms.None, FixedStopwords.None, FixedSuggestionLists.None, new HttpContextAccessor(), TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
        }
    }

    /// <summary>A condition no attribute registers.</summary>
    public sealed class UnregisteredCondition : RuleCondition
    {
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(true);
    }

    /// <summary>Settings that cannot be written as JSON.</summary>
    public sealed class UnreadableProperties : IRuleConditionProperties
    {
        public Type Kind { get; set; } = typeof(string);
    }

    /// <summary>A registered condition whose settings cannot be stored.</summary>
    public sealed class UnreadableCondition : RuleCondition<UnreadableProperties>
    {
        public override ValueTask<bool> Evaluate(UnreadableProperties properties, RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(true);
    }
}
