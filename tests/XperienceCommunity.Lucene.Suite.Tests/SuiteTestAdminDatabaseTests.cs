using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class SuiteTestAdminDatabaseTests
{
    private const string Index = "abtest-admin";
    private static readonly DateTimeOffset Now = new(2030, 5, 2, 9, 14, 0, TimeSpan.Zero);

    // Bug: an invalid test is saved, a stale editor overwrites a newer save, a running or ended test's variants or split change mid-run,
    // a second test runs on the index, a test is restarted or stopped twice, or a running test is deleted with its results.
    [DatabaseFact]
    public void Writes_AreValidatedVersioned_AndFollowTheTestsStatus()
    {
        var (admin, _, _) = Admin();
        Cleanup();
        try
        {
            var invalid = admin.Save(new TestEdit(null, Index, "", null, [V("control", 60), V("b", 30)]), null);
            Assert.Equal(TestAdminOutcome.Invalid, invalid.Outcome);
            Assert.Equal(["name", "variants"], invalid.Errors.Select(error => error.Path));
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            var created = admin.Save(new TestEdit(null, Index, "Ranking", "  ", [V("control", 50), V("b", 50, """{"settings":{"synonymWeight":0.4}}""")]), null);
            Assert.Equal(TestAdminOutcome.Done, created.Outcome);
            var test = created.Test!;
            Assert.Equal((TestInfo.StatusDraft, (string?)null), (Read(test.TestID).Status, Read(test.TestID).Description));
            Assert.Equal(TestAdminOutcome.Stale, admin.Save(Edit(test, "Renamed", [V("control", 50), V("b", 50)]), "2000-01-01").Outcome);

            // A Draft's variants change freely: a third variant re-splits the traffic.
            var draft = admin.Save(Edit(test, "Ranking", [V("control", 34), V("b", 33, """{"settings":{"synonymWeight":0.4}}"""), V("c", 33)]), test.Version);
            Assert.Equal(TestAdminOutcome.Done, draft.Outcome);
            Assert.Equal(["b:33", "c:33", "control:34"], Variants(test.TestID));

            var started = admin.Start(test.TestID, draft.Test!.Version);
            Assert.Equal(TestAdminOutcome.Done, started.Outcome);
            Assert.Equal((TestInfo.StatusRunning, (DateTime?)Now.UtcDateTime), (Read(test.TestID).Status, Read(test.TestID).StartedUtc));
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Start(test.TestID, started.Test!.Version).Outcome);

            // While it runs, the names change and the variants and split do not.
            string version = started.Test!.Version;
            var renamed = admin.Save(Edit(test, "Ranking 2", [V("control", 34), V("b", 33, """{"settings":{"synonymWeight":0.4}}""", "Lighter synonyms"), V("c", 33)]), version);
            Assert.Equal(TestAdminOutcome.Done, renamed.Outcome);
            Assert.Equal("Ranking 2", Read(test.TestID).DisplayName);
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_TestVariant WHERE TestID = {test.TestID} AND DisplayName = 'Lighter synonyms'"));
            version = renamed.Test!.Version;
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(test, "Ranking 3", [V("control", 50), V("b", 25), V("c", 25)]), version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(test, "Ranking 3", [V("control", 34), V("b", 33, """{"settings":{"synonymWeight":0.9}}"""), V("c", 33)]), version).Outcome);
            Assert.Equal(("Ranking 2", 3), (Read(test.TestID).DisplayName, Variants(test.TestID).Count));

            // The database's one-running-test index refuses a second start, answered with the running test.
            var second = admin.Save(new TestEdit(null, Index, "Other", null, [V("control", 50), V("b", 50)]), null).Test!;
            var refused = admin.Start(second.TestID, second.Version);
            Assert.Equal(TestAdminOutcome.AnotherRunning, refused.Outcome);
            Assert.Equal(test.TestID, refused.RunningTest!.TestID);
            Assert.Equal(TestInfo.StatusDraft, Read(second.TestID).Status);

            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Delete(test.TestID, version).Outcome);
            Assert.Equal(TestAdminOutcome.Stale, admin.Stop(test.TestID, started.Test.Version).Outcome);
            var stopped = admin.Stop(test.TestID, version);
            Assert.Equal(TestAdminOutcome.Done, stopped.Outcome);
            Assert.Equal((TestInfo.StatusStopped, (DateTime?)Now.UtcDateTime), (Read(test.TestID).Status, Read(test.TestID).StoppedUtc));
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Stop(test.TestID, stopped.Test!.Version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Start(test.TestID, stopped.Test.Version).Outcome);

            // An ended test keeps its variants' names as its results show them; its own name still changes.
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(test, "Ranking 2", [V("control", 34, name: "Today"), V("b", 33, """{"settings":{"synonymWeight":0.4}}""", "Lighter synonyms"), V("c", 33)]), stopped.Test.Version).Outcome);
            Assert.Equal(TestAdminOutcome.Done, admin.Save(Edit(test, "Ranking, ended", [V("control", 34), V("b", 33, """{"settings":{"synonymWeight":0.4}}""", "Lighter synonyms"), V("c", 33)]), stopped.Test.Version).Outcome);

            Execute($"INSERT INTO LuceneSuite_TestDaily (Day, TestGuid, VariantKey, IndexName, Searches, ZeroResultSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount) VALUES ('2030-05-03', '{test.TestGuid}', 'b', '{Index}', 1, 0, 0, 0, 0, 0, 0, 1)");
            string ended = Read(test.TestID).Version;
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Delete(test.TestID, null).Outcome);
            Assert.Equal(TestAdminOutcome.Stale, admin.Delete(test.TestID, stopped.Test.Version).Outcome);
            Assert.Equal(TestAdminOutcome.Done, admin.Delete(test.TestID, ended).Outcome);
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_TestVariant WHERE TestID = {test.TestID}"));
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_TestDaily WHERE TestGuid = '{test.TestGuid}'"));
            Assert.Equal(TestAdminOutcome.NotFound, admin.Delete(test.TestID, ended).Outcome);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: creating, editing, starting, stopping or deleting a test (each changes what visitors find or removes the evidence) leaves no audit
    // entry, an entry is written for a refused write, or an entry spans several lines.
    [DatabaseFact]
    public void EachWriteMade_LeavesOneEventLogLine_NamingTheTest()
    {
        var (admin, _, log) = Admin();
        Cleanup();
        try
        {
            var created = admin.Save(new TestEdit(null, Index, "Line\nbreak", null, [V("control", 50), V("b", 50)]), null).Test!;
            var saved = admin.Save(Edit(created, "Renamed", [V("control", 50), V("b", 50)]), created.Version).Test!;
            Assert.Equal(TestAdminOutcome.Stale, admin.Save(Edit(created, "Stale", [V("control", 50), V("b", 50)]), created.Version).Outcome);
            var started = admin.Start(saved.TestID, saved.Version).Test!;
            var stopped = admin.Stop(started.TestID, started.Version).Test!;
            admin.Delete(stopped.TestID, stopped.Version);

            string test = $"Test {created.TestID}";
            Assert.Equal(
                [
                    ("TEST_SAVE", $"{test} 'Line break' on index '{Index}': created."),
                    ("TEST_SAVE", $"{test} 'Renamed' on index '{Index}': saved."),
                    ("TEST_START", $"{test} 'Renamed' on index '{Index}': started."),
                    ("TEST_STOP", $"{test} 'Renamed' on index '{Index}': stopped without applying a variant."),
                    ("TEST_DELETE", $"{test} 'Renamed' on index '{Index}': deleted with its results."),
                ],
                log.Events.Select(logged => (logged.EventCode, logged.EventDescription)));
            Assert.All(log.Events, logged => Assert.Equal(SuiteChangeLog.Source, logged.Source));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a save that changes only a Draft's variants keeps the test's version, so a second editor's save or start with the version they
    // loaded before it still wins and overwrites or starts the other editor's variants.
    [DatabaseFact]
    public void SavingOnlyTheVariants_ChangesTheVersion_SoAnOlderVersionIsStale()
    {
        var (admin, _, _) = Admin();
        Cleanup();
        try
        {
            var created = admin.Save(new TestEdit(null, Index, "Same", "Notes", [V("control", 50), V("b", 50)]), null).Test!;
            string loaded = created.Version;

            var saved = admin.Save(Edit(created, "Same", [V("control", 50), V("b", 50, """{"settings":{"synonymWeight":0.4}}""")]) with { Description = "Notes" }, loaded);

            Assert.Equal(TestAdminOutcome.Done, saved.Outcome);
            Assert.NotEqual(loaded, saved.Test!.Version);
            Assert.Equal(saved.Test.Version, Read(created.TestID).Version);
            Assert.Equal(TestAdminOutcome.Stale, admin.Save(Edit(created, "Same", [V("control", 60), V("b", 40)]) with { Description = "Notes" }, loaded).Outcome);
            Assert.Equal(TestAdminOutcome.Stale, admin.Start(created.TestID, loaded).Outcome);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the editor's own serialization of unchanged variants (member order, spacing, number format, GUID case, rule order) blocks renaming a
    // running test, or a real change to its variants slips through as a rename.
    [DatabaseFact]
    public void RunningTest_ComparesItsVariantsByMeaning_NotByText()
    {
        var (admin, rules, _) = Admin();
        Cleanup();
        try
        {
            var first = Rule(rules, "Promote", enabled: true);
            var second = Rule(rules, "Feature", enabled: true);
            var third = Rule(rules, "Clearance", enabled: true);
            string stored = $$"""{"settings":{"fieldWeights":{"Title":2,"Summary":1},"synonymWeight":0.4},"rulesOff":["{{first.RuleGuid}}","{{second.RuleGuid}}"]}""";
            var draft = admin.Save(new TestEdit(null, Index, "Ranking", null, [V("control", 50), V("b", 50, stored)]), null).Test!;
            string version = admin.Start(draft.TestID, draft.Version).Test!.Version;

            string Changes(string weights, string rulesOff) =>
                $$"""{ "rulesOff": [ {{rulesOff}} ], "settings": { "synonymWeight": 0.40, "fieldWeights": { {{weights}} } } }""";
            string reordered = $"\"{second.RuleGuid.ToString().ToUpperInvariant()}\", \"{first.RuleGuid.ToString().ToUpperInvariant()}\"";
            var renamed = admin.Save(Edit(draft, "Ranking, renamed", [V("control", 50), V("b", 50, Changes("\"Title\": 2.0, \"Summary\": 1", reordered))]), version);

            Assert.Equal(TestAdminOutcome.Done, renamed.Outcome);
            Assert.Equal("Ranking, renamed", Read(draft.TestID).DisplayName);
            version = renamed.Test!.Version;
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(draft, "Again", [V("control", 50), V("b", 50, Changes("\"Title\": 3, \"Summary\": 1", reordered))]), version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(draft, "Again", [V("control", 50), V("b", 50, Changes("\"Summary\": 1, \"Title\": 2", reordered))]), version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(draft, "Again", [V("control", 50), V("b", 50, Changes("\"Title\": 2, \"Summary\": 1", $"{reordered}, \"{third.RuleGuid}\""))]), version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Save(Edit(draft, "Again", [V("control", 50), V("control", 50)]), version).Outcome);
            Assert.Equal(("Ranking, renamed", stored), (Read(draft.TestID).DisplayName, Strings($"SELECT Changes FROM LuceneSuite_TestVariant WHERE TestID = {draft.TestID} AND VariantKey = 'b'").Single()));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a test saved while valid starts after a rule it turns off was disabled, so the variant would differ from the control in nothing.
    [DatabaseFact]
    public void Start_ChecksTheSavedTestAgain_WithTheIndexsCurrentRules()
    {
        var (admin, rules, _) = Admin();
        Cleanup();
        try
        {
            var rule = Rule(rules, "Promote", enabled: true);
            var test = admin.Save(new TestEdit(null, Index, "Without promo", null, [V("control", 50), V("b", 50, $$"""{"rulesOff":["{{rule.RuleGuid}}"]}""")]), null).Test!;
            rule.PublishedFromUtc = null;
            rules.Set(rule);

            var result = admin.Start(test.TestID, test.Version);

            Assert.Equal(TestAdminOutcome.Invalid, result.Outcome);
            Assert.Equal(["variants[0].changes.rulesOff[0]"], result.Errors.Select(error => error.Path));
            Assert.Equal(TestInfo.StatusDraft, Read(test.TestID).Status);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: Apply changes only some of what the variant tested (or other settings), leaves a half-applied index after a failure, fails on a
    // rule deleted since, or applies twice.
    [DatabaseFact]
    public void Apply_WritesTheVariantsSettingsRankingAndRules_WithTheTestsEnd_AllOrNothing()
    {
        var (admin, rules, log) = Admin();
        var settings = KenticoServices.Value.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        Cleanup();
        EventHandler<ObjectEventArgs>? failure = null;
        try
        {
            settings.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = IndexSettingsInfo.GuidFor(Index), FieldWeights = """{"Title":2}""", SynonymWeight = 0.9 });
            var off = Rule(rules, "Promote", enabled: true);
            var on = Rule(rules, "Seasonal", enabled: false);
            var gone = Rule(rules, "Retired", enabled: false);
            string changes = $$"""{"settings":{"synonymWeight":0.4,"typoEnabled":false},"rankingMethod":"Tests.Summary","rulesOff":["{{off.RuleGuid}}"],"rulesOn":["{{on.RuleGuid}}","{{gone.RuleGuid}}"]}""";
            var draft = admin.Save(new TestEdit(null, Index, "Semantic", null, [V("control", 50), V("b", 50, changes)]), null).Test!;
            string version = admin.Start(draft.TestID, draft.Version).Test!.Version;
            rules.Delete(gone);
            Assert.Equal(TestAdminOutcome.NotFound, admin.Apply(draft.TestID, "control", version).Outcome);

            // A failure after the settings and the first rule were written rolls every write back.
            failure = (_, e) =>
            {
                if (e.Object is RuleInfo { RuleGuid: var guid } && guid == on.RuleGuid)
                {
                    throw new InvalidOperationException("forced");
                }
            };
            RuleInfo.TYPEINFO.Events.Update.Before += failure;
            Assert.Throws<InvalidOperationException>(() => admin.Apply(draft.TestID, "b", version));
            RuleInfo.TYPEINFO.Events.Update.Before -= failure;
            failure = null;
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND SynonymWeight = 0.9 AND TypoEnabled IS NULL AND RankingMethod IS NULL"));
            Assert.Equal((true, false), (Enabled(off), Enabled(on)));
            Assert.Equal((TestInfo.StatusRunning, version), (Read(draft.TestID).Status, Read(draft.TestID).Version));

            var applied = admin.Apply(draft.TestID, "b", version);

            Assert.Equal(TestAdminOutcome.Done, applied.Outcome);
            Assert.Equal([gone.RuleGuid], applied.SkippedRules);
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}' AND FieldWeights = '{{\"Title\":2}}' AND SynonymWeight = 0.4 AND TypoEnabled = 0 AND RankingMethod = 'Tests.Summary'"));
            Assert.Equal((false, true), (Enabled(off), Enabled(on)));
            var test = Read(draft.TestID);
            Assert.Equal((TestInfo.StatusApplied, "b", (DateTime?)Now.UtcDateTime), (test.Status, test.AppliedVariantKey, test.StoppedUtc));
            string entry = Assert.Single(log.Events, logged => logged.EventCode == "TEST_APPLY").EventDescription;
            Assert.Contains("synonym weight 0.9", entry);
            Assert.Contains("synonym weight 0.4", entry);
            Assert.Contains("ranking method Tests.Summary", entry);
            Assert.Contains($"Rule {gone.RuleGuid} no longer exists", entry);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Apply(draft.TestID, "b", test.Version).Outcome);
            Assert.Equal(TestAdminOutcome.WrongStatus, admin.Stop(draft.TestID, test.Version).Outcome);
        }
        finally
        {
            if (failure is not null)
            {
                RuleInfo.TYPEINFO.Events.Update.Before -= failure;
            }

            Cleanup();
        }
    }

    /// <summary>The service over the test database, this assembly's ranking methods and a fixed clock, with its rule provider and event log.</summary>
    private static (SuiteTestAdmin Admin, IInfoProvider<RuleInfo> Rules, RuleEditModelTests.RecordingEventLog Log) Admin()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        var log = new RuleEditModelTests.RecordingEventLog();
        var admin = new SuiteTestAdmin(
            services.GetRequiredService<IInfoProvider<TestInfo>>(),
            services.GetRequiredService<IInfoProvider<TestVariantInfo>>(),
            rules,
            services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>(),
            new RankingMethodRegistry([typeof(TestVariantSearchTests).Assembly, typeof(RankingMethodRegistry).Assembly]),
            log,
            new ManualClock(Now));
        return (admin, rules, log);
    }

    /// <summary>A variant as the editor submits it.</summary>
    private static TestVariantDefinition V(string key, int percent, string? changes = null, string? name = null) => new(key, name ?? key, percent, changes);

    /// <summary>The editor's save of an existing test.</summary>
    private static TestEdit Edit(TestInfo test, string name, IReadOnlyList<TestVariantDefinition> variants) => new(test.TestID, Index, name, null, variants);

    /// <summary>A rule of the index without conditions or actions.</summary>
    private static RuleInfo Rule(IInfoProvider<RuleInfo> rules, string name, bool enabled)
    {
        var rule = new RuleInfo { RuleGuid = Guid.NewGuid(), IndexName = Index, DisplayName = name, PublishedFromUtc = enabled ? DateTime.UnixEpoch : null, Priority = 1, Conditions = "[]", Actions = "[]" };
        rules.Set(rule);
        return rule;
    }

    /// <summary>Whether a rule is enabled in the database.</summary>
    /// <summary>Whether the stored rule is live at the test's clock.</summary>
    private static bool Enabled(RuleInfo rule) =>
        KenticoServices.Value.GetRequiredService<IInfoProvider<RuleInfo>>().Get().WhereEquals(nameof(RuleInfo.RuleID), rule.RuleID).First().Publication().IsLiveAt(Now.UtcDateTime);

    /// <summary>A test as stored.</summary>
    private static TestInfo Read(int testId) =>
        KenticoServices.Value.GetRequiredService<IInfoProvider<TestInfo>>().Get().WhereEquals(nameof(TestInfo.TestID), testId).First();

    /// <summary>A test's stored variants as key:percent, by key.</summary>
    private static List<string> Variants(int testId) => Strings($"SELECT VariantKey + ':' + CAST(TrafficPercent AS nvarchar(3)) FROM LuceneSuite_TestVariant WHERE TestID = {testId} ORDER BY VariantKey");

    /// <summary>Deletes this class's tests, variants, daily counts, rules and index settings with raw SQL and clears their caches.</summary>
    private static void Cleanup()
    {
        Execute(
            $"""
            DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.IndexName = '{Index}';
            DELETE FROM LuceneSuite_Test WHERE IndexName = '{Index}';
            DELETE FROM LuceneSuite_TestDaily WHERE IndexName = '{Index}';
            DELETE FROM LuceneSuite_Rule WHERE IndexName = '{Index}';
            DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}';
            """);
        foreach (string objectType in new[] { TestInfo.OBJECT_TYPE, TestVariantInfo.OBJECT_TYPE, RuleInfo.OBJECT_TYPE, IndexSettingsInfo.OBJECT_TYPE })
        {
            CacheHelper.TouchKey($"{objectType}|all");
        }
    }
}
