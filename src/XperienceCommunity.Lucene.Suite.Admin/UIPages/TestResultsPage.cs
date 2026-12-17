using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: UIPage(
    parentType: typeof(TestSectionPage),
    slug: "results",
    uiPageType: typeof(TestResultsPage),
    name: "{$lucenesuite.admin.tests.results.name$}",
    templateName: "@xperience-community/lucene-suite/TestResults",
    order: 1,
    Icon = Icons.Graph)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>A test's comparison report: each variant against the control from its daily counts, with Apply and Stop.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
/// <param name="variants">Kentico provider of test variant rows.</param>
/// <param name="rules">Kentico provider of rule rows, for the drift warnings and the Apply dialog.</param>
/// <param name="testDays">Kentico provider of the tests' daily counts, for the last counted day.</param>
/// <param name="searchDays">Kentico provider of the index's daily search totals, for the counted share.</param>
/// <param name="permissionEvaluator">Checks the permissions Apply and Stop need.</param>
/// <param name="pageLinkGenerator">Builds the paths the page links and navigates to.</param>
/// <param name="options">Suite options: the variant cookie's level.</param>
/// <param name="clock">The current time, for a running test's days.</param>
/// <param name="serviceProvider">Resolves the Suite's internal results reader, test writes, settings and ranking methods.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class TestResultsPage(
    ILuceneIndexManager indexManager,
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<RuleInfo> rules,
    IInfoProvider<TestDailyInfo> testDays,
    IInfoProvider<SearchDailyInfo> searchDays,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<SuiteSearchOptions> options,
    TimeProvider clock,
    IServiceProvider serviceProvider) : Page<TestResultsClientProperties>
{
    /// <summary>Identifier of the index, bound from the Search tuning section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>Identifier of the test, bound from the test's section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(TestSectionPage))]
    public int TestId { get; set; }

    /// <summary>Repeats the section's index and test checks (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist or the test is not one of its tests.</returns>
    public override Task<PageValidationResult> ValidatePage() => Task.FromResult(TestSectionPage.Validate(indexManager, tests, IndexIdentifier, TestId));

    /// <inheritdoc />
    public override async Task<TestResultsClientProperties> ConfigureTemplateProperties(TestResultsClientProperties properties)
    {
        properties.IndexName = IndexName();
        properties.CanManageTests = await Can(SiteSearchPermissions.MANAGE_TESTS);
        properties.CanManageIndexSettings = await Can(SiteSearchPermissions.MANAGE_INDEX_SETTINGS);
        properties.CanManageRules = await Can(SiteSearchPermissions.MANAGE_RULES);
        properties.SettingsPath = pageLinkGenerator.GetPath<TestSettingsPage>(Section());
        return properties;
    }

    /// <summary>Reads the report: the test's status and run, each variant's totals and verdicts, the counted share and the warnings.</summary>
    /// <returns>The report; with <see cref="TestResultsReport.Missing"/> set when the test no longer exists on the index. Reads the database.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<TestResultsReport>> Load() => Task.FromResult(ResponseFrom(Report()));

    /// <summary>Applies one variant's changes to the index and ends the test, after checking the permissions its changes need.</summary>
    /// <param name="arguments">The variant and the version the page loaded.</param>
    /// <returns>
    /// A reload with the done message (naming skipped rules); an empty result when the changes could not be applied (the dialog says so); the
    /// someone-else-ended alert with Reload when the test changed or ended since the page loaded; an error message without the permissions.
    /// </returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public async Task<ICommandResponse> Apply(TestApplyArguments arguments)
    {
        string key = arguments.VariantKey ?? string.Empty;
        if (Stored() is not { } stored)
        {
            return ResponseFrom(new TestCommandResult()).AddErrorMessage(TestEditPageBase.MissingMessage);
        }

        // The admin's writes check no permissions: each kind of change the variant makes needs its own, as editing it directly would.
        if (stored.Variants.FirstOrDefault(variant => variant.VariantKey == key) is { } variant
            && TestVariantChanges.Parse(variant.Changes, "changes").Changes is { } changes
            && ((ChangesSettings(changes) && !await Can(SiteSearchPermissions.MANAGE_INDEX_SETTINGS))
                || (ChangesRules(changes) && !await Can(SiteSearchPermissions.MANAGE_RULES))))
        {
            return ResponseFrom(new TestCommandResult()).AddErrorMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.apply.forbidden"));
        }

        var result = serviceProvider.GetRequiredService<ISuiteTestAdmin>().Apply(stored.Test.TestID, key, arguments.Version);
        return result.Outcome switch
        {
            TestAdminOutcome.Done => Reload().AddSuccessMessage(AppliedMessage(TestListingPage.KeyText(key), result.SkippedRules.Count)),
            TestAdminOutcome.NotFound when result.Test is null => ResponseFrom(new TestCommandResult()).AddErrorMessage(TestEditPageBase.MissingMessage),

            // Invalid changes, or a variant gone since the page loaded: nothing was written, and the dialog says so.
            TestAdminOutcome.Invalid or TestAdminOutcome.NotFound => ResponseFrom(new TestCommandResult()),
            _ => ResponseFrom(new TestCommandResult { Alert = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.stop.ended"), Reload = true }),
        };
    }

    /// <summary>Stops the running test without applying a variant.</summary>
    /// <param name="arguments">The version the page loaded.</param>
    /// <returns>A reload with "Test stopped."; the someone-else-ended alert with Reload when the test changed or ended first.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public Task<ICommandResponse> StopTest(TestVersionArguments arguments)
    {
        var result = serviceProvider.GetRequiredService<ISuiteTestAdmin>().Stop(Stored()?.Test.TestID ?? 0, arguments.Version);
        return Task.FromResult<ICommandResponse>(result.Outcome switch
        {
            TestAdminOutcome.Done => Reload().AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.stopped")),
            TestAdminOutcome.NotFound => ResponseFrom(new TestCommandResult()).AddErrorMessage(TestEditPageBase.MissingMessage),
            _ => ResponseFrom(new TestCommandResult { Alert = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.stop.ended"), Reload = true }),
        });
    }

    /// <summary>The done message of Apply.</summary>
    /// <param name="key">The applied variant's key as editors read it.</param>
    /// <param name="skipped">How many rules it listed no longer exist.</param>
    /// <returns>The message.</returns>
    internal static string AppliedMessage(string key, int skipped) => skipped switch
    {
        0 => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.applied", key),
        1 => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.applied.skipped.one", key),
        _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.applied.skipped.other", key, skipped),
    };

    /// <summary>Builds the report of the page's test.</summary>
    /// <returns>The report. Reads the database.</returns>
    private TestResultsReport Report()
    {
        if (Stored() is not { } stored)
        {
            return new TestResultsReport { Missing = true };
        }

        var test = stored.Test;
        var report = new TestResultsReport
        {
            Status = test.Status,
            Name = test.DisplayName,
            Version = test.Version,
            CookieLevel = TestEditPageBase.CookieLevelName(options.Value.Tests.CookieLevel),
            MinSearches = TestSignificance.MinSearches,
            MinFullDays = TestSignificance.MinFullDays,
        };
        if (test.StartedUtc is not { } started)
        {
            return report;
        }

        var end = test.StoppedUtc ?? clock.GetUtcNow().UtcDateTime;
        int fullDays = TestSignificance.FullDays(started, end);
        var totals = serviceProvider.GetRequiredService<TestResultsReader>().Read(test.TestGuid);
        var comparisons = TestSignificance.Compare(totals, fullDays).ToDictionary(comparison => comparison.VariantKey, StringComparer.Ordinal);
        var lastDay = testDays.Get()
            .WhereEquals(nameof(TestDailyInfo.TestGuid), test.TestGuid)
            .OrderByDescending(nameof(TestDailyInfo.Day))
            .TopN(1)
            .Columns(nameof(TestDailyInfo.Day))
            .FirstOrDefault() is { } latest ? DateOnly.FromDateTime(latest.Day) : (DateOnly?)null;
        var startDay = DateOnly.FromDateTime(started);

        bool ending = test.Status is TestInfo.StatusRunning or TestInfo.StatusStopped;
        var indexRules = ending ? IndexRules() : [];
        var effective = serviceProvider.GetRequiredService<IndexSettingsProvider>().GetOrDefaults(IndexName());
        var registry = serviceProvider.GetRequiredService<RankingMethodRegistry>();
        var byKey = stored.Variants.ToDictionary(variant => variant.VariantKey, StringComparer.Ordinal);
        var parsed = stored.Variants.ToDictionary(variant => variant.VariantKey, variant => TestVariantChanges.Parse(variant.Changes, "changes").Changes, StringComparer.Ordinal);

        report.StartDay = Day(startDay);
        report.EndDay = Day(DateOnly.FromDateTime(end));
        report.Days = (end.Date - started.Date).Days;
        report.FullDays = fullDays;
        report.AppliedKey = test.AppliedVariantKey;
        report.AppliedName = test.AppliedVariantKey is { } applied ? byKey.GetValueOrDefault(applied)?.DisplayName : null;
        report.CountsUpTo = lastDay is { } last ? Day(last) : null;
        report.Counted = totals.Sum(variant => variant.Searches);

        // The index's logical searches over the same UTC days the test's counts cover, from the daily totals Search reports reads.
        report.Total = lastDay is { } through ? IndexSearches(startDay, through) : 0;
        report.Warnings = ending ? [.. TestListingPage.Ordered(stored.Variants).SelectMany(variant => Warnings(variant, parsed[variant.VariantKey], indexRules, registry))] : [];
        report.Variants = [.. totals.Select(variant => new TestResultsVariant
        {
            Key = variant.VariantKey,
            Name = byKey.GetValueOrDefault(variant.VariantKey)?.DisplayName,
            Searches = variant.Searches,
            SessionDays = variant.SessionDays,
            ClickThroughRate = variant.ClickThroughRate,
            NoResultRate = variant.ZeroResultRate,
            ConversionRate = variant.ConversionRate,
            AverageClickPosition = variant.AverageClickPosition,
            ClickThrough = Compared(comparisons.GetValueOrDefault(variant.VariantKey)?.ClickThrough),
            NoResult = Compared(comparisons.GetValueOrDefault(variant.VariantKey)?.NoResult),
            Conversion = Compared(comparisons.GetValueOrDefault(variant.VariantKey)?.Conversion),
            Changes = ending && parsed.GetValueOrDefault(variant.VariantKey) is { } changes && variant.VariantKey != TestValidator.Control
                ? ChangeLines(changes, effective, indexRules, registry)
                : [],
            ChangesSettings = parsed.GetValueOrDefault(variant.VariantKey) is { } settingChanges && ChangesSettings(settingChanges),
            ChangesRules = parsed.GetValueOrDefault(variant.VariantKey) is { } ruleChanges && ChangesRules(ruleChanges),
        })];
        return report;
    }

    /// <summary>One rate's comparison with the control as the client shows it.</summary>
    /// <param name="rate">The comparison, or null for the control.</param>
    /// <returns>The difference and verdict; null for the control.</returns>
    internal static TestResultsComparison? Compared(RateComparison? rate) => rate is null
        ? null
        : new TestResultsComparison
        {
            DifferencePoints = rate.DifferencePoints,
            Verdict = rate.Verdict switch
            {
                SignificanceVerdict.TooFewEvents => "tooFewEvents",
                SignificanceVerdict.NotSignificant => "notSignificant",
                SignificanceVerdict.SignificantlyHigher => "higher",
                SignificanceVerdict.SignificantlyLower => "lower",

                // A side without searches is below the minimum sample too.
                _ => "notEnoughData",
            },
        };

    /// <summary>
    /// The warnings of one variant of a running or stopped test against the index now: a ranking method no longer registered, a rule it turns
    /// off that is now disabled for everyone, one it turns on that is now enabled, and a rule it changes that was deleted.
    /// </summary>
    /// <param name="variant">The variant.</param>
    /// <param name="changes">Its parsed changes; null when they do not parse.</param>
    /// <param name="indexRules">The index's rules by GUID.</param>
    /// <param name="registry">The registered ranking methods.</param>
    /// <returns>The warnings, in that order.</returns>
    internal static IEnumerable<string> Warnings(TestVariantInfo variant, TestVariantChanges? changes, IReadOnlyDictionary<Guid, RuleInfo> indexRules, RankingMethodRegistry registry)
    {
        if (changes is null || variant.VariantKey == TestValidator.Control)
        {
            yield break;
        }

        string key = TestListingPage.KeyText(variant.VariantKey);
        if (changes.RankingMethod is { } method && registry.Find(method) is null)
        {
            yield return LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.results.warning.ranking", key, method);
        }

        foreach (var (guid, on) in changes.RulesOff.Select(guid => (guid, false)).Concat(changes.RulesOn.Select(guid => (guid, true))))
        {
            if (!indexRules.TryGetValue(guid, out var rule))
            {
                yield return LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.results.warning.deleted", key);
            }
            else if (rule.Enabled == on)
            {
                yield return LuceneSuiteAdminResources.Format(on ? "lucenesuite.admin.tests.results.warning.nowenabled" : "lucenesuite.admin.tests.results.warning.nowdisabled", rule.DisplayName, key);
            }
        }
    }

    /// <summary>
    /// What applying a variant changes on the index, one line per change against the index's values now: each setting it sets, its ranking
    /// method, each rule it turns off or on, and how many of its rules no longer exist and are skipped.
    /// </summary>
    /// <param name="changes">The variant's stored changes.</param>
    /// <param name="effective">The index's settings in force now.</param>
    /// <param name="indexRules">The index's rules by GUID.</param>
    /// <param name="registry">The registered ranking methods.</param>
    /// <returns>The lines, settings in the Index settings page's order.</returns>
    internal static IReadOnlyList<string> ChangeLines(TestVariantChanges changes, EffectiveIndexSettings effective, IReadOnlyDictionary<Guid, RuleInfo> indexRules, RankingMethodRegistry registry)
    {
        var lines = new List<string>();
        if (changes.Settings is { } settings)
        {
            var values = SettingValues(settings);
            lines.AddRange(TestEditPageBase.SettingOptions(effective)
                .Where(option => values.ContainsKey(option.Key))
                .Select(option => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.apply.setting", option.Label, option.Current, values[option.Key])));
        }

        if (changes.RankingMethod is { } method)
        {
            lines.Add(LuceneSuiteAdminResources.Format(
                "lucenesuite.admin.tests.apply.setting",
                LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.field.rankingmethod"),
                MethodName(effective.RankingMethod ?? StandardRankingMethod.Identifier, registry),
                MethodName(method, registry)));
        }

        lines.AddRange(changes.RulesOff.Select(guid => indexRules.GetValueOrDefault(guid)).OfType<RuleInfo>()
            .Select(rule => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.apply.ruleoff", rule.DisplayName)));
        lines.AddRange(changes.RulesOn.Select(guid => indexRules.GetValueOrDefault(guid)).OfType<RuleInfo>()
            .Select(rule => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.apply.ruleon", rule.DisplayName)));
        int deleted = changes.RulesOff.Concat(changes.RulesOn).Count(guid => !indexRules.ContainsKey(guid));
        if (deleted > 0)
        {
            lines.Add(deleted == 1
                ? LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.apply.deleted.one")
                : LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.apply.deleted.other", deleted));
        }

        return lines;
    }

    /// <summary>The settings a variant sets, by their member in a variant's <c>settings</c>, as the Apply dialog shows their new values.</summary>
    /// <param name="settings">The variant's settings.</param>
    /// <returns>The values it sets; the others are left out.</returns>
    private static Dictionary<string, string> SettingValues(IndexSettingsValues settings)
    {
        static string? Number(double? value) => value is { } number ? TestEditPageBase.Number(number) : null;
        (string Key, string? Value)[] all =
        [
            (IndexSettingsSerializer.FieldWeightsPath, settings.FieldWeights is { } json && IndexSettingsSerializer.ParseFieldWeights(json).Weights is { } weights ? TestEditPageBase.WeightsText(weights) : null),
            (IndexSettingsEditMapping.TypoEnabledPath, settings.TypoEnabled is { } enabled ? TestEditPageBase.OnOff(enabled) : null),
            (IndexSettingsSerializer.TypoMinWordLengthPath, Number(settings.TypoMinWordLength)),
            (IndexSettingsSerializer.TypoTwoEditMinLengthPath, Number(settings.TypoTwoEditMinLength)),
            (IndexSettingsSerializer.TypoWeightPath, Number(settings.TypoWeight)),
            (IndexSettingsSerializer.SynonymWeightPath, Number(settings.SynonymWeight)),
            (IndexSettingsSerializer.SynonymMaxExpansionsPath, Number(settings.SynonymMaxExpansions)),
            (IndexSettingsSerializer.RuleMaxBoostFactorPath, Number(settings.RuleMaxBoostFactor)),
            (IndexSettingsSerializer.SuggestionMaxResultsPath, Number(settings.SuggestionMaxResults)),
            (IndexSettingsSerializer.SuggestionMinInputLengthPath, Number(settings.SuggestionMinInputLength)),
            (IndexSettingsSerializer.SuggestionDidYouMeanBelowPath, Number(settings.SuggestionDidYouMeanBelow)),
            (IndexSettingsSerializer.FacetValuesPerDimensionPath, Number(settings.FacetValuesPerDimension)),
        ];
        return all.Where(setting => setting.Value is not null).ToDictionary(setting => setting.Key, setting => setting.Value!, StringComparer.Ordinal);
    }

    /// <summary>A ranking method's name in the editor's language.</summary>
    /// <param name="identifier">The method's identifier.</param>
    /// <param name="registry">The registered ranking methods.</param>
    /// <returns>Its name; the identifier itself when it is not registered.</returns>
    private static string MethodName(string identifier, RankingMethodRegistry registry) =>
        registry.Find(identifier) is { } method ? LuceneSuiteAdminResources.Localize(method.DisplayName) : identifier;

    /// <summary>Whether applying the changes writes the index's settings (a setting or the ranking method).</summary>
    /// <param name="changes">The changes.</param>
    /// <returns>True when Manage index settings is needed.</returns>
    private static bool ChangesSettings(TestVariantChanges changes) => changes.Settings is not null || changes.RankingMethod is not null;

    /// <summary>Whether applying the changes turns rules on or off.</summary>
    /// <param name="changes">The changes.</param>
    /// <returns>True when Manage rules is needed.</returns>
    private static bool ChangesRules(TestVariantChanges changes) => changes.RulesOff.Count > 0 || changes.RulesOn.Count > 0;

    /// <summary>A UTC day as the report shows it.</summary>
    /// <param name="day">The day.</param>
    /// <returns><c>yyyy-MM-dd</c>.</returns>
    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The index's logical searches over UTC days, summed from the daily totals.</summary>
    /// <param name="from">First day.</param>
    /// <param name="to">Last day.</param>
    /// <returns>The sum. Reads the database.</returns>
    private int IndexSearches(DateOnly from, DateOnly to) => searchDays.Get()
        .WhereEquals(nameof(SearchDailyInfo.IndexName), IndexName())
        .WhereGreaterOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(from))
        .WhereLessOrEquals(nameof(SearchDailyInfo.Day), RollupScheduler.Midnight(to))
        .Column(new AggregatedColumn(AggregationType.Sum, nameof(SearchDailyInfo.Searches)).As(nameof(SearchDailyInfo.Searches)))
        .GetScalarResult(0);

    /// <summary>The index's rules by GUID.</summary>
    /// <returns>The rules, with their names and states. Reads the database.</returns>
    private Dictionary<Guid, RuleInfo> IndexRules() => rules.Get()
        .WhereEquals(nameof(RuleInfo.IndexName), IndexName())
        .Columns(nameof(RuleInfo.RuleGuid), nameof(RuleInfo.DisplayName), nameof(RuleInfo.Enabled))
        .ToList()
        .ToDictionary(rule => rule.RuleGuid);

    /// <summary>The page's test and its variants, when the test is one of the index's.</summary>
    /// <returns>The test and its variants, or null. Reads the database.</returns>
    private (TestInfo Test, List<TestVariantInfo> Variants)? Stored() =>
        TestOwnership.Find(tests, TestId, IndexName()) is { } test
            ? (test, variants.Get().WhereEquals(nameof(TestVariantInfo.TestID), test.TestID).ToList())
            : null;

    /// <summary>Whether the user has a permission of the Site search application.</summary>
    /// <param name="permission">The permission.</param>
    /// <returns>True when granted.</returns>
    private async Task<bool> Can(string permission) => (await permissionEvaluator.Evaluate(permission)).Succeeded;

    /// <summary>A reload of this page (refetched even at the same URL), so it shows the test's new status.</summary>
    /// <returns>The navigation.</returns>
    private INavigateResponse Reload() => NavigateTo(pageLinkGenerator.GetPath<TestResultsPage>(Section()), refetchAllTemplates: true);

    /// <summary>The page parameters of this test's section.</summary>
    /// <returns>The index and test.</returns>
    private PageParameterValues Section() => new()
    {
        { typeof(SearchTuningSectionPage), IndexIdentifier },
        { typeof(TestSectionPage), TestId },
    };

    /// <summary>The section's index name, or empty when it does not exist.</summary>
    /// <returns>The name.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;
}

/// <summary>Client properties of the Results page.</summary>
public sealed class TestResultsClientProperties : TemplateClientProperties
{
    /// <summary>The index's name, for the Apply dialog's title.</summary>
    public string IndexName { get; set; } = string.Empty;

    /// <summary>Whether the user may manage A/B tests (Apply and Stop).</summary>
    public bool CanManageTests { get; set; }

    /// <summary>Whether the user may manage index settings, which applying a setting or ranking method needs.</summary>
    public bool CanManageIndexSettings { get; set; }

    /// <summary>Whether the user may manage rules, which applying rule changes needs.</summary>
    public bool CanManageRules { get; set; }

    /// <summary>Admin path of the test's Settings page.</summary>
    public string SettingsPath { get; set; } = string.Empty;
}

/// <summary>The comparison report of one test.</summary>
public sealed class TestResultsReport
{
    /// <summary>True when the test no longer exists on the index; nothing else is set.</summary>
    public bool Missing { get; set; }

    /// <summary>Draft, Running, Stopped or Applied.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The test's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The test's version token, which Apply and Stop send back.</summary>
    public string? Version { get; set; }

    /// <summary>The UTC day the test started; null for a Draft.</summary>
    public string? StartDay { get; set; }

    /// <summary>The UTC day it ended, or today while it runs; null for a Draft.</summary>
    public string? EndDay { get; set; }

    /// <summary>Calendar days from the start day to the end day.</summary>
    public int Days { get; set; }

    /// <summary>Full UTC days the test ran, as the minimum sample counts them.</summary>
    public int FullDays { get; set; }

    /// <summary>The applied variant's key; null unless Applied.</summary>
    public string? AppliedKey { get; set; }

    /// <summary>The applied variant's name; null unless Applied, or when the variant no longer exists.</summary>
    public string? AppliedName { get; set; }

    /// <summary>The last UTC day with counts; null before the first day is counted.</summary>
    public string? CountsUpTo { get; set; }

    /// <summary>Searches counted toward the test's variants.</summary>
    public int Counted { get; set; }

    /// <summary>The index's logical searches over the counted days.</summary>
    public int Total { get; set; }

    /// <summary>The variant cookie's cookie level by name.</summary>
    public string CookieLevel { get; set; } = string.Empty;

    /// <summary>Fewest counted searches the control and a variant each need before a verdict.</summary>
    public int MinSearches { get; set; }

    /// <summary>Fewest full UTC days a test must run before a verdict.</summary>
    public int MinFullDays { get; set; }

    /// <summary>What changed on the index since the test started that affects its variants; running and stopped tests only.</summary>
    public IReadOnlyList<string> Warnings { get; set; } = [];

    /// <summary>The variants with counts or in the test, the control first.</summary>
    public IReadOnlyList<TestResultsVariant> Variants { get; set; } = [];
}

/// <summary>One variant in the report.</summary>
public sealed class TestResultsVariant
{
    /// <summary>control, b, c or d.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>The variant's name; null when it is no longer in the test.</summary>
    public string? Name { get; init; }

    /// <summary>Counted searches.</summary>
    public int Searches { get; init; }

    /// <summary>Daily distinct search sessions, summed.</summary>
    public int SessionDays { get; init; }

    /// <summary>Share of searches with a click; null without searches.</summary>
    public double? ClickThroughRate { get; init; }

    /// <summary>Share of searches that found nothing; null without searches.</summary>
    public double? NoResultRate { get; init; }

    /// <summary>Share of searches with a conversion; null without searches.</summary>
    public double? ConversionRate { get; init; }

    /// <summary>Average position of the clicked results; null without clicks.</summary>
    public double? AverageClickPosition { get; init; }

    /// <summary>Click-through rate against the control; null for the control.</summary>
    public TestResultsComparison? ClickThrough { get; init; }

    /// <summary>No-result rate against the control; null for the control.</summary>
    public TestResultsComparison? NoResult { get; init; }

    /// <summary>Conversion rate against the control; null for the control.</summary>
    public TestResultsComparison? Conversion { get; init; }

    /// <summary>The Apply dialog's lines; empty for the control and for a test that has ended.</summary>
    public IReadOnlyList<string> Changes { get; init; } = [];

    /// <summary>Whether applying it writes index settings, which needs Manage index settings.</summary>
    public bool ChangesSettings { get; init; }

    /// <summary>Whether applying it turns rules on or off, which needs Manage rules.</summary>
    public bool ChangesRules { get; init; }
}

/// <summary>One rate of a variant against the control's.</summary>
public sealed class TestResultsComparison
{
    /// <summary>The variant's rate minus the control's, in percentage points; null when either has no searches.</summary>
    public double? DifferencePoints { get; init; }

    /// <summary>notEnoughData, tooFewEvents, notSignificant, higher or lower.</summary>
    public string Verdict { get; init; } = string.Empty;
}

/// <summary>Arguments of the Results page's Apply command.</summary>
public sealed class TestApplyArguments
{
    /// <summary>The applied variant's key.</summary>
    public string? VariantKey { get; set; }

    /// <summary>The version the page loaded.</summary>
    public string? Version { get; set; }
}
