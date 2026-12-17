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
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using IndexById = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.IndexById;
using NoEventLog = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.NoEventLog;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Drives the A/B tests admin pages' listing, save, start, stop and delete paths, and the rule marks, against the database.</summary>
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

            var listing = Listing(services);
            var running = await listing.Delete(id);
            Assert.Equal("Renamed is running. Stop it before deleting it.", Messages(running));
            Assert.Equal(2, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));

            var runningVersion = LoadedModel(Settings(services, links, id)).LoadedVersion;
            var stopped = Assert.IsType<NavigateResponse>(await Settings(services, links, id).StopTest(new TestVersionArguments { Version = runningVersion }));
            Assert.Equal("Test stopped.", Messages(stopped));
            var late = (ICommandResponse<TestCommandResult>)await Settings(services, links, id).StopTest(new TestVersionArguments { Version = runningVersion });
            Assert.Equal(("Someone else already ended this test. Reload to see it.", true), (late.Result.Alert, late.Result.Reload));

            Assert.Equal("Test deleted.", Messages(await Listing(services).Delete(id)));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Test WHERE IndexName = '{Index}'"));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the status or split column is blank or shows another row's, a running test can be deleted from its row, or the delete dialog doesn't name the test.
    [DatabaseFact]
    public async Task Listing_ShowsEachTestsStatusAndSplit_AndARunningRowCantBeDeleted()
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

            var listing = Listing(services);
            listing.PageConfiguration.Caption = "A/B tests";
            await listing.ConfigurePage();
            var data = (await listing.LoadData(new LoadDataCommandArguments { CurrentPage = 1, PageSize = 25 }, CancellationToken.None)).Result;

            // Name, split, started, ended; the row's identifier cell is left out.
            var rows = data.Rows.Select(row => string.Join(" | ", row.Cells.OfType<StringCell>().SkipLast(1).Select(cell => cell.Value))).ToList();
            Assert.Equal(2, data.TotalCount);
            Assert.Equal(["Live one | Control 50% · B 50% | 2030-05-02 09:14 | ", "Draft one | Control 34% · B 33% · C 33% |  | "], rows);
            Assert.StartsWith("Draft one | Control 34% · B 33% · C 33%", rows[1], StringComparison.Ordinal);

            var deletes = data.Rows.Select(row => row.Cells.OfType<ActionCell>().SelectMany(cell => cell.Actions).Single(action => action.Label == "Delete")).ToList();
            Assert.Equal((true, "Stop the test before deleting it."), (deletes[0].Disabled, deletes[0].Title));
            Assert.Equal((false, "Delete test \"Draft one\"?"), (deletes[1].Disabled, deletes[1].ConfirmationDialog?.Title));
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

    private static string Variants(params (string Key, int Percent, string? Changes)[] variants) =>
        TestEditMapping.Serialize([.. variants.Select(variant => new TestVariantDefinition(variant.Key, variant.Key, variant.Percent, variant.Changes))]);

    private static TestEditModel Form(string name, string variants, string? version = null) => new() { Name = name, Variants = variants, LoadedVersion = version };

    private static TestCreatePage Create(ServiceProvider services, IPageLinkGenerator links) =>
        new(null!, null!, new IndexById(), Tests(services), services.GetRequiredService<IInfoProvider<TestVariantInfo>>(), services.GetRequiredService<IInfoProvider<RuleInfo>>(), new Permission(true), links, Options.Create(new SuiteSearchOptions()), services)
        {
            IndexIdentifier = SearchAdminTests.IndexId,
        };

    private static TestSettingsPage Settings(ServiceProvider services, IPageLinkGenerator links, int id) =>
        new(null!, null!, new IndexById(), Tests(services), services.GetRequiredService<IInfoProvider<TestVariantInfo>>(), services.GetRequiredService<IInfoProvider<RuleInfo>>(), new Permission(true), links, Options.Create(new SuiteSearchOptions()), services)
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
            """);
        foreach (string objectType in new[] { TestInfo.OBJECT_TYPE, TestVariantInfo.OBJECT_TYPE, RuleInfo.OBJECT_TYPE })
        {
            CacheHelper.TouchKey($"{objectType}|all");
        }
    }

    /// <summary>Grants every permission.</summary>
    private sealed class Permission(bool granted) : IUIPermissionEvaluator
    {
        public Task<UIPermissionEvaluationResult> Evaluate(string permission) => Task.FromResult(new UIPermissionEvaluationResult(granted));
    }
}
