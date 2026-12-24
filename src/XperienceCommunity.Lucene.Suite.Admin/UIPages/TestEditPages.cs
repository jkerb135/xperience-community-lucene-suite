using System.Globalization;

using CMS.DataEngine;
using CMS.Membership;
using CMS.Websites;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: UIPage(
    parentType: typeof(TestListingPage),
    slug: "create",
    uiPageType: typeof(TestCreatePage),
    name: "{$lucenesuite.admin.tests.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(TestSectionPage),
    slug: "settings",
    uiPageType: typeof(TestSettingsPage),
    name: "{$lucenesuite.admin.tests.settings.name$}",
    templateName: TemplateNames.EDIT,
    order: 2,
    Icon = Icons.Cogwheel)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a Draft test on the section's index.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
/// <param name="variants">Kentico provider of test variant rows.</param>
/// <param name="rules">Kentico provider of rule rows, for the rule pickers and checks.</param>
/// <param name="permissionEvaluator">Checks Manage A/B tests for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths the page links and navigates to.</param>
/// <param name="options">Suite options: the variant cookie's level.</param>
/// <param name="serviceProvider">Resolves the Suite's internal test writes, settings, field catalog and ranking methods.</param>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_TESTS)]
public sealed class TestCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<SuiteSearchOptions> options,
    IServiceProvider serviceProvider)
    : TestEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, tests, variants, rules, permissionEvaluator, pageLinkGenerator, options, serviceProvider)
{
    /// <inheritdoc />
    protected override int? EditedTestId => null;
}

/// <summary>Edits one test of the section's index and starts or stops it; read-only without Manage A/B tests.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
/// <param name="variants">Kentico provider of test variant rows.</param>
/// <param name="rules">Kentico provider of rule rows, for the rule pickers and checks.</param>
/// <param name="permissionEvaluator">Checks Manage A/B tests for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths the page links and navigates to.</param>
/// <param name="options">Suite options: the variant cookie's level.</param>
/// <param name="serviceProvider">Resolves the Suite's internal test writes, settings, field catalog and ranking methods.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class TestSettingsPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<SuiteSearchOptions> options,
    IServiceProvider serviceProvider)
    : TestEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, tests, variants, rules, permissionEvaluator, pageLinkGenerator, options, serviceProvider)
{
    /// <summary>Identifier of the edited test, bound from the test's section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(TestSectionPage))]
    public int TestId { get; set; }

    /// <inheritdoc />
    protected override int? EditedTestId => TestId;
}

