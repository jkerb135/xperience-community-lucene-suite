using System.Globalization;

using CMS.Base;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "ab-tests",
    uiPageType: typeof(TestListingPage),
    name: "{$lucenesuite.admin.tests.name$}",
    templateName: TemplateNames.LISTING,
    order: 75,
    Icon = Icons.ArrowsCrooked)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The A/B tests of one Lucene index: their status, split and dates, the running test's callout, and delete.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
/// <param name="variants">Kentico provider of test variant rows, for the split column.</param>
/// <param name="permissionEvaluator">Checks whether the user may manage tests.</param>
/// <param name="serviceProvider">Resolves the test writes, which are internal to the Suite.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class TestListingPage(
    ILuceneIndexManager indexManager,
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IUIPermissionEvaluator permissionEvaluator,
    IServiceProvider serviceProvider) : ListingPage
{
    /// <summary>Shown when a delete names a test that was deleted or belongs to another index.</summary>
    internal static string NotInIndexMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.notinindex");

    /// <summary>The variants and applied key of this index's tests by test, read once per request.</summary>
    private Dictionary<int, TestRowSummary>? summaries;

    /// <summary>Identifier of the index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override string ObjectType => TestInfo.OBJECT_TYPE;

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        string indexName = IndexName();
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_TESTS)).Succeeded;
        ConfigureColumns(PageConfiguration.ColumnConfigurations, Summary);
        PageConfiguration.PageSizes = [25];

        // Started newest first puts the never-started Drafts last (NULL sorts last descending); among them, the latest change first.
        // The dates column also needs the end, which is not a column of its own.
        PageConfiguration.QueryModifiers.AddModifier((query, _) => query
            .AddColumn(nameof(TestInfo.StoppedUtc))
            .WhereEquals(nameof(TestInfo.IndexName), indexName)
            .OrderByDescending(nameof(TestInfo.LastModified)));
        PageConfiguration.Callouts = [.. Callouts(Running(indexName), !HasTests(indexName))];

        // Links to child pages must carry the section's index parameter; Kentico does not infer ancestors. A row opens the test's first page, Results.
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        PageConfiguration.AddEditRowAction<TestSectionPage>(parameters: section);
        PageConfiguration.TableActions.AddLink<TestSettingsPage>(
            LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.edit"),
            Icons.Edit,
            parameters: new PageParameterValues
            {
                { typeof(SearchTuningSectionPage), IndexIdentifier },
                { typeof(TestSectionPage), ActionConfiguration.ROW_IDENTIFIER_PLACEHOLDER },
            });

        // Shown only to roles that may use them; the commands check the permission again on the server.
        if (canManage)
        {
            PageConfiguration.HeaderActions.AddLink<TestCreatePage>(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.create.name"), Icons.Plus, parameters: section);
            PageConfiguration.TableActions.AddDeleteAction(nameof(Delete), actionStateEvaluator: ConfirmDelete);
        }

        await base.ConfigurePage();
    }

    /// <summary>
    /// Deletes a Draft test of this index with its variants. Started tests have results, so they are deleted from their Settings page, which
    /// checks the version the editor saw.
    /// </summary>
    /// <param name="id">Identifier of the test.</param>
    /// <returns>
    /// A reload with "Test deleted."; an error naming the test when it is no longer a Draft (it may have started after the list loaded), or
    /// when it was deleted or belongs to another index. Nothing is deleted then.
    /// </returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_TESTS)]
    public override Task<ICommandResponse<RowActionResult>> Delete(int id)
    {
        var response = ResponseFrom(new RowActionResult(true));
        if (TestOwnership.Find(tests, id, IndexName()) is not { } test)
        {
            return Task.FromResult(response.AddErrorMessage(NotInIndexMessage));
        }

        return Task.FromResult(serviceProvider.GetRequiredService<ISuiteTestAdmin>().Delete(id, version: null).Outcome switch
        {
            TestAdminOutcome.Done => response.AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.deleted")),
            TestAdminOutcome.WrongStatus => response.AddErrorMessage(LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.delete.refused", test.DisplayName)),
            _ => response.AddErrorMessage(NotInIndexMessage),
        });
    }

    /// <summary>Adds the listing's columns: name, status, the variants' split, and the start and end times in UTC.</summary>
    /// <param name="columns">The listing's columns.</param>
    /// <param name="summary">The variants and applied key of a test, by its identifier.</param>
    internal static void ConfigureColumns(IList<ColumnConfiguration> columns, Func<int, TestRowSummary> summary)
    {
        // Formatters return plain strings; the native listing renders them as text, never as markup. Widths are in grid units (8 px), and the
        // minimums must fit beside the Actions column at 1280 px (about 630 px), or the table scrolls sideways: the status and the dates show in
        // full, the name gets what is left, and the variants may truncate.
        columns
            .AddColumn(nameof(TestInfo.DisplayName), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.name"), searchable: true, minWidth: 18, maxWidth: 60)
            .AddComponentColumn(
                nameof(TestInfo.Status),
                NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT,
                LuceneSuiteAdminResources.Get("lucenesuite.admin.common.status"),
                sortable: false,
                minWidth: 14,
                maxWidth: 14,
                modelRetriever: (value, row) => StatusCell(value as string, row[nameof(TestInfo.TestID)] is int id ? summary(id).AppliedKey : null));
        columns.Add(new ColumnConfiguration
        {
            Name = "Variants",
            Caption = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.column.variants"),
            Visible = true,
            MinWidth = 8,
            MaxWidth = 10,
            LoadedExternally = true,
            Sorting = new SortingConfiguration { Sortable = false },
            Formatter = (_, row) => row[nameof(TestInfo.TestID)] is int id ? SplitText(summary(id).Variants) : string.Empty,
        });
        columns
            // One column for the run, sorted by the start: "2026-11-26 to 2026-12-10" fits in 24 units.
            .AddColumn(nameof(TestInfo.StartedUtc), LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.column.dates"), minWidth: 24, maxWidth: 25, defaultSortDirection: SortTypeEnum.Desc, formatter: (value, row) => Dates(value, row));
    }

    /// <summary>
    /// The status cell, each with an icon: Draft neutral (dashed circle), Stopped in the default color (minus circle), Running and Applied as
    /// success (check circle); Applied names the applied variant.
    /// </summary>
    /// <param name="status">The stored status.</param>
    /// <param name="appliedKey">The applied variant's key, or null.</param>
    /// <returns>The cell's props.</returns>
    internal static SimpleStatusNamedComponentCellProps StatusCell(string? status, string? appliedKey) => status switch
    {
        TestInfo.StatusRunning => new() { Label = StatusText(status, appliedKey), IconName = Icons.CheckCircle, IconColor = Color.SuccessIcon, LabelColor = Color.SuccessText },
        TestInfo.StatusApplied => new() { Label = StatusText(status, appliedKey), IconName = Icons.CheckCircle, IconColor = Color.SuccessIcon, LabelColor = Color.SuccessText },
        TestInfo.StatusStopped => new() { Label = StatusText(status, appliedKey), IconName = Icons.MinusCircle, IconColor = Color.IconDefault, LabelColor = Color.TextDefaultOnLight },
        _ => new() { Label = StatusText(status, appliedKey), IconName = Icons.CircleDashed, IconColor = Color.IconLowEmphasis, LabelColor = Color.TextDefaultOnLight },
    };

    /// <summary>A test status as editors read it: Draft, Running, Stopped, or "Applied: B".</summary>
    /// <param name="status">The stored status.</param>
    /// <param name="appliedKey">The applied variant's key, or null.</param>
    /// <returns>The text; the stored value for a status this build does not know.</returns>
    internal static string StatusText(string? status, string? appliedKey) => status switch
    {
        TestInfo.StatusDraft => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.status.draft"),
        TestInfo.StatusRunning => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.status.running"),
        TestInfo.StatusStopped => LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.status.stopped"),
        TestInfo.StatusApplied => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.status.applied", KeyText(appliedKey ?? string.Empty)),
        _ => status ?? string.Empty,
    };

    /// <summary>The variants' split as one line, control first: "Control 50% · B 25% · C 25%".</summary>
    /// <param name="variants">The test's variants.</param>
    /// <returns>The line; empty for a test without variants.</returns>
    internal static string SplitText(IEnumerable<TestVariantInfo> variants) => string.Join(
        " · ",
        Ordered(variants).Select(variant => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.split.part", KeyText(variant.VariantKey), variant.TrafficPercent)));

    /// <summary>A variant key as editors read it: "Control" for the control, else the key's letter in capitals.</summary>
    /// <param name="key">The stored key.</param>
    /// <returns>The text.</returns>
    internal static string KeyText(string key) =>
        key == TestValidator.Control ? LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.variant.control") : key.ToUpperInvariant();

    /// <summary>Variants in their keys' order: control, b, c, d, then any unknown key.</summary>
    /// <param name="variants">The variants.</param>
    /// <returns>The ordered variants.</returns>
    internal static IEnumerable<TestVariantInfo> Ordered(IEnumerable<TestVariantInfo> variants) =>
        variants.OrderBy(variant => TestValidator.VariantKeys.ToList().IndexOf(variant.VariantKey) is var at and >= 0 ? at : int.MaxValue).ThenBy(variant => variant.VariantKey, StringComparer.Ordinal);

    /// <summary>
    /// A test's run as the listing shows it, in UTC days: "2026-11-26 to 2026-12-10" once it ended, "Since 2026-12-17" while it runs, empty before
    /// it starts.
    /// </summary>
    /// <param name="started">The stored start, in server-local time, or null.</param>
    /// <param name="row">The test's row, holding its status and its stored end.</param>
    /// <returns>The run's text.</returns>
    private static string Dates(object? started, IDataContainer row)
    {
        // The columns hold server-local time; the listing shows the UTC day, as its caption says, and the test's pages the full time.
        if (ServerTime.ToUtc(started as DateTime?) is not { } start)
        {
            return string.Empty;
        }

        var end = row[nameof(TestInfo.Status)] as string == TestInfo.StatusRunning ? null : ServerTime.ToUtc(row[nameof(TestInfo.StoppedUtc)] as DateTime?);
        return end is { } stopped
            ? LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.dates.range", Day(start), Day(stopped))
            : LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.dates.since", Day(start));
    }

    /// <summary>A UTC day as the listing shows it.</summary>
    /// <param name="value">The stored value, or null.</param>
    /// <returns><c>yyyy-MM-dd</c>; empty when unset.</returns>
    private static string Day(DateTime? value) => value is { } time ? time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>A UTC time as the test's pages show it.</summary>
    /// <param name="value">The stored value, or null.</param>
    /// <returns><c>yyyy-MM-dd HH:mm</c>; empty when unset.</returns>
    internal static string Utc(object? value) => value is DateTime time ? time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>
    /// The callouts above the listing: the running test with its start date, and, while the index has no tests, what a test is for. The native
    /// listing says itself that there are no records.
    /// </summary>
    /// <param name="running">The index's running test, or null.</param>
    /// <param name="empty">Whether the index has no tests.</param>
    /// <returns>The callouts; plain text.</returns>
    internal static IEnumerable<CalloutConfiguration> Callouts(TestInfo? running, bool empty)
    {
        if (running is not null)
        {
            yield return new CalloutConfiguration
            {
                Content = LuceneSuiteAdminResources.Format(
                    "lucenesuite.admin.tests.running",
                    running.DisplayName,
                    running.StartedUtc?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty),
                Type = CalloutType.QuickTip,
                Placement = CalloutPlacement.OnDesk,
            };
        }

        if (empty)
        {
            yield return new CalloutConfiguration
            {
                Headline = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.empty.title"),
                Content = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.empty"),
                Type = CalloutType.QuickTip,
                Placement = CalloutPlacement.OnDesk,
            };
        }
    }

    /// <summary>
    /// Shows the delete only on Draft rows, with its confirmation naming the test and what stays; a started test is deleted from its Settings
    /// page. The cancel button keeps Kentico's label.
    /// </summary>
    /// <param name="action">The row's copy of the delete action.</param>
    /// <param name="row">The row.</param>
    internal static void ConfirmDelete(ActionConfiguration action, IDataContainer row)
    {
        if (row[nameof(TestInfo.Status)] as string != TestInfo.StatusDraft)
        {
            action.Visible = false;
            return;
        }

        action.ConfirmationConfiguration ??= new ConfirmationConfiguration();
        action.ConfirmationConfiguration.Title = DeleteTitle(row[nameof(TestInfo.DisplayName)] as string ?? string.Empty);
        action.ConfirmationConfiguration.Detail = DeleteDetail(TestInfo.StatusDraft);
        // The name is stored data: never rendered as markup.
        action.ConfirmationConfiguration.DetailAsHtml = false;
        action.ConfirmationConfiguration.Button = LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.delete.button");
        action.ConfirmationConfiguration.Destructive = true;
    }

    /// <summary>The delete confirmation's headline, on the listing and the test's Settings page.</summary>
    /// <param name="name">The test's name.</param>
    /// <returns>"Delete test "(name)"?".</returns>
    internal static string DeleteTitle(string name) => LuceneSuiteAdminResources.Format("lucenesuite.admin.tests.delete.title", name);

    /// <summary>The delete confirmation's text: the results go, rules and settings stay, and an applied test's changes stay too.</summary>
    /// <param name="status">The test's status.</param>
    /// <returns>The text.</returns>
    internal static string DeleteDetail(string status) => status == TestInfo.StatusApplied
        ? LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.delete.detailapplied")
        : LuceneSuiteAdminResources.Get("lucenesuite.admin.tests.delete.detail");

    /// <summary>The variants and applied key of one of this index's tests, all read with two queries per request.</summary>
    /// <param name="testId">The test.</param>
    /// <returns>Its summary; no variants for a test of another index.</returns>
    private TestRowSummary Summary(int testId)
    {
        if (summaries is null)
        {
            var indexTests = tests.Get()
                .WhereEquals(nameof(TestInfo.IndexName), IndexName())
                .Columns(nameof(TestInfo.TestID), nameof(TestInfo.AppliedVariantKey))
                .ToList();
            var byTest = (indexTests.Count == 0
                    ? []
                    : variants.Get().WhereIn(nameof(TestVariantInfo.TestID), indexTests.Select(test => test.TestID).ToList()).ToList())
                .ToLookup(variant => variant.TestID);
            summaries = indexTests.ToDictionary(test => test.TestID, test => new TestRowSummary([.. byTest[test.TestID]], test.AppliedVariantKey));
        }

        return summaries.TryGetValue(testId, out var found) ? found : new TestRowSummary([], null);
    }

    /// <summary>The index's running test.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>The test, or null when none runs.</returns>
    private TestInfo? Running(string indexName) =>
        tests.Get().WhereEquals(nameof(TestInfo.IndexName), indexName).WhereEquals(nameof(TestInfo.Status), TestInfo.StatusRunning).TopN(1).FirstOrDefault();

    /// <summary>Whether the index has tests.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>True when it has at least one.</returns>
    private bool HasTests(string indexName) =>
        tests.Get().WhereEquals(nameof(TestInfo.IndexName), indexName).Column(nameof(TestInfo.TestID)).TopN(1).Any();

    /// <summary>The name of the section's index.</summary>
    /// <returns>The index name; empty when the index does not exist.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;
}

/// <summary>What the listing shows of a test besides its own columns.</summary>
/// <param name="Variants">The test's variants.</param>
/// <param name="AppliedKey">The applied variant's key, or null.</param>
internal sealed record TestRowSummary(IReadOnlyList<TestVariantInfo> Variants, string? AppliedKey);

/// <summary>Loads a test only when it belongs to the given index.</summary>
internal static class TestOwnership
{
    /// <summary>Reads one test and checks its index.</summary>
    /// <param name="tests">Kentico provider of test rows.</param>
    /// <param name="testId">Identifier of the test.</param>
    /// <param name="indexName">Index the caller is working in (from the page parameter, never from the client).</param>
    /// <returns>The test, or null when it does not exist, belongs to another index, or the index name is empty.</returns>
    public static TestInfo? Find(IInfoProvider<TestInfo> tests, int testId, string indexName)
    {
        var test = tests.Get().WhereEquals(nameof(TestInfo.TestID), testId).FirstOrDefault();
        return test is not null && indexName.Length > 0 && string.Equals(test.IndexName, indexName, StringComparison.OrdinalIgnoreCase) ? test : null;
    }
}
