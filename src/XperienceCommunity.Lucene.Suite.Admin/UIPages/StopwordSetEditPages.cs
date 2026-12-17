using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Stopwords;

[assembly: UIPage(
    parentType: typeof(StopwordSetListingPage),
    slug: "create",
    uiPageType: typeof(StopwordSetCreatePage),
    name: "Create stopword set",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(StopwordSetListingPage),
    slug: "preset",
    uiPageType: typeof(StopwordSetPresetPage),
    name: "Create from preset",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(StopwordSetListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(StopwordSetEditPage),
    name: "Edit stopword set",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a stopword set in the section's index.</summary>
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
    internal const string ConcurrencyMessage = "This stopword set was changed by someone else. Reload to see the changes.";

    /// <summary>Shown when the set was deleted or moved out of the index before saving.</summary>
    internal const string MissingMessage = "The stopword set no longer exists in this index.";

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
        if (!(await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SYNONYMS)).Succeeded)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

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

        var result = StopwordSetEditMapping.Validate(model.Name, model.Words, indexName);
        if (result.Errors.Count > 0)
        {
            return await Failure(formItems, string.Join(" ", result.Errors.Select(error => $"{error.Path}: {error.Message}")));
        }

        StopwordSetEditMapping.Apply(result, model.Enabled, stored).CopyTo(set);
        sets.Set(set);

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        return NavigateTo(StopwordSetEditUrl(pageLinkGenerator, IndexIdentifier, set.StopwordSetID), refetchAllTemplates: EditedSetId is not null)
            .AddSuccessMessage(EditedSetId is null ? "Stopword set created." : "Stopword set saved.");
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

/// <summary>Creates a stopword set in the section's index from a built-in language list.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SYNONYMS)]
public sealed class StopwordSetPresetPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<StopwordSetInfo> sets,
    IPageLinkGenerator pageLinkGenerator)
    : ModelEditPage<StopwordPresetModel>(formItemCollectionProvider, formDataBinder)
{
    private StopwordPresetModel? model;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override StopwordPresetModel Model => model ??= new StopwordPresetModel();

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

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

    /// <summary>Stores a new set holding the chosen preset's words, then opens its edit page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items, returned to the client on failure.</param>
    /// <returns>A navigation to the new set's edit page, or a validation failure that stores nothing; writes the row (and its event log entry) on success.</returns>
    protected override async Task<ICommandResponse> ProcessFormData(StopwordPresetModel model, ICollection<IFormItem> formItems)
    {
        if (StopwordPresets.Find(model.Language) is not { } preset)
        {
            return await Failure(formItems, StopwordPresetValidationRule.UnknownMessage);
        }

        string indexName = indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

        // Preset words are copied into the set, not referenced: a later library upgrade never changes a stored set.
        var result = StopwordSetEditMapping.Validate(model.Name, StopwordSerializer.SerializeWords(preset.Words), indexName);
        if (result.Errors.Count > 0)
        {
            return await Failure(formItems, string.Join(" ", result.Errors.Select(error => $"{error.Path}: {error.Message}")));
        }

        var set = new StopwordSetInfo { IndexName = indexName };
        StopwordSetEditMapping.Apply(result, model.Enabled, StoredStopwordSet.New).CopyTo(set);
        sets.Set(set);

        return NavigateTo(StopwordSetEditPageBase.StopwordSetEditUrl(pageLinkGenerator, IndexIdentifier, set.StopwordSetID))
            .AddSuccessMessage("Stopword set created.");
    }

    /// <summary>A validation failure that keeps the form's current items.</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
