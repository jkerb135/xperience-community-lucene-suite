using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Stopwords;

[assembly: UIPage(
    parentType: typeof(StopwordSetListingPage),
    slug: "create",
    uiPageType: typeof(StopwordSetCreatePage),
    name: "{$lucenesuite.admin.stopwords.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(StopwordSetListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(StopwordSetEditPage),
    name: "{$lucenesuite.admin.stopwords.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a stopword set in the section's index, empty or from a language preset.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SYNONYMS)]
public sealed class StopwordSetCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<StopwordSetInfo> sets,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : StopwordSetEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, sets, permissionEvaluator, pageLinkGenerator)
{
    /// <inheritdoc />
    protected override int? EditedSetId => null;
}

/// <summary>Edits one stopword set of the section's index; read-only without Manage synonyms.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class StopwordSetEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<StopwordSetInfo> sets,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : StopwordSetEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, sets, permissionEvaluator, pageLinkGenerator)
{
    /// <summary>Identifier of the edited set.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int StopwordSetId { get; set; }

    /// <inheritdoc />
    protected override int? EditedSetId => StopwordSetId;
}

/// <summary>Shared create/edit logic: permission gates, index ownership, server validation and concurrency.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
public abstract class StopwordSetEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<StopwordSetInfo> sets,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : ModelEditPage<StopwordSetEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Shown when the set changed after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.edit.concurrency");

    /// <summary>Shown when the set was deleted or moved out of the index before saving.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.edit.missing");

    private StopwordSetEditModel? model;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited set, or null on the create page.</summary>
    protected abstract int? EditedSetId { get; }

    /// <inheritdoc />
    protected override StopwordSetEditModel Model =>
        model ??= EditedSetId is { } id && FindSet(id) is { } set ? StopwordSetEditMapping.FromSet(StoredStopwordSet.From(set)) : new StopwordSetEditModel();

    /// <summary>The index must exist and, when editing, the set must belong to it.</summary>
    /// <returns>Invalid (index-missing page) otherwise.</returns>
    public override Task<PageValidationResult> ValidatePage()
    {
        var result = SearchTuningSectionPage.Validate(indexManager, IndexIdentifier);
        if (result.IsValid && EditedSetId is { } id && FindSet(id) is null)
        {
            result = new PageValidationResult { IsValid = false, ErrorMessageKey = SearchTuningSectionPage.IndexMissingMessageKey };
        }

        return Task.FromResult(result);
    }

    /// <summary>Makes the form read-only, without a Save button, for users who may not manage synonyms.</summary>
    /// <returns>A task completing when the page is configured.</returns>
    public override async Task ConfigurePage()
    {
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;
        if (!canManage)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        // Publish sits beside Save in the toolbar, like in the content hub.
        PublishEditTemplateAction.AddTo(PageConfiguration, EditedSetId is { } id ? FindSet(id) : null, canManage, DateTime.UtcNow);
        await base.ConfigurePage();
    }

    /// <summary>Saving needs Manage synonyms; the base command would require the system Update permission, which Site search does not declare.</summary>
    /// <param name="args">Submitted form values.</param>
    /// <returns>The submission result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage synonyms, like saving.</summary>
    /// <param name="args">Changed form values.</param>
    /// <returns>The change result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>Validates the words with the server rules; changes nothing. A page command, unlike a form component command, doesn't put Save in progress.</summary>
    /// <param name="arguments">The component's words JSON.</param>
    /// <returns>The word errors; empty when valid.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<RuleJsonValidationResult>> ValidateWords(StopwordWordsValidationArguments arguments) =>
        Task.FromResult(ResponseFrom(new RuleJsonValidationResult(StopwordFieldErrors.Words(arguments.Value))));

    /// <summary>Gives the status line the edited set.</summary>
    /// <returns>The form items.</returns>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        PublishStatusFormComponent.Configure(
            items, EditedSetId is { } id ? FindSet(id) : null, DateTime.UtcNow);
        return items;
    }

    /// <summary>Publishes, schedules or unpublishes the saved set.</summary>
    /// <param name="arguments">The action, the version the page loaded and the dates of a schedule.</param>
    /// <returns>A reload of the page with a success message; why nothing changed, shown by the toolbar's publish button.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse> Publish(PublishArguments arguments)
    {
        var item = EditedSetId is { } id ? FindSet(id) : null;
        var outcome = PublishCommand.Run(item, arguments, DateTime.UtcNow, () => sets.Set(item!));
        return Task.FromResult<ICommandResponse>(outcome.Refused is { } refused
            ? ResponseFrom(refused)
            : NavigateTo(StopwordSetEditUrl(pageLinkGenerator, IndexIdentifier, item!.StopwordSetID), refetchAllTemplates: true).AddSuccessMessage(outcome.Message!));
    }

    /// <summary>Stores the set after the ownership, concurrency and validation checks, then opens its edit page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items, returned to the client on failure.</param>
    /// <returns>A navigation to the edit page, or a validation failure; writes the row (and its event log entry) on success.</returns>
    protected override async Task<ICommandResponse> ProcessFormData(StopwordSetEditModel model, ICollection<IFormItem> formItems)
    {
        string indexName = indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

        // Re-read the row for the ownership and concurrency checks.
        var set = EditedSetId is { } id ? FindSet(id) : new StopwordSetInfo { IndexName = indexName };
        if (set is null)
        {
            return await Failure(formItems, MissingMessage);
        }

        var stored = EditedSetId is null ? StoredStopwordSet.New : StoredStopwordSet.From(set);
        if (EditedSetId is not null && StopwordSetEditMapping.IsStale(model.LoadedVersion, stored))
        {
            return await Failure(formItems, ConcurrencyMessage);
        }

        if (StopwordSetEditMapping.ValuesToStore(model, EditedSetId is null) is not { } values)
        {
            return await Failure(formItems, StopwordPresetValidationRule.UnknownMessage);
        }

        var result = StopwordSetEditMapping.Validate(values.Name, values.Words, indexName);
        if (result.Errors.Count > 0)
        {
            return await Failure(formItems, string.Join(" ", result.Errors.Select(error => LuceneSuiteAdminResources.Format("lucenesuite.admin.common.patherror", error.Path, LuceneSuiteAdminResources.Message(error)))));
        }

        StopwordSetEditMapping.Apply(result, stored).CopyTo(set);
        sets.Set(set);

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        return NavigateTo(StopwordSetEditUrl(pageLinkGenerator, IndexIdentifier, set.StopwordSetID), refetchAllTemplates: EditedSetId is not null)
            .AddSuccessMessage(EditedSetId is null
                ? LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.edit.created")
                : LuceneSuiteAdminResources.Get("lucenesuite.admin.stopwords.edit.saved"));
    }

    /// <summary>Admin path of a stopword set's edit page under the index's Search tuning section.</summary>
    /// <param name="links">Kentico page link generator.</param>
    /// <param name="indexIdentifier">Identifier of the index.</param>
    /// <param name="setId">Identifier of the set.</param>
    /// <returns>The path.</returns>
    internal static string StopwordSetEditUrl(IPageLinkGenerator links, int indexIdentifier, int setId) => links.GetPath<StopwordSetEditPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), indexIdentifier },
        { typeof(StopwordSetEditPage), setId },
    });

    /// <summary>Loads a set of the section's index.</summary>
    /// <param name="setId">Identifier of the set.</param>
    /// <returns>The set, or null when it does not exist in this index.</returns>
    private StopwordSetInfo? FindSet(int setId) =>
        StopwordSetOwnership.Find(sets, setId, indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty);

    /// <summary>A validation failure that keeps the form's current items.</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