/// <summary>
/// Shared create/edit logic: permission gates, index ownership, the save through the Suite's test writes with its concurrency check, Start and
/// Stop, and the variant editor's commands. Every command takes the index and test from the page's parameters, never from its arguments.
/// </summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
/// <param name="variants">Kentico provider of test variant rows.</param>
/// <param name="rules">Kentico provider of rule rows, for the rule pickers and checks.</param>
/// <param name="permissionEvaluator">Checks Manage A/B tests for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths the page links and navigates to.</param>
/// <param name="options">Suite options: the variant cookie's level.</param>
/// <param name="serviceProvider">Resolves the Suite's internal test writes, settings, field catalog and ranking methods.</param>
public abstract class TestEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<SuiteSearchOptions> options,
    IServiceProvider serviceProvider)
    : ModelEditPage<TestEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Most rules a picker lists for its search text.</summary>
    internal const int MaxRuleMatches = 20;

    private TestEditModel? model;
    private (TestInfo Test, IReadOnlyList<TestVariantInfo> Variants)? stored;
    private bool storedLoaded;

    /// <summary>Shown when the test changed after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.concurrency");

    /// <summary>Shown when the test was deleted or moved out of the index before saving.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.notinindex");

    /// <summary>Page message of a save refused by validation; the details are under the fields.</summary>
    internal static string InvalidMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.invalid");

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited test, or null on the create page.</summary>
    protected abstract int? EditedTestId { get; }

    /// <inheritdoc />
    protected override TestEditModel Model =>
        model ??= Stored() is { } current ? TestEditMapping.FromStored(current.Test, current.Variants) : TestEditMapping.New();

    /// <summary>The index must exist and, when editing, the test must belong to it; Kentico runs this before every command too.</summary>
    /// <returns>Invalid (index-missing page) otherwise.</returns>
    public override Task<PageValidationResult> ValidatePage() => Task.FromResult(EditedTestId is { } id
        ? TestSectionPage.Validate(indexManager, tests, IndexIdentifier, id)
        : SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <summary>Makes the form read-only, without a Save button, for users who may not manage tests.</summary>
    /// <returns>A task completing when the page is configured.</returns>
    public override async Task ConfigurePage()
    {
        if (!await CanManage())
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        await base.ConfigurePage();
    }

    /// <summary>
    /// Gives the status bar the test's status, dates, messages and Start text, and the variant editor the index's ranking methods, settings,
    /// rules and fields with the stored test's problems. Kentico also builds the items this way for submits and commands.
    /// </summary>
    /// <returns>The form items.</returns>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        var current = Stored();
        var problems = current is { } loaded ? StoredProblems(loaded.Test, loaded.Variants) : [];
        bool canManage = await CanManage();
        var missing = current is { } stored ? await TestChangePermissions.Missing(stored.Variants.Select(variant => variant.Changes), permissionEvaluator) : [];
        foreach (var status in items.OfType<TestStatusFormComponent>())
        {
            status.Bar = current is { } test ? Bar(test.Test, test.Variants, problems.Count > 0, canManage, missing) : new TestStatusClientProperties();
        }

        foreach (var editor in items.OfType<TestVariantsFormComponent>())
        {
            editor.Editor = Editor(current);
            editor.Errors = problems;
        }

        return items;
    }

    /// <summary>Saving needs Manage A/B tests; the base command would require the system Update permission, which Site search does not declare.</summary>
    /// <param name="args">Submitted form values.</param>
    /// <returns>The submission result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage A/B tests, like saving.</summary>
    /// <param name="args">Changed form values.</param>
    /// <returns>The change result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>
    /// Checks the form's current name and variants as a save would, with the index's rules and the registered ranking methods; changes nothing.
    /// A page command, unlike a form component command, doesn't put Save in progress.
    /// </summary>
    /// <param name="arguments">The form's current name and variants.</param>
    /// <returns>Every problem by path, worded for the test editor; empty when the test may be saved.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public Task<ICommandResponse<RuleJsonValidationResult>> ValidateTest(TestDraftArguments arguments)
    {
        var (parsed, errors) = TestEditMapping.Parse(arguments.Variants);
        var found = parsed is null ? errors : TestValidator.Validate(arguments.Name, parsed, Context());
        return Task.FromResult(ResponseFrom(new RuleJsonValidationResult(TestEditMapping.Localized(found))));
    }

    /// <summary>The index's rules that are live now, or not, whose name contains the search text, for a variant's rule pickers.</summary>
    /// <param name="arguments">The search text and which rules to list.</param>
    /// <returns>Up to <see cref="MaxRuleMatches"/> rules by name.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public Task<ICommandResponse<TestRuleSearchResult>> SearchRules(TestRuleSearchArguments arguments)
    {
        var query = rules.Get()
            .WhereEquals(nameof(RuleInfo.IndexName), IndexName())
            .Columns(RuleColumns)
            .OrderBy(nameof(RuleInfo.DisplayName));
        string search = RuleListing.NormalizeQuery(arguments.Search);
        if (search.Length > 0)
        {
            query = query.WhereContains(nameof(RuleInfo.DisplayName), search);
        }

        var now = DateTime.UtcNow;
        var found = query.ToList().Where(rule => rule.Publication().IsLiveAt(now) == arguments.Enabled).Take(MaxRuleMatches);
        return Task.FromResult(ResponseFrom(new TestRuleSearchResult { Rules = [.. found.Select(RuleOption)] }));
    }

    /// <summary>
    /// Starts the Draft test as it was last saved, after checking the permissions its variants' changes need and checking it again with the index's
    /// current rules and ranking methods.
    /// </summary>
    /// <param name="arguments">The version the page loaded.</param>
    /// <returns>
    /// A reload with "Test started."; a reload when the saved test fails its checks (the page then shows them); otherwise the status bar's
    /// alert: the permissions the changes need, another test runs (named, with its path), or someone else changed the test.
    /// </returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public async Task<ICommandResponse> StartTest(TestVersionArguments arguments)
    {
        // Starting serves the changes to the variant's visitors, so it needs what editing them directly would. Start's version check makes
        // sure the checked variants are the ones started.
        if (Stored() is { } current
            && await TestChangePermissions.Missing(current.Variants.Select(variant => variant.Changes), permissionEvaluator) is { Count: > 0 } missing)
        {
            return ResponseFrom(new TestCommandResult
            {
                Alert = LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.start.forbidden", TestChangePermissions.Names(missing)),
            });
        }

        return StartResponse(Admin.Start(EditedTestId ?? 0, arguments.Version));
    }

    /// <summary>Stops the running test without applying a variant.</summary>
    /// <param name="arguments">The version the page loaded.</param>
    /// <returns>A reload with "Test stopped."; the status bar's alert with Reload when someone else ended or changed the test first.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public Task<ICommandResponse> StopTest(TestVersionArguments arguments) =>
        Task.FromResult(StopResponse(Admin.Stop(EditedTestId ?? 0, arguments.Version)));

    /// <summary>Deletes the test, which is not running, with its variants and results.</summary>
    /// <param name="arguments">The version the page loaded.</param>
    /// <returns>
    /// The tests listing with "Test deleted."; the status bar's alert with Reload when someone else changed, started or deleted the test first.
    /// </returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public Task<ICommandResponse> DeleteTest(TestVersionArguments arguments) =>
        Task.FromResult(DeleteResponse(Admin.Delete(EditedTestId ?? 0, arguments.Version ?? string.Empty)));

    /// <summary>The answer to Delete: the tests listing on success, else the status bar's alert with Reload.</summary>
    /// <param name="result">Delete's result.</param>
    /// <returns>The response.</returns>
    internal ICommandResponse DeleteResponse(TestAdminResult result) => result.Outcome == TestAdminOutcome.Done
        ? NavigateTo(pageLinkGenerator.GetPath<TestListingPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } }))
            .AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.deleted"))
        : ResponseFrom(new TestCommandResult { Alert = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.changed"), Reload = true });

    /// <summary>The answer to Start: a reload on success or a refusal by the saved test's checks, else the status bar's alert.</summary>
    /// <param name="result">Start's result.</param>
    /// <returns>The response.</returns>
    internal ICommandResponse StartResponse(TestAdminResult result) => result.Outcome switch
    {
        TestAdminOutcome.Done => Reload().AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.started")),

        // The reloaded page checks the saved test again and shows each problem under its field, with the status bar's alert.
        TestAdminOutcome.Invalid => Reload(),
        TestAdminOutcome.AnotherRunning when result.RunningTest is { } other => ResponseFrom(new TestCommandResult
        {
            Alert = LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.start.anotherrunning", other.DisplayName),
            OtherName = other.DisplayName,
            OtherPath = SectionPath(other.TestID),
        }),
        TestAdminOutcome.NotFound => ResponseFrom(new TestCommandResult()).AddErrorMessage(MissingMessage),
        _ => ResponseFrom(new TestCommandResult { Alert = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.changed"), Reload = true }),
    };

    /// <summary>The answer to Stop: a reload on success, else the status bar's alert with Reload.</summary>
    /// <param name="result">Stop's result.</param>
    /// <returns>The response.</returns>
    internal ICommandResponse StopResponse(TestAdminResult result) => result.Outcome switch
    {
        TestAdminOutcome.Done => Reload().AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.stopped")),
        TestAdminOutcome.NotFound => ResponseFrom(new TestCommandResult()).AddErrorMessage(MissingMessage),
        _ => ResponseFrom(new TestCommandResult { Alert = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.stop.ended"), Reload = true }),
    };

    /// <summary>Saves the test through the Suite's test writes after the ownership check, then opens its Settings page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items, returned to the client on failure.</param>
    /// <returns>A navigation to the Settings page, or a validation failure with each problem under its field.</returns>
    protected override async Task<ICommandResponse> ProcessFormData(TestEditModel model, ICollection<IFormItem> formItems)
    {
        var (parsed, parseErrors) = TestEditMapping.Parse(model.Variants);
        if (parsed is null)
        {
            return await Failure(formItems, ShowUnderFields(formItems, parseErrors));
        }

        // A saved variant can be started, so its changes need what editing them directly would.
        if (await TestChangePermissions.Missing(parsed.Select(variant => variant.Changes), permissionEvaluator) is { Count: > 0 } missing)
        {
            return await Failure(formItems, LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.edit.forbidden", TestChangePermissions.Names(missing)));
        }

        var result = Admin.Save(new TestEdit(EditedTestId, IndexName(), model.Name, model.Description, parsed), model.LoadedVersion);
        switch (result.Outcome)
        {
            case TestAdminOutcome.Done:
                // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
                return NavigateTo(SettingsPath(result.Test!.TestID), refetchAllTemplates: EditedTestId is not null).AddSuccessMessage(EditedTestId is null
                    ? LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.created")
                    : LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit.saved"));
            case TestAdminOutcome.Invalid:
                return await Failure(formItems, ShowUnderFields(formItems, result.Errors));
            case TestAdminOutcome.NotFound:
                return await Failure(formItems, MissingMessage);
            default:
                // Stale, or a started test whose variants changed meanwhile: someone else changed the test after this form loaded it.
                foreach (var status in formItems.OfType<TestStatusFormComponent>())
                {
                    status.Conflict = true;
                }

                return await Failure(formItems, ConcurrencyMessage);
        }
    }

    /// <summary>Puts each problem under the field that shows it: the name on its field, variant problems in the variant editor; others in the page message.</summary>
    /// <param name="formItems">Form items to mark.</param>
    /// <param name="errors">Problems by path.</param>
    /// <returns>The page message: <see cref="InvalidMessage"/>, plus any problem no field shows.</returns>
    internal static string ShowUnderFields(ICollection<IFormItem> formItems, IReadOnlyList<RuleError> errors)
    {
        var unplaced = new List<string>();
        var components = formItems.OfType<IFormComponent>().ToList();
        if (errors.Where(error => error.Path == "name").ToList() is { Count: > 0 } name
            && components.FirstOrDefault(component => component.Name == nameof(TestEditModel.Name)) is { } nameField)
        {
            nameField.AddValidationRule(new ServerFailedValidationRule(string.Join(" ", name.Select(TestEditMapping.Message))));
        }
        else
        {
            unplaced.AddRange(errors.Where(error => error.Path == "name").Select(TestEditMapping.Message));
        }

        var variantErrors = errors.Where(error => error.Path == "variants" || error.Path.StartsWith("variants[", StringComparison.Ordinal)).ToList();
        if (variantErrors.Count > 0 && formItems.OfType<TestVariantsFormComponent>().FirstOrDefault() is { } editor)
        {
            editor.Errors = variantErrors;
            editor.AddValidationRule(new ServerFailedValidationRule(variantErrors.Count == 1
                ? LuceneSuiteAdminResources.Get("lucenesuite.admin.common.fixproblems.one")
                : LuceneSuiteAdminResources.Format("lucenesuite.admin.common.fixproblems.other", variantErrors.Count)));
        }
        else
        {
            unplaced.AddRange(variantErrors.Select(TestEditMapping.Message));
        }

        unplaced.AddRange(errors.Where(error => error.Path != "name" && !variantErrors.Contains(error)).Select(TestEditMapping.Message));
        return string.Join(" ", [InvalidMessage, .. unplaced]);
    }

    /// <summary>The status bar of a stored test.</summary>
    /// <param name="test">The test.</param>
    /// <param name="testVariants">Its variants.</param>
    /// <param name="invalid">Whether its stored variants fail the checks.</param>
    /// <param name="canManage">Whether the user may manage tests.</param>
    /// <param name="missing">The permissions its variants' changes need that the user lacks.</param>
    /// <returns>The bar's properties.</returns>
    internal TestStatusClientProperties Bar(TestInfo test, IReadOnlyList<TestVariantInfo> testVariants, bool invalid, bool canManage, IReadOnlyList<string> missing)
    {
        var ordered = TestListingPage.Ordered(testVariants).ToList();
        string? appliedName = ordered.FirstOrDefault(variant => variant.VariantKey == test.AppliedVariantKey)?.DisplayName;
        return new TestStatusClientProperties
        {
            TestStatus = test.Status,
            StatusLabel = TestListingPage.StatusText(test.Status, test.AppliedVariantKey),
            Dates = test.Status switch
            {
                TestInfo.StatusRunning => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.bar.running", TestListingPage.Utc(test.StartedUtc)),
                TestInfo.StatusStopped => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.bar.stopped", TestListingPage.Utc(test.StoppedUtc)),
                TestInfo.StatusApplied => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.bar.applied", TestListingPage.KeyText(test.AppliedVariantKey ?? string.Empty), TestListingPage.Utc(test.StoppedUtc)),
                _ => null,
            },
            Ended = test.Status switch
            {
                TestInfo.StatusStopped => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.bar.stoppedline"),
                TestInfo.StatusApplied => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.bar.appliedline", TestListingPage.KeyText(test.AppliedVariantKey ?? string.Empty), appliedName ?? string.Empty),
                _ => null,
            },
            Alert = invalid switch
            {
                true when test.Status == TestInfo.StatusRunning => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.bar.invalidrunning"),
                true when test.Status == TestInfo.StatusDraft => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.bar.cantstart"),
                _ => null,
            },
            TestName = test.DisplayName,
            StartText = LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.start.text", StartSplit(ordered), CookieLevelName(options.Value.Tests.CookieLevel)),
            Version = test.Version,
            ResultsPath = pageLinkGenerator.GetPath<TestResultsPage>(new PageParameterValues
            {
                { typeof(SearchTuningSectionPage), IndexIdentifier },
                { typeof(TestSectionPage), test.TestID },
            }),
            CanManage = canManage,
            LacksIndexSettings = missing.Contains(SiteSearchPermissions.MANAGE_INDEX_SETTINGS),
            LacksRules = missing.Contains(SiteSearchPermissions.MANAGE_RULES),
            DeleteTitle = TestListingPage.DeleteTitle(test.DisplayName),
            DeleteText = TestListingPage.DeleteDetail(test.Status),
        };
    }

    /// <summary>The split as the Start dialog states it: "Control 50%, B "Lighter synonyms" 50%".</summary>
    /// <param name="ordered">The variants, control first.</param>
    /// <returns>The text.</returns>
    internal static string StartSplit(IEnumerable<TestVariantInfo> ordered) => string.Join(", ", ordered.Select(variant => variant.VariantKey == TestValidator.Control
        ? LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.split.part", TestListingPage.KeyText(variant.VariantKey), variant.TrafficPercent)
        : LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.start.part", TestListingPage.KeyText(variant.VariantKey), variant.DisplayName, variant.TrafficPercent)));

    /// <summary>A Kentico cookie level by the name editors know it by.</summary>
    /// <param name="level">The level.</param>
    /// <returns>Its name; the number for a level without one.</returns>
    internal static string CookieLevelName(int level) => level switch
    {
        CookieLevelConstants.ALL => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.cookielevel.all"),
        CookieLevelConstants.VISITOR => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.cookielevel.visitor"),
        CookieLevelConstants.EDITOR => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.cookielevel.editor"),
        CookieLevelConstants.ESSENTIAL => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.cookielevel.essential"),
        CookieLevelConstants.SYSTEM => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.cookielevel.system"),
        _ => level.ToString(CultureInfo.CurrentCulture),
    };

    /// <summary>The index settings a variant can change, labeled as on the Index settings page, with their ranges and the index's values now.</summary>
    /// <param name="settings">The index's settings in force now.</param>
    /// <returns>The settings, in the Index settings page's order.</returns>
    internal static IReadOnlyList<TestSettingOption> SettingOptions(EffectiveIndexSettings settings)
    {
        static string Label(string key) => LuceneSuiteAdminResources.Get(key);
        return
        [
            new(IndexSettingsSerializer.FieldWeightsPath, Label("lucenesuite.admin.settings.field.fieldweights"), "weights", null, null, false, WeightsText(settings.FieldWeights)),
            new(IndexSettingsEditMapping.TypoEnabledPath, Label("lucenesuite.admin.settings.field.typoenabled"), "switch", null, null, false, OnOff(settings.Typos.Enabled)),
            new(IndexSettingsSerializer.TypoMinWordLengthPath, Label("lucenesuite.admin.settings.field.typominwordlength"), "number",
                IndexSettingsLimits.MinTypoMinWordLength, IndexSettingsLimits.MaxTypoMinWordLength, false, Number(settings.Typos.MinWordLength)),
            new(IndexSettingsSerializer.TypoTwoEditMinLengthPath, Label("lucenesuite.admin.settings.field.typotwoeditminlength"), "number",
                IndexSettingsLimits.MinTypoMinWordLength, IndexSettingsLimits.MaxTypoTwoEditMinLength, false, Number(settings.Typos.TwoEditMinLength)),
            new(IndexSettingsSerializer.TypoWeightPath, Label("lucenesuite.admin.settings.field.typoweight"), "number", 0, IndexSettingsLimits.MaxTypoWeight, true, Number(settings.Typos.Weight)),
            new(IndexSettingsSerializer.SynonymWeightPath, Label("lucenesuite.admin.settings.field.synonymweight"), "number", 0, IndexSettingsLimits.MaxSynonymWeight, true, Number(settings.SynonymWeight)),
            new(IndexSettingsSerializer.SynonymMaxExpansionsPath, Label("lucenesuite.admin.settings.field.synonymmaxexpansions"), "number",
                IndexSettingsLimits.MinSynonymMaxExpansions, IndexSettingsLimits.MaxSynonymMaxExpansions, false, Number(settings.SynonymMaxExpansions)),
            new(IndexSettingsSerializer.RuleMaxBoostFactorPath, Label("lucenesuite.admin.settings.field.rulemaxboostfactor"), "number",
                IndexSettingsLimits.MinRuleMaxBoostFactor, IndexSettingsLimits.MaxRuleMaxBoostFactor, true, Number(settings.RuleMaxBoostFactor)),
            new(IndexSettingsSerializer.SuggestionMaxResultsPath, Label("lucenesuite.admin.settings.field.suggestionmaxresults"), "number",
                IndexSettingsLimits.MinSuggestionMaxResults, IndexSettingsLimits.MaxSuggestionMaxResults, false, Number(settings.SuggestionMaxResults)),
            new(IndexSettingsSerializer.SuggestionMinInputLengthPath, Label("lucenesuite.admin.settings.field.suggestionmininputlength"), "number",
                IndexSettingsLimits.MinSuggestionMinInputLength, IndexSettingsLimits.MaxSuggestionMinInputLength, false, Number(settings.SuggestionMinInputLength)),
            new(IndexSettingsSerializer.SuggestionDidYouMeanBelowPath, Label("lucenesuite.admin.settings.field.suggestiondidyoumeanbelow"), "number",
                IndexSettingsLimits.MinSuggestionDidYouMeanBelow, IndexSettingsLimits.MaxSuggestionDidYouMeanBelow, false, Number(settings.SuggestionDidYouMeanBelow)),
            new(IndexSettingsSerializer.FacetValuesPerDimensionPath, Label("lucenesuite.admin.settings.field.facetvaluesperdimension"), "number",
                IndexSettingsLimits.MinFacetValuesPerDimension, IndexSettingsLimits.MaxFacetValuesPerDimension, false, Number(settings.FacetValuesPerDimension)),
        ];
    }

    /// <summary>A setting's number as the variant editor and the Apply dialog show it: up to three decimals, in the editor's culture.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The text.</returns>
    internal static string Number(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);

    /// <summary>Field weights as one line: "title 2, body 1".</summary>
    /// <param name="weights">The weights, in order.</param>
    /// <returns>The text.</returns>
    internal static string WeightsText(IEnumerable<KeyValuePair<string, float>> weights) => string.Join(", ", weights.Select(weight => $"{weight.Key} {Number(weight.Value)}"));

    /// <summary>Typo tolerance's state as the Index settings page words it.</summary>
    /// <param name="enabled">Whether it is on.</param>
    /// <returns>"On" or "Off".</returns>
    internal static string OnOff(bool enabled) =>
        LuceneSuiteAdminResources.Get(enabled ? "lucenesuite.admin.settings.field.typoenabled.on" : "lucenesuite.admin.settings.field.typoenabled.off");

    /// <summary>A stored Draft's or running test's problems with the index's current rules and ranking methods; an ended test is not checked.</summary>
    /// <param name="test">The test.</param>
    /// <param name="testVariants">Its variants.</param>
    /// <returns>The problems by path; empty when there are none.</returns>
    private IReadOnlyList<RuleError> StoredProblems(TestInfo test, IReadOnlyList<TestVariantInfo> testVariants) =>
        test.Status is TestInfo.StatusDraft or TestInfo.StatusRunning
            ? TestValidator.Validate(test.DisplayName, [.. TestListingPage.Ordered(testVariants).Select(variant => new TestVariantDefinition(variant.VariantKey, variant.DisplayName, variant.TrafficPercent, variant.Changes))], Context())
            : [];

    /// <summary>What the variant editor offers: ranking methods, settings with the index's values, the stored variants' rules, fields and the lock.</summary>
    /// <param name="current">The stored test, or null on the create page.</param>
    /// <returns>The editor's properties.</returns>
    private TestVariantsClientProperties Editor((TestInfo Test, IReadOnlyList<TestVariantInfo> Variants)? current)
    {
        string indexName = IndexName();
        var named = current is { } test
            ? test.Variants.SelectMany(variant => TestVariantChanges.Parse(variant.Changes, string.Empty).Changes is { } changes ? changes.RulesOff.Concat(changes.RulesOn) : []).Distinct().ToList()
            : [];
        var index = indexManager.GetIndex(IndexIdentifier);
        return new TestVariantsClientProperties
        {
            Methods = RankingMethodOption.Of(serviceProvider.GetRequiredService<RankingMethodRegistry>()),
            Settings = SettingOptions(serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(indexName)),
            Rules = named.Count == 0
                ? []
                : [.. rules.Get()
                    .WhereEquals(nameof(RuleInfo.IndexName), indexName)
                    .WhereIn(nameof(RuleInfo.RuleGuid), named)
                    .Columns(RuleColumns)
                    .ToList()
                    .Select(RuleOption)],
            HasRules = rules.Get().WhereEquals(nameof(RuleInfo.IndexName), indexName).Column(nameof(RuleInfo.RuleID)).TopN(1).Any(),
            AvailableFields = index is null ? [] : serviceProvider.GetRequiredService<IndexFieldCatalog>().Read(index).Fields,
            Locked = current?.Test.Status switch
            {
                TestInfo.StatusRunning => "running",
                TestInfo.StatusStopped or TestInfo.StatusApplied => "ended",
                _ => null,
            },
            TestId = current?.Test.TestID,
            TesterPath = pageLinkGenerator.GetPath<QueryTesterPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } }),
        };
    }

    /// <summary>The rule columns the pickers read.</summary>
    private static readonly string[] RuleColumns =
        [nameof(RuleInfo.RuleID), nameof(RuleInfo.RuleGuid), nameof(RuleInfo.DisplayName), nameof(RuleInfo.PublishedFromUtc), nameof(RuleInfo.PublishedUntilUtc)];

    /// <summary>A rule as the pickers show it.</summary>
    /// <param name="rule">The rule row.</param>
    /// <returns>The option, with the path of its edit page.</returns>
    private TestRuleOption RuleOption(RuleInfo rule) =>
        new(rule.RuleGuid, rule.DisplayName, rule.Publication().IsLiveAt(DateTime.UtcNow), QueryTesterPage.RuleEditUrl(pageLinkGenerator, IndexIdentifier, rule.RuleID));

    /// <summary>The index's rules and the registered ranking methods, which a Draft's variants are checked with.</summary>
    /// <returns>The context.</returns>
    private TestChangeContext Context()
    {
        var registry = serviceProvider.GetRequiredService<RankingMethodRegistry>();
        var indexRules = rules.Get()
            .WhereEquals(nameof(RuleInfo.IndexName), IndexName())
            .Columns(nameof(RuleInfo.RuleGuid), nameof(RuleInfo.PublishedFromUtc), nameof(RuleInfo.PublishedUntilUtc))
            .ToList()
            .ToDictionary(rule => rule.RuleGuid, rule => rule.Publication().IsLiveAt(DateTime.UtcNow));
        return new TestChangeContext(indexRules, identifier => registry.Find(identifier) is not null);
    }

    /// <summary>A reload of this page (refetched even at the same URL), so the form gets the test's new status and version.</summary>
    /// <returns>The navigation.</returns>
    private INavigateResponse Reload() => NavigateTo(SettingsPath(EditedTestId ?? 0), refetchAllTemplates: true);

    /// <summary>Admin path of a test's Settings page.</summary>
    /// <param name="testId">The test.</param>
    /// <returns>The path.</returns>
    private string SettingsPath(int testId) => pageLinkGenerator.GetPath<TestSettingsPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), IndexIdentifier },
        { typeof(TestSectionPage), testId },
    });

    /// <summary>Admin path of a test's section, which opens its Results page.</summary>
    /// <param name="testId">The test.</param>
    /// <returns>The path.</returns>
    private string SectionPath(int testId) => pageLinkGenerator.GetPath<TestResultsPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), IndexIdentifier },
        { typeof(TestSectionPage), testId },
    });

    /// <summary>The Suite's test writes.</summary>
    private ISuiteTestAdmin Admin => serviceProvider.GetRequiredService<ISuiteTestAdmin>();

    /// <summary>Whether the user may manage tests.</summary>
    /// <returns>True when Manage A/B tests is granted.</returns>
    private async Task<bool> CanManage() => (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_TESTS)).Succeeded;

    /// <summary>The edited test and its variants, read once per request.</summary>
    /// <returns>Null on the create page, or when the test does not exist or belongs to another index.</returns>
    private (TestInfo Test, IReadOnlyList<TestVariantInfo> Variants)? Stored()
    {
        if (!storedLoaded)
        {
            storedLoaded = true;
            if (EditedTestId is { } id && TestOwnership.Find(tests, id, IndexName()) is { } test)
            {
                stored = (test, [.. variants.Get().WhereEquals(nameof(TestVariantInfo.TestID), test.TestID)]);
            }
        }

        return stored;
    }

    /// <summary>The section's index name, or empty when it does not exist.</summary>
    /// <returns>The name.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

    /// <summary>A validation failure that returns the form's current items (with any field errors).</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}

