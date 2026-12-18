using CMS.Core;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>Client properties of the actions component: the limits the client enforces on "Add".</summary>
public sealed class RuleActionsClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Most pins per rule.</summary>
    public int MaxPins { get; set; } = RuleLimits.Pins;

    /// <summary>Highest pin position.</summary>
    public int MaxPosition { get; set; } = RuleLimits.MaxPosition;

    /// <summary>Most hides per rule.</summary>
    public int MaxHides { get; set; } = RuleLimits.Hides;

    /// <summary>Most boosts per rule.</summary>
    public int MaxBoosts { get; set; } = RuleLimits.Boosts;
}

/// <summary>An indexed item as the picker and the rows show it.</summary>
/// <param name="ItemGuid">The ItemGuid stored in the index.</param>
/// <param name="Title">Stored title, or the ItemGuid.</param>
/// <param name="ContentType">Stored content type name, when the index stores one.</param>
public sealed record RuleItem(Guid ItemGuid, string Title, string? ContentType);

/// <summary>Result of the Search and Describe commands.</summary>
/// <param name="Items">Found items.</param>
/// <param name="Error">Why nothing was searched, or null.</param>
public sealed record RuleItemsResult(IReadOnlyList<RuleItem> Items, string? Error);

/// <summary>Arguments of the Search command.</summary>
public sealed class RuleItemSearchArguments
{
    /// <summary>Query text; empty lists the first documents.</summary>
    public string? Query { get; set; }
}

/// <summary>Arguments of the Describe command.</summary>
public sealed class RuleItemDescribeArguments
{
    /// <summary>ItemGuids to resolve.</summary>
    public List<Guid>? Items { get; set; }
}

/// <summary>
/// Editor of a rule's actions: one card per built-in action type, developers' actions and unknown actions. Its commands search this index for
/// items to pin or hide and resolve stored ItemGuids to titles.
/// </summary>
[ComponentAttribute(typeof(RuleActionsComponentAttribute))]
public sealed class RuleActionsFormComponent(
    ILocalizationService localizationService,
    ILuceneIndexManager indexManager,
    ISuiteSearchService searchService,
    IServiceProvider services)
    : FormComponent<FormComponentProperties, RuleActionsClientProperties, string>(localizationService)
{
    /// <inheritdoc />
    public override string ClientComponentName => "@xperience-community/lucene-suite/RuleActions";

    internal const int SearchPageSize = 20;
    /// <summary>The item pickers' answer when the page's index no longer exists.</summary>
    internal static string IndexMissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.items.indexmissing");

    /// <summary>The page's bound index; set by the rule edit pages on every request, never by the client.</summary>
    internal int IndexIdentifier { get; set; }

    /// <summary>Searches this index with rules off and without analytics; each ItemGuid is listed once.</summary>
    [FormComponentCommand]
    public async Task<ICommandResponse<RuleItemsResult>> Search(RuleItemSearchArguments arguments)
    {
        if (IndexName() is not { } indexName)
        {
            return await Error(IndexMissingMessage);
        }

        try
        {
            var response = await searchService.SearchAsync(new SuiteSearchRequest
            {
                IndexName = indexName,
                Query = arguments.Query,
                PageSize = SearchPageSize,
                ApplyRules = false,
                TrackAnalytics = false,
                IsAdminSearch = true,
            });
            return await Items(SuiteItemLookup.FromHits(response.Hits, Lookup.TitleField(indexName)));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return await Error(QueryTesterPage.ValidationMessage(exception));
        }
    }

    /// <summary>Resolves ItemGuids to their stored titles; items no longer in the index are left out.</summary>
    [FormComponentCommand]
    public Task<ICommandResponse<RuleItemsResult>> Describe(RuleItemDescribeArguments arguments)
    {
        var guids = (arguments.Items ?? []).Distinct().ToList();
        if (guids.Count > SuiteItemLookup.MaxItems)
        {
            return Error(LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.items.toomany", SuiteItemLookup.MaxItems));
        }

        if (IndexName() is not { } indexName)
        {
            return Error(IndexMissingMessage);
        }

        try
        {
            return Items(Lookup.Describe(indexName, guids));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return Error(QueryTesterPage.ValidationMessage(exception));
        }
    }

    // SuiteItemLookup is internal to the package, so it cannot appear in this public constructor.
    private SuiteItemLookup Lookup => services.GetRequiredService<SuiteItemLookup>();

    private string? IndexName() => IndexIdentifier > 0 ? indexManager.GetIndex(IndexIdentifier)?.IndexName : null;

    private Task<ICommandResponse<RuleItemsResult>> Items(IReadOnlyList<SuiteItem> items) =>
        Task.FromResult(ResponseFrom(new RuleItemsResult([.. items.Select(item => new RuleItem(item.ItemGuid, item.Title, item.ContentType))], null)));

    private Task<ICommandResponse<RuleItemsResult>> Error(string message) =>
        Task.FromResult(ResponseFrom(new RuleItemsResult([], message)));
}

/// <summary>Edits the property with <see cref="RuleActionsFormComponent"/>.</summary>
public sealed class RuleActionsComponentAttribute : FormComponentAttribute;
