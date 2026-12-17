using CMS.Base;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "suggestions",
    uiPageType: typeof(CuratedSuggestionListingPage),
    name: "{$lucenesuite.admin.suggestions.name$}",
    templateName: TemplateNames.LISTING,
    order: 375,
    Icon = Icons.LightBulb)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The suggestions a marketer adds to one Lucene index, listed in the order visitors get them, with whether visitors get each one.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="suggestions">Kentico provider of curated suggestion rows.</param>
/// <param name="blocklist">Kentico provider of blocked suggestions, read for the Status column.</param>
/// <param name="languages">Kentico provider of content languages, read for the Language column's names.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms, which shows the actions.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class CuratedSuggestionListingPage(
    ILuceneIndexManager indexManager,
    IInfoProvider<CuratedSuggestionInfo> suggestions,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    IInfoProvider<ContentLanguageInfo> languages,
    IUIPermissionEvaluator permissionEvaluator) : ListingPage
{
    /// <summary>Text of the tip shown above the empty listing.</summary>
    internal static string EmptyText => LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.empty");

    private Dictionary<int, int>? positions;
    private IReadOnlyCollection<SuggestionBlock> blocks = [];

    /// <summary>Identifier of the index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override string ObjectType => CuratedSuggestionInfo.OBJECT_TYPE;

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <summary>
    /// Lists the index's suggestions in the order visitors get them, with Language only for an index of several languages; a row opens its editor,
    /// and users who may manage synonyms get Add suggestion and the move and delete actions.
    /// </summary>
    /// <returns>A task completing when the page is configured; reads the index's languages, its blocklist and its suggestions' order.</returns>
    public override async Task ConfigurePage()
    {
        string indexName = IndexName();
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;
        var indexLanguages = indexManager.GetIndex(IndexIdentifier)?.LanguageNames ?? [];
        blocks = await SuggestionSource.LoadBlocks(blocklist, indexName, CancellationToken.None);

        // Only Order sorts, so the listing always shows the order visitors get.
        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(CuratedSuggestionInfo.SortOrder), LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.column.order"), maxWidth: 10, defaultSortDirection: SortTypeEnum.Asc, formatter: (_, row) => Position(row))
            .AddColumn(nameof(CuratedSuggestionInfo.Text), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.text"), searchable: true, sortable: false, maxWidth: 50);
        if (indexLanguages.Count > 1)
        {
            var names = SearchLanguageChoice.Describe(languages, indexLanguages).ToDictionary(choice => choice.Name, choice => choice.DisplayName, StringComparer.OrdinalIgnoreCase);
            PageConfiguration.ColumnConfigurations.AddColumn(
                nameof(CuratedSuggestionInfo.LanguageName),
                LuceneSuiteAdminResources.Get("lucenesuite.admin.common.language"),
                sortable: false,
                formatter: (value, _) => value is string name ? names.GetValueOrDefault(name) ?? name : LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.everylanguage"));
        }

        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(CuratedSuggestionInfo.Enabled), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.status"), sortable: false, formatter: (_, row) => Status(row))
            .AddColumn(nameof(CuratedSuggestionInfo.LastModified), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.lastmodifiedutc"), sortable: false, formatter: (value, _) => RuleListing.Date(ServerTime.ToUtc(value as DateTime?)));

        // Kentico orders by the sorted column first; text and identifier break its ties as suggestions and moves do.
        PageConfiguration.QueryModifiers.AddModifier((query, settings) =>
        {
            var direction = settings.SortBy == nameof(CuratedSuggestionInfo.SortOrder) && settings.SortType == SortTypeEnum.Desc ? OrderDirection.Descending : OrderDirection.Ascending;
            if (string.IsNullOrEmpty(settings.SortBy))
            {
                query = query.OrderBy(direction, nameof(CuratedSuggestionInfo.SortOrder));
            }

            return query
                .WhereEquals(nameof(CuratedSuggestionInfo.IndexName), indexName)
                .OrderBy(direction, nameof(CuratedSuggestionInfo.Text), nameof(CuratedSuggestionInfo.CuratedSuggestionID));
        });

        if (Positions().Count == 0)
        {
            PageConfiguration.Callouts = [new CalloutConfiguration { Content = EmptyText, Type = CalloutType.QuickTip, Placement = CalloutPlacement.OnDesk }];
        }

        // Links to child pages must carry the section's index parameter; Kentico does not infer ancestors.
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        PageConfiguration.AddEditRowAction<CuratedSuggestionEditPage>(parameters: section);

        // Shown only to roles that may use them; the commands check the permission again on the server.
        if (canManage)
        {
            PageConfiguration.HeaderActions.AddLink<CuratedSuggestionCreatePage>(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.create.name"), Icons.Plus, parameters: section);
            PageConfiguration.TableActions
                .AddCommand(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.movetotop"), nameof(MoveToTop), Icons.ArrowUpLine, actionStateEvaluator: (action, row) => action.Disabled = IsFirst(row))
                .AddCommand(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.moveup"), nameof(MoveUp), Icons.ArrowUp, actionStateEvaluator: (action, row) => action.Disabled = IsFirst(row))
                .AddCommand(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.movedown"), nameof(MoveDown), Icons.ArrowDown, actionStateEvaluator: (action, row) => action.Disabled = IsLast(row));
            PageConfiguration.TableActions.AddDeleteAction(nameof(Delete));
        }

        await base.ConfigurePage();
    }

    /// <summary>Makes a suggestion of this index the first.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <returns>A table reload; an error when the suggestion is first already, gone, or of another index. Renumbers the index's suggestions.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<RowActionResult>> MoveToTop(int id) => Task.FromResult(Move(id, CuratedSuggestionMove.Top));

    /// <summary>Moves a suggestion of this index one place up.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <returns>A table reload; an error when the suggestion is first already, gone, or of another index. Renumbers the index's suggestions.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<RowActionResult>> MoveUp(int id) => Task.FromResult(Move(id, CuratedSuggestionMove.Up));

    /// <summary>Moves a suggestion of this index one place down.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <returns>A table reload; an error when the suggestion is last already, gone, or of another index. Renumbers the index's suggestions.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<RowActionResult>> MoveDown(int id) => Task.FromResult(Move(id, CuratedSuggestionMove.Down));

    /// <summary>Deletes a suggestion of this index; a suggestion of another index is refused.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <returns>The native delete result, or a failure; the delete writes the event log entry and removes the CI/CD file.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override async Task<ICommandResponse<RowActionResult>> Delete(int id)
    {
        if (CuratedSuggestionStore.Find(suggestions, id, IndexName()) is null)
        {
            return ResponseFrom(new RowActionResult(true)).AddErrorMessage(CuratedSuggestionStore.MissingMessage);
        }

        return await base.Delete(id);
    }

    /// <summary>
    /// What visitors get of a suggestion, in words: Disabled when switched off, Blocked when the blocklist keeps it back, "Not offered" when it lies
    /// past the most an index offers, and Active otherwise.
    /// </summary>
    /// <param name="enabled">Whether the suggestion is enabled.</param>
    /// <param name="blocked">Whether the blocklist keeps its text back.</param>
    /// <param name="position">Its place in the index's list, from 1.</param>
    /// <returns>The status text.</returns>
    internal static string Status(bool enabled, bool blocked, int position) =>
        !enabled ? LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.status.disabled")
        : blocked ? LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.status.blocked")
        : position > CuratedSuggestionInfo.MaxPerIndex ? LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.status.notoffered", CuratedSuggestionInfo.MaxPerIndex)
        : LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.status.active");

    /// <summary>Runs a move and reloads the table.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <param name="move">Where it goes.</param>
    /// <returns>A reload, with the refusal as an error message.</returns>
    private ICommandResponse<RowActionResult> Move(int id, CuratedSuggestionMove move)
    {
        string indexName = IndexName();
        string? error = indexName.Length == 0 ? CuratedSuggestionStore.MissingMessage : CuratedSuggestionStore.Move(suggestions, indexName, id, move);
        var response = ResponseFrom(new RowActionResult(true));
        return error is null ? response : response.AddErrorMessage(error);
    }

    /// <summary>A row's place in the index's list, from 1, as visitors get it.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The place; empty when the row is not in the list read for this load.</returns>
    private string Position(IDataContainer row) =>
        Positions().TryGetValue(Id(row), out int position) ? position.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>The Status text of a row.</summary>
    /// <param name="row">The row.</param>
    /// <returns>See <see cref="Status(bool, bool, int)"/>.</returns>
    private string Status(IDataContainer row)
    {
        bool blocked = SuggestionEngine.IsBlocked(SynonymEngine.MatchKey(row[nameof(CuratedSuggestionInfo.Text)] as string), blocks);
        return Status(row[nameof(CuratedSuggestionInfo.Enabled)] is true, blocked, Positions().GetValueOrDefault(Id(row)));
    }

    /// <summary>Whether a row is first in the index's list.</summary>
    /// <param name="row">The row.</param>
    /// <returns>True for the first row.</returns>
    private bool IsFirst(IDataContainer row) => Positions().GetValueOrDefault(Id(row)) == 1;

    /// <summary>Whether a row is last in the index's list.</summary>
    /// <param name="row">The row.</param>
    /// <returns>True for the last row.</returns>
    private bool IsLast(IDataContainer row) => Positions().GetValueOrDefault(Id(row)) == Positions().Count;

    /// <summary>Each suggestion's place in the index's list, read once per load.</summary>
    /// <returns>Identifier to place, from 1.</returns>
    private Dictionary<int, int> Positions() =>
        positions ??= CuratedSuggestionStore.Order(suggestions, IndexName()).Select((id, i) => (id, i)).ToDictionary(entry => entry.id, entry => entry.i + 1);

    /// <summary>The identifier of a row.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The identifier.</returns>
    private static int Id(IDataContainer row) => Convert.ToInt32(row[nameof(CuratedSuggestionInfo.CuratedSuggestionID)], System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The name of the section's index.</summary>
    /// <returns>The index name; empty when the index does not exist.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;
}
