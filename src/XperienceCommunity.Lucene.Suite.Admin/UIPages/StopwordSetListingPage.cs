using System.Globalization;

using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Stopwords;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "stopwords",
    uiPageType: typeof(StopwordSetListingPage),
    name: "Stopwords",
    templateName: TemplateNames.LISTING,
    order: 350,
    Icon = Icons.RestrictionList)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The stopword sets of one Lucene index.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="permissionEvaluator">Checks whether the user may manage synonyms (which covers stopwords).</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class StopwordSetListingPage(
    ILuceneIndexManager indexManager,
    IInfoProvider<StopwordSetInfo> sets,
    IUIPermissionEvaluator permissionEvaluator) : ListingPage
{
    /// <summary>Shown in the Words column when the stored words are not a JSON array of strings.</summary>
    internal const string InvalidWordsSummary = "Invalid words: fix or delete this set";

    /// <summary>Shown when a delete names a set of another index.</summary>
    internal const string NotInIndexMessage = "The stopword set does not exist in this index.";

    /// <summary>Words shown in the summary before the ellipsis.</summary>
    private const int SummaryWords = 3;

    /// <summary>Identifier of the index, bound from the parent section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override string ObjectType => StopwordSetInfo.OBJECT_TYPE;

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        string indexName = IndexName();
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;

        // Formatters return plain strings; the native listing renders them as text, never as markup.
        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(StopwordSetInfo.Name), "Name", searchable: true, maxWidth: 30)
            .AddColumn(nameof(StopwordSetInfo.Words), "Words", searchable: true, sortable: false, maxWidth: 50, formatter: (value, _) => Summary(value as string))
            .AddColumn(nameof(StopwordSetInfo.Enabled), "Enabled", formatter: (value, _) => value is true ? "Yes" : "No")
            .AddColumn(nameof(StopwordSetInfo.LastModified), "Last modified (UTC)", defaultSortDirection: SortTypeEnum.Desc, formatter: (value, _) => Date(value));

        PageConfiguration.QueryModifiers.AddModifier((query, _) => query.WhereEquals(nameof(StopwordSetInfo.IndexName), indexName));
        // Links to child pages must carry the section's index parameter; Kentico does not infer ancestors.
        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };
        PageConfiguration.AddEditRowAction<StopwordSetEditPage>(parameters: section);

        // Shown only to roles that may use them; the commands check the permission again on the server.
        if (canManage)
        {
            PageConfiguration.HeaderActions.AddLink<StopwordSetCreatePage>("Create stopword set", Icons.Plus, parameters: section);
            PageConfiguration.HeaderActions.AddLink<StopwordSetPresetPage>("Create from preset", Icons.List, parameters: section);
            PageConfiguration.TableActions.AddDeleteAction(nameof(Delete));
        }

        await base.ConfigurePage();
    }

    /// <summary>Deletes a stopword set of this index; a set of another index is refused and nothing is deleted.</summary>
    /// <param name="id">Identifier of the set.</param>
    /// <returns>The native delete result, or a failure with <see cref="NotInIndexMessage"/>.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override async Task<ICommandResponse<RowActionResult>> Delete(int id)
    {
        if (StopwordSetOwnership.Find(sets, id, IndexName()) is null)
        {
            return ResponseFrom(new RowActionResult(false)).AddErrorMessage(NotInIndexMessage);
        }

        return await base.Delete(id);
    }

    /// <summary>The Words column text: "3 words: buy, cheap, shoes", with an ellipsis after the first three words.</summary>
    /// <param name="wordsJson">Stored words JSON.</param>
    /// <returns>The summary as plain text; <see cref="InvalidWordsSummary"/> when the JSON is not an array of strings.</returns>
    internal static string Summary(string? wordsJson)
    {
        if (StopwordSerializer.ReadWords(wordsJson) is not { } words)
        {
            return InvalidWordsSummary;
        }

        string count = words.Count == 1 ? "1 word" : $"{words.Count.ToString(CultureInfo.InvariantCulture)} words";
        return words.Count == 0
            ? count
            : $"{count}: {string.Join(", ", words.Take(SummaryWords).Select(word => word ?? string.Empty))}{(words.Count > SummaryWords ? "…" : string.Empty)}";
    }

    /// <summary>The name of the section's index.</summary>
    /// <returns>The index name; empty when the index does not exist.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

    /// <summary>Formats a LastModified value.</summary>
    /// <param name="value">Column value.</param>
    /// <returns>"yyyy-MM-dd HH:mm", or empty for a non-date.</returns>
    private static string Date(object? value) =>
        value is DateTime date ? date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : string.Empty;
}

/// <summary>Loads a stopword set only when it belongs to the given index.</summary>
internal static class StopwordSetOwnership
{
    /// <summary>Reads one set and checks its index.</summary>
    /// <param name="sets">Kentico provider of stopword set rows.</param>
    /// <param name="setId">Identifier of the set.</param>
    /// <param name="indexName">Index the caller is working in (from the page parameter, never from the client).</param>
    /// <returns>The set, or null when it does not exist, belongs to another index, or the index name is empty.</returns>
    public static StopwordSetInfo? Find(IInfoProvider<StopwordSetInfo> sets, int setId, string indexName)
    {
        var set = sets.Get().WhereEquals(nameof(StopwordSetInfo.StopwordSetID), setId).FirstOrDefault();
        return set is not null && indexName.Length > 0 && string.Equals(set.IndexName, indexName, StringComparison.OrdinalIgnoreCase)
            ? set
            : null;
    }
}
