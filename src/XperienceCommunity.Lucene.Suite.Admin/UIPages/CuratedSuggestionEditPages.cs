using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Suggestions;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

[assembly: UIPage(
    parentType: typeof(CuratedSuggestionListingPage),
    slug: "create",
    uiPageType: typeof(CuratedSuggestionCreatePage),
    name: "{$lucenesuite.admin.suggestions.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(CuratedSuggestionListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(CuratedSuggestionEditPage),
    name: "{$lucenesuite.admin.suggestions.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Adds a suggestion at the end of the section's index's list.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="suggestions">Kentico provider of curated suggestion rows.</param>
/// <param name="blocklist">Kentico provider of blocked suggestions, which refuse a text.</param>
/// <param name="languages">Kentico provider of content languages, read for the Language options' names.</param>
/// <param name="searchService">Searches the saved text, unrecorded, to warn when it finds nothing.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths navigated to after saving.</param>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SYNONYMS)]
public sealed class CuratedSuggestionCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<CuratedSuggestionInfo> suggestions,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    IInfoProvider<ContentLanguageInfo> languages,
    ISuiteSearchService searchService,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : CuratedSuggestionEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, suggestions, blocklist, languages, searchService, permissionEvaluator, pageLinkGenerator)
{
    /// <inheritdoc />
    protected override int? EditedSuggestionId => null;
}

/// <summary>Edits one suggestion of the section's index; read-only without Manage synonyms.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="suggestions">Kentico provider of curated suggestion rows.</param>
/// <param name="blocklist">Kentico provider of blocked suggestions, which refuse a text.</param>
/// <param name="languages">Kentico provider of content languages, read for the Language options' names.</param>
/// <param name="searchService">Searches the saved text, unrecorded, to warn when it finds nothing.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths navigated to after saving.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class CuratedSuggestionEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<CuratedSuggestionInfo> suggestions,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    IInfoProvider<ContentLanguageInfo> languages,
    ISuiteSearchService searchService,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : CuratedSuggestionEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, suggestions, blocklist, languages, searchService, permissionEvaluator, pageLinkGenerator)
{
    /// <summary>Identifier of the edited suggestion.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int CuratedSuggestionId { get; set; }

    /// <inheritdoc />
    protected override int? EditedSuggestionId => CuratedSuggestionId;
}