/// <summary>The test form's current name and variants, as the client holds them.</summary>
public sealed class TestDraftArguments
{
    /// <summary>The test's name.</summary>
    public string? Name { get; set; }

    /// <summary>The variants' JSON.</summary>
    public string? Variants { get; set; }
}

/// <summary>A rule picker's search.</summary>
public sealed class TestRuleSearchArguments
{
    /// <summary>Text the rule name contains (case-insensitive); empty lists the first rules by name.</summary>
    public string? Search { get; set; }

    /// <summary>True lists enabled rules (to turn off), false disabled ones (to turn on).</summary>
    public bool Enabled { get; set; }
}

/// <summary>The rules matching a picker's search.</summary>
public sealed class TestRuleSearchResult
{
    /// <summary>The rules, by name.</summary>
    public IReadOnlyList<TestRuleOption> Rules { get; set; } = [];
}

/// <summary>The version the test page loaded, sent with Start and Stop.</summary>
public sealed class TestVersionArguments
{
    /// <summary>The test's version token.</summary>
    public string? Version { get; set; }
}

/// <summary>Why Start or Stop did not happen, for the status bar; a success navigates instead.</summary>
public sealed class TestCommandResult
{
    /// <summary>The alert's text; null when the response carries only a toast.</summary>
    public string? Alert { get; init; }

    /// <summary>The test already running on the index, for the alert's Open button; null otherwise.</summary>
    public string? OtherName { get; init; }

    /// <summary>Admin-root-relative path of the running test's Results page; null otherwise.</summary>
    public string? OtherPath { get; init; }

    /// <summary>Whether the alert offers Reload (someone else changed or ended the test).</summary>
    public bool Reload { get; init; }
}
