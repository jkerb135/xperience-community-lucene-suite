using CMS.Base;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Searches;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "searches",
    uiPageType: typeof(SearchListingPage),
    name: "{$lucenesuite.admin.searches.name$}",
    templateName: TemplateNames.LISTING,
    order: 500,
    Icon = Icons.MagnifierPlus)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The searches stored in the admin for one Lucene index.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="searches">Kentico provider of stored search rows.</param>
/// <param name="permissionEvaluator">Checks whether the user may manage searches.</param>
/// <param name="serviceProvider">Resolves the document catalogs and the code-declared names, which are internal to the Suite.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SearchListingPage(
    ILuceneIndexManager indexManager,
    IInfoProvider<SearchDefinitionInfo> searches,
    IUIPermissionEvaluator permissionEvaluator,
    IServiceProvider serviceProvider) : ListingPage
{
    /// <summary>Shown when a delete names a search of another index.</summary>
    internal static string NotInIndexMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.notinindex");

    /// <summary>Text of the tip shown, next to the native empty listing, while the index has no stored searches.</summary>
    internal static string EmptyText => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.empty");

    /// <summary>The column summaries of the current page, by name and definition, so each row is read and checked once.</summary>
    private readonly Dictionary<(string?, string?), SearchSummary> summaries = [];

    /// <summary>Identifier of the index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override string ObjectType => SearchDefinitionInfo.OBJECT_TYPE;

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        string indexName = IndexName();
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SEARCHES)).Succeeded;
        var code = serviceProvider.GetRequiredService<SuiteCodeSearchNames>();
        // Read once per page load; the formatters below run per row.
        var catalog = serviceProvider.GetRequiredService<SuiteDocumentCatalogs>().ForIndex(indexName) ?? SuiteDocumentCatalog.Fallback;
        ConfigureColumns(PageConfiguration.ColumnConfigurations, row => Summary(row, catalog, code));
        PageConfiguration.PageSizes = [25];

        PageConfiguration.QueryModifiers.AddModifier((query, _) => query.WhereEquals(nameof(SearchDefinitionInfo.IndexName), indexName));
        PageConfiguration.Callouts = [.. Callouts(code, HasNoSearches(indexName))];

        // Links to child pages must carry the section's index parameter; Kentico does not infer ancestors.
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        PageConfiguration.AddEditRowAction<SearchEditPage>(parameters: section);

        // Shown only to roles that may use them; the commands check the permission again on the server.
        if (canManage)
        {
            PageConfiguration.HeaderActions.AddLink<SearchCreatePage>(LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.create.name"), Icons.Plus, parameters: section);
            PageConfiguration.TableActions.AddDeleteAction(nameof(Delete), actionStateEvaluator: ConfirmDelete);
        }

        await base.ConfigurePage();
    }

    /// <summary>Deletes a search of this index; a search of another index is refused and nothing is deleted.</summary>
    /// <param name="id">Identifier of the search.</param>
    /// <returns>The native delete result, or a failure with <see cref="NotInIndexMessage"/>; the delete writes the event log and change log entries.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEARCHES)]
    public override async Task<ICommandResponse<RowActionResult>> Delete(int id)
    {
        if (SearchOwnership.Find(searches, id, IndexName()) is null)
        {
            return ResponseFrom(new RowActionResult(false)).AddErrorMessage(NotInIndexMessage);
        }

        return await base.Delete(id);
    }

    /// <summary>
    /// Adds the listing's columns, four so they fit the narrow admin width. Shows and Status are worked out from the row's stored definition:
    /// Shows reads the Definition column, and Status is loaded externally (not queried) with a formatter reading the same row.
    /// </summary>
    /// <param name="columns">The listing's columns.</param>
    /// <param name="summary">The summary of a row.</param>
    internal static void ConfigureColumns(IList<ColumnConfiguration> columns, Func<IDataContainer, SearchSummary> summary)
    {
        // Formatters return plain strings; the native listing renders them as text, never as markup.
        columns
            .AddColumn(nameof(SearchDefinitionInfo.SearchName), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.name"), searchable: true, maxWidth: 25)
            .AddColumn(nameof(SearchDefinitionInfo.Definition), LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.column.shows"), sortable: false, maxWidth: 20, formatter: (_, row) => summary(row).Shows);
        Computed("Status", LuceneSuiteAdminResources.Get("lucenesuite.admin.common.status"), 15, row => summary(row).Status);
        // No formatter: the native listing renders a date column in the user's time.
        columns.AddColumn(nameof(SearchDefinitionInfo.LastModified), LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.column.modified"), defaultSortDirection: SortTypeEnum.Desc);

        // A column that is not queried (Kentico skips loaded-externally columns) and whose formatter reads the row's other columns.
        void Computed(string name, string caption, int maxWidth, Func<IDataContainer, string> text) => columns.Add(new ColumnConfiguration
        {
            Name = name,
            Caption = caption,
            Visible = true,
            MinWidth = 8,
            MaxWidth = maxWidth,
            LoadedExternally = true,
            Sorting = new SortingConfiguration { Sortable = false },
            Formatter = (_, row) => text(row),
        });
    }

    /// <summary>
    /// The callouts above the listing: the code-declared names (site-wide, because names are unique across the site) and, while the index has no
    /// stored searches, where a search is used; the native listing says itself that there are no records.
    /// </summary>
    /// <param name="code">The names declared in code.</param>
    /// <param name="empty">Whether the index has no stored searches.</param>
    /// <returns>The callouts; plain text.</returns>
    internal static IEnumerable<CalloutConfiguration> Callouts(SuiteCodeSearchNames code, bool empty)
    {
        if (code.Names.Count > 0)
        {
            yield return new CalloutConfiguration
            {
                Content = LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.codenames", string.Join(", ", code.Names.Order(StringComparer.OrdinalIgnoreCase))),
                Type = CalloutType.QuickTip,
                Placement = CalloutPlacement.OnDesk,
            };
        }

        if (empty)
        {
            yield return new CalloutConfiguration { Content = EmptyText, Type = CalloutType.QuickTip, Placement = CalloutPlacement.OnDesk };
        }
    }

    /// <summary>Gives each row's native delete confirmation the search's name and the consequences; the cancel button keeps Kentico's label.</summary>
    /// <param name="action">The row's copy of the delete action.</param>
    /// <param name="row">The row.</param>
    internal static void ConfirmDelete(ActionConfiguration action, IDataContainer row)
    {
        action.ConfirmationConfiguration ??= new ConfirmationConfiguration();
        action.ConfirmationConfiguration.Title = LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.delete.title", row[nameof(SearchDefinitionInfo.SearchName)]);
        action.ConfirmationConfiguration.Detail = LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.delete.detail");
        // The name is stored data: never rendered as markup.
        action.ConfirmationConfiguration.DetailAsHtml = false;
        action.ConfirmationConfiguration.Button = LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.delete.button");
        action.ConfirmationConfiguration.Destructive = true;
    }

    /// <summary>The summary of a row, worked out once per page load.</summary>
    /// <param name="row">The row.</param>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="code">The names declared in code.</param>
    /// <returns>The column texts.</returns>
    private SearchSummary Summary(IDataContainer row, SuiteDocumentCatalog catalog, SuiteCodeSearchNames code)
    {
        var key = (row[nameof(SearchDefinitionInfo.SearchName)] as string, row[nameof(SearchDefinitionInfo.Definition)] as string);
        if (!summaries.TryGetValue(key, out var summary))
        {
            summaries[key] = summary = SearchEditMapping.Summarize(key.Item1, key.Item2, catalog, code);
        }

        return summary;
    }

    /// <summary>Whether the index has no stored searches.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>True when it has none.</returns>
    private bool HasNoSearches(string indexName) =>
        !searches.Get().WhereEquals(nameof(SearchDefinitionInfo.IndexName), indexName).Column(nameof(SearchDefinitionInfo.SearchDefinitionID)).TopN(1).Any();

    /// <summary>The name of the section's index.</summary>
    /// <returns>The index name; empty when the index does not exist.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;
}

/// <summary>Loads a stored search only when it belongs to the given index.</summary>
internal static class SearchOwnership
{
    /// <summary>Reads one search and checks its index.</summary>
    /// <param name="searches">Kentico provider of stored search rows.</param>
    /// <param name="searchId">Identifier of the search.</param>
    /// <param name="indexName">Index the caller is working in (from the page parameter, never from the client).</param>
    /// <returns>The search, or null when it does not exist, belongs to another index, or the index name is empty.</returns>
    public static SearchDefinitionInfo? Find(IInfoProvider<SearchDefinitionInfo> searches, int searchId, string indexName)
    {
        var search = searches.Get().WhereEquals(nameof(SearchDefinitionInfo.SearchDefinitionID), searchId).FirstOrDefault();
        return search is not null && indexName.Length > 0 && string.Equals(search.IndexName, indexName, StringComparison.OrdinalIgnoreCase)
            ? search
            : null;
    }
}