/// <summary>Shared create/edit logic: permission gates, index ownership, the language options, server validation and concurrency.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="suggestions">Kentico provider of curated suggestion rows.</param>
/// <param name="blocklist">Kentico provider of blocked suggestions, which refuse a text.</param>
/// <param name="languages">Kentico provider of content languages, read for the Language options' names.</param>
/// <param name="searchService">Searches the saved text, unrecorded, to warn when it finds nothing.</param>
/// <param name="permissionEvaluator">Checks Manage synonyms for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the paths navigated to after saving.</param>
public abstract class CuratedSuggestionEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<CuratedSuggestionInfo> suggestions,
    IInfoProvider<BlockedSuggestionInfo> blocklist,
    IInfoProvider<ContentLanguageInfo> languages,
    ISuiteSearchService searchService,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator)
    : ModelEditPage<CuratedSuggestionEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Separates an option's value from its text in the Language options.</summary>
    private const string OptionSeparator = ";";

    private CuratedSuggestionEditModel? model;
    private IReadOnlyCollection<SuggestionBlock>? blocks;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited suggestion, or null on the create page.</summary>
    protected abstract int? EditedSuggestionId { get; }

    /// <inheritdoc />
    protected override CuratedSuggestionEditModel Model => model ??= EditedSuggestionId is { } id && Find(id) is { } suggestion
        ? new CuratedSuggestionEditModel
        {
            Text = suggestion.Text,
            LanguageName = suggestion.LanguageName ?? CuratedSuggestionEditModel.EveryLanguage,
            LoadedVersion = CuratedSuggestionStore.VersionOf(suggestion),
        }
        : new CuratedSuggestionEditModel();

    /// <summary>The index must exist and, when editing, the suggestion must belong to it.</summary>
    /// <returns>Invalid (index-missing page) otherwise.</returns>
    public override Task<PageValidationResult> ValidatePage()
    {
        var result = SearchTuningSectionPage.Validate(indexManager, IndexIdentifier);
        if (result.IsValid && EditedSuggestionId is { } id && Find(id) is null)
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
        PublishEditTemplateAction.AddTo(PageConfiguration, EditedSuggestionId is { } id ? Find(id) : null, canManage, DateTime.UtcNow);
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

    /// <summary>
    /// Gives Language its options ("Every language", then the index's languages by name, and a stored language the index no longer lists) and
    /// the Text field the checks that need the index; Kentico builds the items this way for page loads, changes and submits alike.
    /// </summary>
    /// <returns>The form items.</returns>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        var listed = indexManager.GetIndex(IndexIdentifier)?.LanguageNames ?? [];
        foreach (var component in items.OfType<DropDownComponent>().Where(component => component.Name == nameof(CuratedSuggestionEditModel.LanguageName)))
        {
            component.Properties.OptionsValueSeparator = OptionSeparator;
            component.Properties.Options = string.Join("\n", LanguageOptions(SearchLanguageChoice.Describe(languages, listed), Model.LanguageName)
                .Select(option => $"{option.Name}{OptionSeparator}{OptionText(option.DisplayName)}"));
        }

        foreach (var component in items.OfType<IFormComponent>().Where(component => component.Name == nameof(CuratedSuggestionEditModel.Text)))
        {
            component.AddValidationRule(new CuratedSuggestionTextValidationRule(TextError));
        }

        PublishStatusFormComponent.Configure(
            items, EditedSuggestionId is { } id ? Find(id) : null, DateTime.UtcNow);
        return items;
    }

    /// <summary>Publishes, schedules or unpublishes the saved suggestion.</summary>
    /// <param name="arguments">The action, the version the page loaded and the dates of a schedule.</param>
    /// <returns>A reload of the page with a success message; why nothing changed, shown by the toolbar's publish button.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SYNONYMS)]
    public Task<ICommandResponse> Publish(PublishArguments arguments)
    {
        var item = EditedSuggestionId is { } id ? Find(id) : null;
        var outcome = PublishCommand.Run(item, arguments, DateTime.UtcNow, () => suggestions.Set(item!));
        return Task.FromResult<ICommandResponse>(outcome.Refused is { } refused
            ? ResponseFrom(refused)
            : NavigateTo(EditUrl(item!.CuratedSuggestionID), refetchAllTemplates: true).AddSuccessMessage(outcome.Message!));
    }

    /// <summary>Stores the suggestion after every check, under a lock, then opens the listing (after adding) or reloads the edit page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items, returned to the client on failure.</param>
    /// <returns>
    /// A navigation with a success message, and a warning when the text finds no results today; or a validation failure. Writes the row (with
    /// its event log entry and CI/CD file) and runs one search, which is not recorded.
    /// </returns>
    protected override async Task<ICommandResponse> ProcessFormData(CuratedSuggestionEditModel model, ICollection<IFormItem> formItems)
    {
        var index = indexManager.GetIndex(IndexIdentifier);
        if (index is null)
        {
            return await Failure(formItems, BlockedSuggestionValidation.IndexMissingMessage);
        }

        var (values, error) = CuratedSuggestionStore.Validate(model.Text, model.LanguageName, index.LanguageNames);
        if (values is null)
        {
            return await Failure(formItems, error!);
        }

        var (saved, saveError) = CuratedSuggestionStore.Save(suggestions, await Blocks(index.IndexName), index.IndexName, EditedSuggestionId, model.LoadedVersion, values);
        if (saved is null)
        {
            return await Failure(formItems, saveError!);
        }

        var section = new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } };

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        var response = EditedSuggestionId is null
            ? NavigateTo(pageLinkGenerator.GetPath<CuratedSuggestionListingPage>(section)).AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.create.done"))
            : NavigateTo(EditUrl(saved.CuratedSuggestionID), refetchAllTemplates: true).AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.edit.saved"));
        return await CuratedSuggestionStore.FindsNothingAsync(searchService, index.IndexName, values)
            ? response.AddWarningMessage(CuratedSuggestionStore.NoResultsMessage(values.Text))
            : response;
    }

    /// <summary>The Language options: "Every language" first, then the index's languages, then the stored language when the index no longer lists it.</summary>
    /// <param name="listed">The index's languages with their names, ordered by name.</param>
    /// <param name="current">The form's language value.</param>
    /// <returns>The options.</returns>
    internal static List<SearchLanguageChoice> LanguageOptions(IReadOnlyList<SearchLanguageChoice> listed, string? current)
    {
        List<SearchLanguageChoice> options = [new SearchLanguageChoice(CuratedSuggestionEditModel.EveryLanguage, LuceneSuiteAdminResources.Get("lucenesuite.admin.suggestions.everylanguage")), .. listed];

        // Shown so the form says what is stored; saving refuses it until another language is chosen.
        if (!string.IsNullOrEmpty(current) && !options.Any(option => string.Equals(option.Name, current, StringComparison.OrdinalIgnoreCase)))
        {
            options.Add(new SearchLanguageChoice(current, LuceneSuiteAdminResources.Format("lucenesuite.admin.suggestions.language.notinindex", current)));
        }

        return options;
    }

    /// <summary>An option's text as Kentico's option list reads it: one line, without the value separator.</summary>
    /// <param name="text">The language's name.</param>
    /// <returns>The text with line breaks and separators replaced by spaces.</returns>
    private static string OptionText(string text) => string.Join(' ', text.Split([OptionSeparator, "\r", "\n"], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The Text field's check: the text rules, then a duplicate in the chosen language or a blocked text; a refused language is left to Save.</summary>
    /// <param name="text">The entered text.</param>
    /// <param name="language">The form's Language value.</param>
    /// <returns>The message; null when the text can be saved. Reads the database.</returns>
    private async Task<string?> TextError(string text, string? language)
    {
        var index = indexManager.GetIndex(IndexIdentifier);
        if (index is null)
        {
            return BlockedSuggestionValidation.IndexMissingMessage;
        }

        var (values, error) = CuratedSuggestionStore.Validate(text, language, index.LanguageNames);
        if (values is null)
        {
            var (checkedText, textError) = SuggestionText.Check(text, CuratedSuggestionInfo.TextMaxLength);
            return checkedText is null ? textError : null;
        }

        return CuratedSuggestionStore.Conflict(suggestions, await Blocks(index.IndexName), index.IndexName, EditedSuggestionId, values);
    }

    /// <summary>The index's blocklist, read once per request.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>The blocklist as suggestions read it.</returns>
    private async Task<IReadOnlyCollection<SuggestionBlock>> Blocks(string indexName) =>
        blocks ??= await SuggestionSource.LoadBlocks(blocklist, indexName, CancellationToken.None);

    /// <summary>The edit page of a suggestion of this page's index.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    private string EditUrl(int id) => pageLinkGenerator.GetPath<CuratedSuggestionEditPage>(new PageParameterValues
    {
        { typeof(SearchTuningSectionPage), IndexIdentifier },
        { typeof(CuratedSuggestionEditPage), id },
    });

    /// <summary>Loads a suggestion of the section's index.</summary>
    /// <param name="id">Identifier of the suggestion.</param>
    /// <returns>The suggestion, or null when it does not exist in this index.</returns>
    private CuratedSuggestionInfo? Find(int id) => CuratedSuggestionStore.Find(suggestions, id, indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty);

    /// <summary>A validation failure that keeps the form's current items.</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
