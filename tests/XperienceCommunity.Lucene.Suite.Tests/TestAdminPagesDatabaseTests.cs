using System.Reflection;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using IndexById = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.IndexById;
using NoEventLog = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.NoEventLog;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Drives the A/B tests admin pages' listing, save, start, stop, delete, results and apply paths, the rule marks and the query tester's test variants, against the database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TestAdminPagesDatabaseTests
{
    private const string Index = SearchAdminTests.Index;
    private static readonly DateTimeOffset Now = new(2030, 5, 2, 9, 14, 0, TimeSpan.Zero);

    // Bug: a test is saved without its checks, a stale form overwrites a newer save, the editor's errors miss their field, a second test starts,
    // a running test is deleted, or a stop that lost a race reports success.
    [DatabaseFact]
    public async Task Create_Edit_Start_Stop_AndDelete_AnswerEachOutcomeWithTheEditorsWording()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            var invalid = Variants(("control", 60, null), ("b", 30, """{"settings":{"synonymWeight":0.4}}"""));
            var editor = new TestVariantsFormComponent();
            var refused = (ICommandResponse<FormSubmissionResult>)await Save(Create(services, links), Form("Lighter synonyms", invalid), editor);
            Assert.Equal(FormSubmissionStatus.ValidationFailure, refused.Result.Status);
            Assert.Equal(["The traffic must add up to 100% (it adds up to 90%)."], TestEditMapping.Localized(editor.Errors).Select(error => error.Message));
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            var created = Assert.IsType<NavigateResponse>(await Save(Create(services, links), Form("Lighter synonyms", Variants(("control", 50, null), ("b", 50, """{"settings":{"synonymWeight":0.4}}""")))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");
            Assert.Equal((SettingsPath(links, id), false, "Test created."), (created.NavigationUrl, created.RefetchAll, Messages(created)));

            var loaded = LoadedModel(Settings(services, links, id));
            Assert.Equal("Lighter synonyms", loaded.Name);
            Assert.Equal(
                """[{"key":"control","name":"control","trafficPercent":50,"changes":null},{"key":"b","name":"b","trafficPercent":50,"changes":{"settings":{"synonymWeight":0.4}}}]""",
                loaded.Variants);

            var saved = Assert.IsType<NavigateResponse>(await Save(Settings(services, links, id), Form("Renamed", loaded.Variants, loaded.LoadedVersion)));
            Assert.Equal((SettingsPath(links, id), true, "Test saved."), (saved.NavigationUrl, saved.RefetchAll, Messages(saved)));

            // The form loaded before the save above.
            var status = new TestStatusFormComponent();
            var stale = (ICommandResponse<FormSubmissionResult>)await Save(Settings(services, links, id), Form("Again", loaded.Variants, loaded.LoadedVersion), status);
            Assert.Equal((FormSubmissionStatus.ValidationFailure, TestEditPageBase.ConcurrencyMessage, true), (stale.Result.Status, Messages(stale), status.Conflict));

            string version = LoadedModel(Settings(services, links, id)).LoadedVersion!;
            var started = Assert.IsType<NavigateResponse>(await Settings(services, links, id).StartTest(new TestVersionArguments { Version = version }));
            Assert.Equal((SettingsPath(links, id), true, "Test started."), (started.NavigationUrl, started.RefetchAll, Messages(started)));

            // A second test on the index can't start while the first runs, and the answer names it.
            await Save(Create(services, links), Form("Second", Variants(("control", 50, null), ("b", 50, null))));
            int second = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}' AND DisplayName = 'Second'");
            var other = (ICommandResponse<TestCommandResult>)await Settings(services, links, second).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, second)).LoadedVersion });
            Assert.Equal(
                ("\"Renamed\" is already running on this index. Only one test can run on an index at a time; stop it before starting this one.", ResultsPath(links, id)),
                (other.Result.Alert, other.Result.OtherPath));

            // The listing deletes only Drafts: a test started after the list loaded is refused, running or not.
            var refusal = "Renamed was started after the list loaded. Open the test to stop or delete it.";
            Assert.Equal(refusal, Messages(await Listing(services).Delete(id)));
            Assert.Equal(2, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            var runningVersion = LoadedModel(Settings(services, links, id)).LoadedVersion;
            var stopped = Assert.IsType<NavigateResponse>(await Settings(services, links, id).StopTest(new TestVersionArguments { Version = runningVersion }));
            Assert.Equal("Test stopped.", Messages(stopped));
            var late = (ICommandResponse<TestCommandResult>)await Settings(services, links, id).StopTest(new TestVersionArguments { Version = runningVersion });
            Assert.Equal(("Someone else already ended this test. Reload to see it.", true), (late.Result.Alert, late.Result.Reload));
            Assert.Equal(refusal, Messages(await Listing(services).Delete(id)));

            // From its Settings page, with the version the page loaded: a stale delete is refused and deletes nothing.
            var staleDelete = (ICommandResponse<TestCommandResult>)await Settings(services, links, id).DeleteTest(new TestVersionArguments { Version = runningVersion });
            Assert.Equal(("Someone else changed this test. Reload to see it.", true), (staleDelete.Result.Alert, staleDelete.Result.Reload));
            Assert.Equal(2, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            var deleted = Assert.IsType<NavigateResponse>(await Settings(services, links, id).DeleteTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion }));
            Assert.Equal(
                (links.GetPath<TestListingPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), SearchAdminTests.IndexId } }), "Test deleted."),
                (deleted.NavigationUrl, Messages(deleted)));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            // A Draft is still deleted from its row.
            Assert.Equal("Test deleted.", Messages(await Listing(services).Delete(second)));
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the status, split or dates column is blank or shows another row's, a running test shows an end or an ended one none, a started
    // test (with results) can be deleted from its row without the version check, or the delete dialog doesn't name the test.
    [DatabaseFact]
    public async Task Listing_ShowsEachTestsStatusAndSplit_AndOnlyDraftRowsCanBeDeleted()
    {
        await LeaveTestContext();
        var (services, links) = Install();
        Cleanup();
        try
        {
            await Save(Create(services, links), Form("Draft one", Variants(("control", 34, null), ("b", 33, null), ("c", 33, null))));
            await Save(Create(services, links), Form("Live one", Variants(("control", 50, null), ("b", 50, null))));
            int live = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}' AND DisplayName = 'Live one'");
            await Settings(services, links, live).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, live)).LoadedVersion });

            // An ended test, its run set directly: only one test runs on an index at a time.
            await Save(Create(services, links), Form("Ended one", Variants(("control", 50, null), ("b", 50, null))));
            var tests = services.GetRequiredService<IInfoProvider<TestInfo>>();
            var ended = tests.Get().WhereEquals(nameof(TestInfo.IndexName), Index).WhereEquals(nameof(TestInfo.DisplayName), "Ended one").First();
            (ended.Status, ended.StartedUtc, ended.StoppedUtc) = ("Stopped", new DateTime(2030, 4, 1, 23, 30, 0, DateTimeKind.Utc), new DateTime(2030, 4, 20, 8, 0, 0, DateTimeKind.Utc));
            tests.Set(ended);

            var listing = Listing(services);
            listing.PageConfiguration.Caption = "A/B tests";
            await listing.ConfigurePage();
            var data = (await listing.LoadData(new LoadDataCommandArguments { CurrentPage = 1, PageSize = 25 }, CancellationToken.None)).Result;

            // Name, split, dates; the row's identifier cell is left out. Without a sort from the client, the latest change comes first.
            var rows = data.Rows.Select(row => string.Join(" | ", row.Cells.OfType<StringCell>().SkipLast(1).Select(cell => cell.Value))).ToList();
            Assert.Equal(3, data.TotalCount);
            Assert.Equal(
                [
                    "Ended one | Control 50% · B 50% | 2030-04-01 to 2030-04-20",
                    "Live one | Control 50% · B 50% | Since 2030-05-02",
                    "Draft one | Control 34% · B 33% · C 33% | ",
                ],
                rows);

            var deletes = data.Rows.Select(row => row.Cells.OfType<ActionCell>().SelectMany(cell => cell.Actions).SingleOrDefault(action => action.Label == "Delete")).ToList();
            Assert.Equal((null, null), (deletes[0], deletes[1]));
            Assert.Equal((false, "Delete test \"Draft one\"?"), (deletes[2]!.Disabled, deletes[2]!.ConfirmationDialog?.Title));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the Rules listing or the rule form misses a rule the running test changes, or marks one it doesn't.
    [DatabaseFact]
    public async Task RulesTheRunningTestChanges_AreMarkedInTheRulesListing_AndOnlyThose()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
            var changed = new RuleInfo { RuleGuid = Guid.NewGuid(), IndexName = Index, DisplayName = "Changed", Enabled = true, Priority = 1, Conditions = "[]", Actions = "[]" };
            var untouched = new RuleInfo { RuleGuid = Guid.NewGuid(), IndexName = Index, DisplayName = "Untouched", Enabled = true, Priority = 2, Conditions = "[]", Actions = "[]" };
            rules.Set(changed);
            rules.Set(untouched);
            await Save(Create(services, links), Form("Rules off", Variants(("control", 50, null), ("b", 50, $$"""{"rulesOff":["{{changed.RuleGuid}}"]}"""))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");

            var page = new RuleListingPage(new IndexById(), rules, new Permission(true), links, new NoEventLog(), TimeProvider.System, services) { IndexIdentifier = SearchAdminTests.IndexId };
            Assert.All((await page.List(new RuleListArguments())).Result.Rows, row => Assert.Null(row.InTest));

            await Settings(services, links, id).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion });
            var listed = await page.List(new RuleListArguments());
            var marked = listed.Result.Rows.ToDictionary(row => row.Name);
            Assert.Equal(("Rules off", ResultsPath(links, id)), (marked["Changed"].InTest, marked["Changed"].InTestPath));
            Assert.Null(marked["Untouched"].InTest);
            Assert.Equal(
                ["Variant B of \"Rules off\" turns this rule off for its visitors while the test runs."],
                Admin.Rules.RuleStatusFormComponent.InTestLines(services.GetRequiredService<TestProvider>().RulesInRunningTest(Index)[changed.RuleGuid]));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a verdict shows below the minimum sample, a significant direction is lost, the counted share reads another index's or day's searches,
    // or a rule or ranking method that drifted since the start goes unmentioned.
    [DatabaseFact]
    public async Task Results_ReportEachVariantAgainstTheControl_WithHonestVerdictsTheCountedShareAndTheDriftWarnings()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
            var deleted = Rule(rules, "Gone soon", true);
            var nowOff = Rule(rules, "Now off", true);
            var stillOn = Rule(rules, "Still on", true);
            var promo = Rule(rules, "Promo", false);
            Settings(services, 0.8);
            await Save(Create(services, links), Form("Drift", Variants(("control", 50, null), ("b", 50, $$"""{"settings":{"synonymWeight":0.4},"rulesOff":["{{deleted.RuleGuid}}","{{nowOff.RuleGuid}}","{{stillOn.RuleGuid}}"],"rulesOn":["{{promo.RuleGuid}}"]}"""))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");
            await Settings(services, links, id).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion });

            // What changed on the site since the start: a method the variant names is unregistered, a rule deleted, one disabled and one enabled for everyone.
            Execute($$"""UPDATE LuceneSuite_TestVariant SET Changes = '{"settings":{"synonymWeight":0.4},"rankingMethod":"Tests.Missing","rulesOff":["{{deleted.RuleGuid}}","{{nowOff.RuleGuid}}","{{stillOn.RuleGuid}}"],"rulesOn":["{{promo.RuleGuid}}"]}' WHERE TestID = {{id}} AND VariantKey = 'b'""");
            rules.Delete(deleted);
            nowOff.Enabled = false;
            rules.Set(nowOff);
            promo.Enabled = true;
            rules.Set(promo);

            var testGuid = services.GetRequiredService<IInfoProvider<TestInfo>>().Get().WhereEquals(nameof(TestInfo.TestID), id).First().TestGuid;
            var started = DateOnly.FromDateTime(Now.UtcDateTime);
            services.GetRequiredService<IInfoProvider<TestDailyInfo>>().BulkInsert(new[]
            {
                new TestKpi(started.AddDays(1), testGuid, "control", Index, 2000, 20, 200, 220, 440, 5, 5, 1500),
                new TestKpi(started.AddDays(1), testGuid, "b", Index, 2000, 20, 300, 320, 480, 5, 5, 1400),
            }.Select(DailyRollupStore.ToInfo));
            services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().BulkInsert(new[]
            {
                SearchDay(started.AddDays(-1), 999),
                SearchDay(started, 1000),
                SearchDay(started.AddDays(1), 5000),
            });

            var early = (await Results(services, links, id, Now.AddDays(3)).Load()).Result;
            Assert.Equal(
                ("Running", "2030-05-02", 3, 2, "2030-05-03", 4000, 6000),
                (early.Status, early.StartDay, early.Days, early.FullDays, early.CountsUpTo, early.Counted, early.Total));
            Assert.All(early.Variants.Skip(1), variant => Assert.Equal(
                ["notEnoughData", "notEnoughData", "notEnoughData"],
                new[] { variant.ClickThrough!.Verdict, variant.NoResult!.Verdict, variant.Conversion!.Verdict }));

            var report = (await Results(services, links, id, Now.AddDays(10)).Load()).Result;
            var b = report.Variants.Single(variant => variant.Key == "b");
            Assert.Equal(["control", "b"], report.Variants.Select(variant => variant.Key));
            Assert.Null(report.Variants[0].ClickThrough);
            Assert.Equal((0.15, 5.0), (b.ClickThroughRate, Math.Round(b.ClickThrough!.DifferencePoints!.Value, 6)));
            Assert.Equal(["higher", "notSignificant", "tooFewEvents"], new[] { b.ClickThrough.Verdict, b.NoResult!.Verdict, b.Conversion!.Verdict });
            Assert.Equal(
                [
                    "Variant B's ranking method \"Tests.Missing\" is not registered on the site. Its searches use the standard ranking and aren't counted.",
                    "A rule that variant B changes was deleted.",
                    "Rule \"Now off\", which variant B turns off, is now disabled for everyone, so B and the control no longer differ in it.",
                    "Rule \"Promo\", which variant B turns on, is now enabled for everyone, so B and the control no longer differ in it.",
                ],
                report.Warnings);
            Assert.Equal(
                [
                    "Synonym match strength: 0.8 → 0.4",
                    "Ranking method: Standard ranking → Tests.Missing",
                    "Turn off rule \"Now off\"",
                    "Turn off rule \"Still on\"",
                    "Turn on rule \"Promo\" for every visitor",
                    "1 rule it changes no longer exists and is skipped.",
                ],
                b.Changes);
            Assert.Equal((true, true), (b.ChangesSettings, b.ChangesRules));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: Apply skips a permission its changes need, writes something its dialog didn't list, or reports success over someone else's end.
    [DatabaseFact]
    public async Task Apply_MakesExactlyTheListedChanges_AfterCheckingThePermissionEachChangeNeeds()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
            var seasonal = Rule(rules, "Seasonal", true);
            Settings(services, 0.8);
            await Save(Create(services, links), Form("Apply me", Variants(("control", 50, null), ("b", 50, $$"""{"settings":{"synonymWeight":0.4},"rulesOff":["{{seasonal.RuleGuid}}"]}"""))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");
            await Settings(services, links, id).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion });

            var loaded = (await Results(services, links, id, Now.AddDays(1)).Load()).Result;
            Assert.Equal(["Synonym match strength: 0.8 → 0.4", "Turn off rule \"Seasonal\""], loaded.Variants.Single(variant => variant.Key == "b").Changes);

            var forbidden = await Results(services, links, id, Now.AddDays(1), SiteSearchPermissions.MANAGE_RULES).Apply(new TestApplyArguments { VariantKey = "b", Version = loaded.Version });
            Assert.Equal("You don't have the permissions this variant's changes need. Nothing was applied.", Messages(forbidden));

            var stale = (ICommandResponse<TestCommandResult>)await Results(services, links, id, Now.AddDays(1)).Apply(new TestApplyArguments { VariantKey = "b", Version = "stale" });
            Assert.Equal(("Someone else already ended this test. Reload to see it.", true), (stale.Result.Alert, stale.Result.Reload));
            Assert.Equal((1, "Running"), (Scalar($"SELECT CAST(Enabled AS int) FROM LuceneSuite_Rule WHERE RuleID = {seasonal.RuleID}"), Status(id)));

            var applied = Assert.IsType<NavigateResponse>(await Results(services, links, id, Now.AddDays(1)).Apply(new TestApplyArguments { VariantKey = "b", Version = loaded.Version }));
            Assert.Equal(
                (ResultsPath(links, id), true, "Variant B applied. The index now searches with its changes, and the test has ended."),
                (applied.NavigationUrl, applied.RefetchAll, Messages(applied)));
            Assert.Equal((0, "Applied"), (Scalar($"SELECT CAST(Enabled AS int) FROM LuceneSuite_Rule WHERE RuleID = {seasonal.RuleID}"), Status(id)));
            Assert.Equal(40, Scalar($"SELECT CAST(ROUND(SynonymWeight * 100, 0) AS int) FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}'"));

            var ended = (await Results(services, links, id, Now.AddDays(2)).Load()).Result;
            Assert.Equal(("Applied", "b"), (ended.Status, ended.AppliedKey));
            Assert.All(ended.Variants, variant => Assert.Empty(variant.Changes));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a status bar value never reaches the client, so the Delete test dialog has no headline or text, or Start doesn't name the missing
    // permission; or the dialog doesn't say what goes with a Draft, stopped or applied test.
    [DatabaseFact]
    public async Task StatusBar_SendsEveryValueToTheClient_WithTheDeleteDialogForEachDeletableStatus()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            await Save(Create(services, links), Form("Bar", Variants(("control", 50, null), ("b", 50, null))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");
            const string detail = "Its results are deleted with it. Rules and index settings stay as they are now.";
            foreach (var (status, text) in new[] { ("Draft", detail), ("Stopped", detail), ("Applied", detail + " The changes it applied stay on the index.") })
            {
                // The status is changed in memory only: the bar reads the row it is given.
                var test = Tests(services).Get().WhereEquals(nameof(TestInfo.TestID), id).First();
                test.Status = status;
                var bar = Settings(services, links, id).Bar(test, [], invalid: false, canManage: true, [SiteSearchPermissions.MANAGE_INDEX_SETTINGS, SiteSearchPermissions.MANAGE_RULES]);

                var client = Assert.IsType<TestStatusClientProperties>(await new TestStatusFormComponent { Bar = bar }.GetClientProperties());

                Assert.Equal(("Delete test \"Bar\"?", text), (client.DeleteTitle, client.DeleteText));
                foreach (var property in typeof(TestStatusClientProperties).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(property => property.Name != nameof(TestStatusClientProperties.Conflict)))
                {
                    Assert.Equal((property.Name, property.GetValue(bar)), (property.Name, property.GetValue(client)));
                }
            }
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a role with only Manage A/B tests saves or starts a variant that changes index settings or rules it may not edit directly, serving
    // those changes to most visitors without Apply's permission check; or a test without such changes, or a user holding them, is refused.
    [DatabaseFact]
    public async Task SaveAndStart_NeedThePermissionsTheVariantsChangesNeed()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            var seasonal = Rule(services.GetRequiredService<IInfoProvider<RuleInfo>>(), "Seasonal", true);
            string[] testsOnly = [SiteSearchPermissions.MANAGE_INDEX_SETTINGS, SiteSearchPermissions.MANAGE_RULES];
            string settings = """{"settings":{"synonymWeight":0.4}}""";
            string rulesOff = $$"""{"rulesOff":["{{seasonal.RuleGuid}}"]}""";

            Assert.Equal(
                "The test wasn't saved. Its variants' changes need Site search → Manage index settings, which you don't have.",
                Messages(await Save(Create(services, links, testsOnly), Form("Settings", Variants(("control", 50, null), ("b", 50, settings))))));
            Assert.Equal(
                "The test wasn't saved. Its variants' changes need Site search → Manage rules, which you don't have.",
                Messages(await Save(Create(services, links, SiteSearchPermissions.MANAGE_RULES), Form("Rules", Variants(("control", 50, null), ("b", 50, rulesOff))))));
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            // An A/A test changes nothing, so Manage A/B tests is enough to save and start it.
            Assert.IsType<NavigateResponse>(await Save(Create(services, links, testsOnly), Form("A/A", Variants(("control", 50, null), ("b", 50, null)))));
            int aa = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}' AND DisplayName = 'A/A'");
            await Settings(services, links, aa, testsOnly).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, aa)).LoadedVersion });
            Assert.Equal("Running", Status(aa));
            await Settings(services, links, aa).StopTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, aa)).LoadedVersion });

            // Saved by someone holding both permissions: a tests-only user can't start it, the holder can.
            Assert.IsType<NavigateResponse>(await Save(Create(services, links), Form("Tuned", Variants(("control", 50, null), ("b", 50, $$"""{"settings":{"synonymWeight":0.4},"rulesOff":["{{seasonal.RuleGuid}}"]}""")))));
            int tuned = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}' AND DisplayName = 'Tuned'");
            string? version = LoadedModel(Settings(services, links, tuned)).LoadedVersion;
            var refused = (ICommandResponse<TestCommandResult>)await Settings(services, links, tuned, testsOnly).StartTest(new TestVersionArguments { Version = version });
            Assert.Equal("The test wasn't started. Its variants' changes need Site search → Manage index settings, Manage rules, which you don't have.", refused.Result.Alert);
            Assert.Equal("Draft", Status(tuned));

            await Settings(services, links, tuned).StartTest(new TestVersionArguments { Version = version });
            Assert.Equal("Running", Status(tuned));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the query tester searches as no variant or another test's, assigns or counts the editor (a tracked search), offers an ended test,
    // or hides that the variant's ranking method failed.
    [DatabaseFact]
    public async Task QueryTester_SearchesAsADraftsOrTheRunningTestsVariant_Untracked_AndRefusesAnEndedTest()
    {
        var (services, links) = Install();
        Cleanup();
        try
        {
            await Save(Create(services, links), Form("Preview", Variants(("control", 50, null), ("b", 50, """{"settings":{"synonymWeight":0.4}}"""))));
            int id = Scalar($"SELECT TestID FROM LuceneSuite_Test WHERE IndexName = '{Index}'");
            var testGuid = Tests(services).Get().WhereEquals(nameof(TestInfo.TestID), id).First().TestGuid;
            var search = new VariantSearch();
            var tester = new QueryTesterPage(new IndexById(), services, search, null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SearchAdminTests.IndexId };

            var handed = (await tester.HandedTest(new QueryTesterTestArguments { TestId = id })).Result.Test;
            Assert.Equal((id, "Preview"), (handed!.TestId, handed.Name));
            Assert.Equal([new QueryTesterTestVariant("control", "control"), new QueryTesterTestVariant("b", "b")], handed.Variants);

            var draft = (await tester.Search(new QueryTesterArguments { Query = "mug", TestId = id, VariantKey = "b" })).Result;
            Assert.Equal(((string?)null, true), (draft.Error, draft.VariantRankingFailed));

            // Only an untracked search is ever recorded as nothing: capture skips it, and the variant is viewed without the cookie.
            Assert.Equal(((testGuid, "b"), false), (search.Last!.ViewAsVariant, search.Last.TrackAnalytics));
            Assert.Equal("This test variant can no longer be viewed: the test ended or was deleted, or its variants changed. Reload the page.", (await tester.Search(new QueryTesterArguments { Query = "mug", TestId = id, VariantKey = "c" })).Result.Error);

            await Settings(services, links, id).StartTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion });
            Assert.Null((await tester.Search(new QueryTesterArguments { Query = "mug", TestId = id, VariantKey = "control" })).Result.Error);
            Assert.Equal((testGuid, "control"), search.Last!.ViewAsVariant);

            await Settings(services, links, id).StopTest(new TestVersionArguments { Version = LoadedModel(Settings(services, links, id)).LoadedVersion });
            Assert.Null((await tester.HandedTest(new QueryTesterTestArguments { TestId = id })).Result.Test);
            Assert.NotNull((await tester.Search(new QueryTesterArguments { Query = "mug", TestId = id, VariantKey = "b" })).Result.Error);
            Assert.Null((await tester.Search(new QueryTesterArguments { Query = "mug" })).Result.Error);
            Assert.Null(search.Last!.ViewAsVariant);
        }
        finally
        {
            Cleanup();
        }
    }

    private static RuleInfo Rule(IInfoProvider<RuleInfo> rules, string name, bool enabled)
    {
        var rule = new RuleInfo { RuleGuid = Guid.NewGuid(), IndexName = Index, DisplayName = name, Enabled = enabled, Priority = 1, Conditions = "[]", Actions = "[]" };
        rules.Set(rule);
        return rule;
    }

    private static void Settings(ServiceProvider services, double synonymWeight)
    {
        services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>().Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = IndexSettingsInfo.GuidFor(Index), SynonymWeight = synonymWeight });
        CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
    }

    private static SearchDailyInfo SearchDay(DateOnly day, int searches) =>
        DailyRollupStore.ToInfo(new DailyKpi(day, Index, "query", searches, 0, 0, 0, 0, 0, 0, 0, 0, new int[10]));

    private static string Status(int id) => KenticoServices.Value.GetRequiredService<IInfoProvider<TestInfo>>().Get().WhereEquals(nameof(TestInfo.TestID), id).First().Status;

    private static TestResultsPage Results(ServiceProvider services, IPageLinkGenerator links, int id, DateTimeOffset now, params string[] denied) =>
        new(
            new IndexById(),
            Tests(services),
            services.GetRequiredService<IInfoProvider<TestVariantInfo>>(),
            services.GetRequiredService<IInfoProvider<RuleInfo>>(),
            services.GetRequiredService<IInfoProvider<TestDailyInfo>>(),
            services.GetRequiredService<IInfoProvider<SearchDailyInfo>>(),
            new Denying(denied),
            links,
            Options.Create(new SuiteSearchOptions()),
            new ManualClock(now),
            services)
        {
            IndexIdentifier = SearchAdminTests.IndexId,
            TestId = id,
        };

    private static string Variants(params (string Key, int Percent, string? Changes)[] variants) =>
        TestEditMapping.Serialize([.. variants.Select(variant => new TestVariantDefinition(variant.Key, variant.Key, variant.Percent, variant.Changes))]);

    private static TestEditModel Form(string name, string variants, string? version = null) => new() { Name = name, Variants = variants, LoadedVersion = version };

    private static TestCreatePage Create(ServiceProvider services, IPageLinkGenerator links, params string[] denied) =>
        new(null!, null!, new IndexById(), Tests(services), services.GetRequiredService<IInfoProvider<TestVariantInfo>>(), services.GetRequiredService<IInfoProvider<RuleInfo>>(), new Denying(denied), links, Options.Create(new SuiteSearchOptions()), services)
        {
            IndexIdentifier = SearchAdminTests.IndexId,
        };

    private static TestSettingsPage Settings(ServiceProvider services, IPageLinkGenerator links, int id, params string[] denied) =>
        new(null!, null!, new IndexById(), Tests(services), services.GetRequiredService<IInfoProvider<TestVariantInfo>>(), services.GetRequiredService<IInfoProvider<RuleInfo>>(), new Denying(denied), links, Options.Create(new SuiteSearchOptions()), services)
        {
            IndexIdentifier = SearchAdminTests.IndexId,
            TestId = id,
        };

    private static TestListingPage Listing(ServiceProvider services) =>
        new(new IndexById(), Tests(services), services.GetRequiredService<IInfoProvider<TestVariantInfo>>(), new Permission(true), services) { IndexIdentifier = SearchAdminTests.IndexId };

    private static IInfoProvider<TestInfo> Tests(ServiceProvider services) => services.GetRequiredService<IInfoProvider<TestInfo>>();

    // ProcessFormData is what Kentico's Submit calls after binding the client's values into the model and the items.
    private static Task<ICommandResponse> Save(TestEditPageBase page, TestEditModel model, params IFormItem[] items) =>
        (Task<ICommandResponse>)typeof(TestEditPageBase).GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [model, items.ToList()])!;

    // What the (re)loaded page binds into the form.
    private static TestEditModel LoadedModel(TestEditPageBase page) =>
        (TestEditModel)typeof(TestEditPageBase).GetProperty("Model", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.GetValue(page)!;

    private static string Messages(ICommandResponse response) => string.Join(" ", response.Messages.Select(message => message.Message));

    private static string SettingsPath(IPageLinkGenerator links, int id) =>
        links.GetPath<TestSettingsPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), SearchAdminTests.IndexId }, { typeof(TestSectionPage), id } });

    private static string ResultsPath(IPageLinkGenerator links, int id) =>
        links.GetPath<TestResultsPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), SearchAdminTests.IndexId }, { typeof(TestSectionPage), id } });

    /// <summary>The Kentico providers plus the Suite's test writes, test reads and ranking methods the pages resolve, on a fixed clock.</summary>
    private static (ServiceProvider Services, IPageLinkGenerator Links) Install()
    {
        var kentico = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            kentico.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            kentico.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            kentico.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var registry = new RankingMethodRegistry([typeof(TestVariantSearchTests).Assembly, typeof(RankingMethodRegistry).Assembly]);
        var services = new ServiceCollection()
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<TestInfo>>())
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<TestVariantInfo>>())
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<RuleInfo>>())
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<TestDailyInfo>>())
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<SearchDailyInfo>>())
            .AddSingleton(kentico.GetRequiredService<IInfoProvider<IndexSettingsInfo>>())
            .AddSingleton(new TestResultsReader(
                kentico.GetRequiredService<IInfoProvider<TestDailyInfo>>(),
                kentico.GetRequiredService<IInfoProvider<TestInfo>>(),
                kentico.GetRequiredService<IInfoProvider<TestVariantInfo>>()))
            .AddSingleton(registry)
            .AddSingleton(new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]))
            .AddSingleton<ISuiteTestAdmin>(new SuiteTestAdmin(
                kentico.GetRequiredService<IInfoProvider<TestInfo>>(),
                kentico.GetRequiredService<IInfoProvider<TestVariantInfo>>(),
                kentico.GetRequiredService<IInfoProvider<RuleInfo>>(),
                kentico.GetRequiredService<IInfoProvider<IndexSettingsInfo>>(),
                registry,
                new NoEventLog(),
                new ManualClock(Now)))
            .AddSingleton(new TestProvider(
                kentico.GetRequiredService<IInfoProvider<TestInfo>>(),
                kentico.GetRequiredService<IInfoProvider<TestVariantInfo>>(),
                kentico.GetRequiredService<IProgressiveCache>(),
                TimeProvider.System,
                NullLogger<TestProvider>.Instance))
            .AddSingleton(new IndexSettingsProvider(
                kentico.GetRequiredService<IInfoProvider<IndexSettingsInfo>>(),
                kentico.GetRequiredService<IProgressiveCache>(),
                Options.Create(new SuiteSearchOptions()),
                TimeProvider.System,
                NullLogger<IndexSettingsProvider>.Instance))
            .AddSingleton(new IndexFieldCatalog(new FakeLuceneSearch(null), NullLogger<IndexFieldCatalog>.Instance))
            .BuildServiceProvider();
        return (services, kentico.GetRequiredService<IPageLinkGenerator>());
    }

    /// <summary>Deletes the test index's tests, variants and rules with raw SQL and clears their caches.</summary>
    private static void Cleanup()
    {
        Execute(
            $"""
            IF OBJECT_ID('LuceneSuite_Test') IS NOT NULL
            BEGIN
                DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.IndexName = '{Index}';
                DELETE FROM LuceneSuite_Test WHERE IndexName = '{Index}';
            END
            IF OBJECT_ID('LuceneSuite_Rule') IS NOT NULL DELETE FROM LuceneSuite_Rule WHERE IndexName = '{Index}';
            IF OBJECT_ID('LuceneSuite_TestDaily') IS NOT NULL DELETE FROM LuceneSuite_TestDaily WHERE IndexName = '{Index}';
            IF OBJECT_ID('LuceneSuite_SearchDaily') IS NOT NULL DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = '{Index}';
            IF OBJECT_ID('LuceneSuite_IndexSettings') IS NOT NULL DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}';
            """);
        foreach (string objectType in new[] { TestInfo.OBJECT_TYPE, TestVariantInfo.OBJECT_TYPE, RuleInfo.OBJECT_TYPE, IndexSettingsInfo.OBJECT_TYPE })
        {
            CacheHelper.TouchKey($"{objectType}|all");
        }
    }

    /// <summary>Records the last request and answers as if the viewed variant's ranking method had failed.</summary>
    private sealed class VariantSearch : ISuiteSearchService
    {
        public SuiteSearchRequest? Last { get; private set; }

        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default)
        {
            Last = request;
            return Task.FromResult(new SuiteSearchResponse([], 0, [], TimeSpan.Zero) { TestRankingFailed = request.ViewAsVariant is not null });
        }
    }

    /// <summary>Grants every permission but the denied ones.</summary>
    private sealed class Denying(string[] denied) : IUIPermissionEvaluator
    {
        public Task<UIPermissionEvaluationResult> Evaluate(string permission) => Task.FromResult(new UIPermissionEvaluationResult(!denied.Contains(permission)));
    }

    /// <summary>Grants every permission.</summary>
    private sealed class Permission(bool granted) : IUIPermissionEvaluator
    {
        public Task<UIPermissionEvaluationResult> Evaluate(string permission) => Task.FromResult(new UIPermissionEvaluationResult(granted));
    }
}
