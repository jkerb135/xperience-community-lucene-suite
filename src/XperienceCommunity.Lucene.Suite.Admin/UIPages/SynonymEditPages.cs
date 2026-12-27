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
using XperienceCommunity.Lucene.Suite.Admin.Synonyms;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Synonyms;

[assembly: UIPage(
    parentType: typeof(SynonymListingPage),
    slug: "create",
    uiPageType: typeof(SynonymCreatePage),
    name: "{$lucenesuite.admin.synonyms.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(SynonymListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(SynonymEditPage),
    name: "{$lucenesuite.admin.synonyms.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a synonym in the section's index.</summary>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SYNONYMS)]
public sealed class SynonymCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SynonymInfo> synonyms,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : SynonymEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, synonyms, permissionEvaluator, pageLinkGenerator)
{
    /// <inheritdoc />
    protected override int? EditedSynonymId => null;
}

/// <summary>Edits one synonym of the section's index; read-only without Manage synonyms.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SynonymEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SynonymInfo> synonyms,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : SynonymEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, synonyms, permissionEvaluator, pageLinkGenerator)
{
    /// <summary>Identifier of the edited synonym.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int SynonymId { get; set; }

    /// <inheritdoc />
    protected override int? EditedSynonymId => SynonymId;
}

/// <summary>Shared create/edit logic: permission gates, index ownership, server validation and concurrency.</summary>
public abstract class SynonymEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SynonymInfo> synonyms,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : ModelEditPage<SynonymEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Refuses a save when someone else changed the synonym after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.synonyms.edit.concurrency");

    /// <summary>Refuses a save of a synonym that was deleted or belongs to another index.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.synonyms.edit.missing");

    private SynonymEditModel? model;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited synonym, or null on the create page.</summary>
    protected abstract int? EditedSynonymId { get; }

    /// <inheritdoc />
    protected override SynonymEditModel Model =>
        model ??= EditedSynonymId is { } id && FindSynonym(id) is { } synonym ? SynonymEditMapping.FromSynonym(StoredSynonym.From(synonym)) : new SynonymEditModel();

    /// <summary>The index must exist and, when editing, the synonym must belong to it.</summary>
    public override Task<PageValidationResult> ValidatePage()
    {
        var result = SearchTuningSectionPage.Validate(indexManager, IndexIdentifier);
        if (result.IsValid && EditedSynonymId is { } id && FindSynonym(id) is null)
        {
            result = new PageValidationResult { IsValid = false, ErrorMessageKey = SearchTuningSectionPage.IndexMissingMessageKey };
        }

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        bool canManage = (await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded;
        if (!canManage)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        // Publish sits beside Save in the toolbar, like in the content hub.
        PublishEditTemplateAction.AddTo(PageConfiguration, EditedSynonymId is { } id ? FindSynonym(id) : null, canManage, DateTime.UtcNow);
        await base.ConfigurePage();
    }

    /// <summary>Saving needs Manage synonyms; the base command would require the system Update permission, which Site search does not declare.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips (Kind switches the Input field) need Manage synonyms, like saving.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>Validates the terms with the server rules; changes nothing. A page command, unlike a form component command, doesn't put Save in progress.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse<RuleJsonValidationResult>> ValidateTerms(SynonymTermsValidationArguments arguments) =>
        Task.FromResult(ResponseFrom(new RuleJsonValidationResult(SynonymFieldErrors.Terms(arguments.Kind, arguments.Input, arguments.Value))));

    /// <summary>Gives the status line the edited synonym.</summary>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        PublishStatusFormComponent.Configure(
            items, EditedSynonymId is { } id ? FindSynonym(id) : null, DateTime.UtcNow);
        return items;
    }

    /// <summary>Publishes, schedules or unpublishes the saved synonym.</summary>
    /// <param name="arguments">The action, the version the page loaded and the dates of a schedule.</param>
    /// <returns>A reload of the page with a success message; why nothing changed, shown by the toolbar's publish button.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse> Publish(PublishArguments arguments)
    {
        var item = EditedSynonymId is { } id ? FindSynonym(id) : null;
        var outcome = PublishCommand.Run(item, arguments, DateTime.UtcNow, () => synonyms.Set(item!));
        return Task.FromResult<ICommandResponse>(outcome.Refused is { } refused
            ? ResponseFrom(refused)
            : NavigateTo(EditUrl(item!.SynonymID), refetchAllTemplates: true).AddSuccessMessage(outcome.Message!));
    }

    /// <inheritdoc />
    protected override async Task<ICommandResponse> ProcessFormData(SynonymEditModel model, ICollection<IFormItem> formItems)
    {
        string indexName = indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

        // Re-read the row for the ownership and concurrency checks.
        var synonym = EditedSynonymId is { } id ? FindSynonym(id) : new SynonymInfo { IndexName = indexName };
        if (synonym is null)
        {
            return await Failure(formItems, MissingMessage);
        }

        var stored = EditedSynonymId is null ? StoredSynonym.New : StoredSynonym.From(synonym);
        if (EditedSynonymId is not null && SynonymEditMapping.IsStale(model.LoadedVersion, stored))
        {
            return await Failure(formItems, ConcurrencyMessage);
        }

        var parsed = SynonymEditMapping.Validate(model.Kind, model.Input, model.Terms, stored.SynonymId, indexName);
        if (parsed.Definition is not { } definition)
        {
            return await Failure(formItems, string.Join(" ", parsed.Errors.Select(error => LuceneSuiteAdminResources.Format("lucenesuite.admin.common.patherror", error.Path, LuceneSuiteAdminResources.Message(error)))));
        }

        SynonymEditMapping.Apply(definition, stored).CopyTo(synonym);
        synonyms.Set(synonym);

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        return NavigateTo(EditUrl(synonym.SynonymID), refetchAllTemplates: EditedSynonymId is not null).AddSuccessMessage(EditedSynonymId is null
            ? LuceneSuiteAdminResources.Get("lucenesuite.admin.synonyms.edit.created")
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.synonyms.edit.saved"));
    }

    /// <summary>The edit page of a synonym of this page's index.</summary>
    /// <param name="synonymId">The synonym.</param>
    private string EditUrl(int synonymId) => pageLinkGenerator.GetPath<SynonymEditPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), IndexIdentifier },
        { typeof(SynonymEditPage), synonymId },
    });

    private SynonymInfo? FindSynonym(int synonymId) =>
        SynonymOwnership.Find(synonyms, synonymId, indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty);

    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
