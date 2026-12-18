using System.Globalization;
using System.Text.RegularExpressions;

using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;

[assembly: UIPage(
    parentType: typeof(SearchListingPage),
    slug: "create",
    uiPageType: typeof(SearchCreatePage),
    name: "{$lucenesuite.admin.searches.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(SearchListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(SearchEditPage),
    name: "{$lucenesuite.admin.searches.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a search in the section's index.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="searches">Kentico provider of stored search rows.</param>
/// <param name="permissionEvaluator">Checks Manage searches for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
/// <param name="searchService">Runs the sample and Preview searches unless the index's strategy registers a search service of its own.</param>
/// <param name="binder">Binds Preview's filter values as the runtime does.</param>
/// <param name="eventLog">Receives sample, value and Preview failures.</param>
/// <param name="serviceProvider">Resolves the Suite's internal catalogs, name check and field value reader.</param>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SEARCHES)]
public sealed class SearchCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SearchDefinitionInfo> searches,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    ISuiteSearchService searchService,
    ISuiteSearchBinder binder,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : SearchEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, searches, permissionEvaluator, pageLinkGenerator, searchService, binder, eventLog, serviceProvider)
{
    /// <inheritdoc />
    protected override int? EditedSearchId => null;
}

/// <summary>Edits one search of the section's index; read-only without Manage searches or when its definition can't be read.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="searches">Kentico provider of stored search rows.</param>
/// <param name="permissionEvaluator">Checks Manage searches for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
/// <param name="searchService">Runs the sample and Preview searches unless the index's strategy registers a search service of its own.</param>
/// <param name="binder">Binds Preview's filter values as the runtime does.</param>
/// <param name="eventLog">Receives sample, value and Preview failures.</param>
/// <param name="serviceProvider">Resolves the Suite's internal catalogs, name check and field value reader.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SearchEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SearchDefinitionInfo> searches,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    ISuiteSearchService searchService,
    ISuiteSearchBinder binder,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : SearchEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, searches, permissionEvaluator, pageLinkGenerator, searchService, binder, eventLog, serviceProvider)
{
    /// <summary>Identifier of the edited search.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int SearchDefinitionId { get; set; }

    /// <inheritdoc />
    protected override int? EditedSearchId => SearchDefinitionId;
}

/// <summary>
/// Shared create/edit logic: permission gates, index ownership, the save pipeline (mapping, writer, read back, check), concurrency and the
/// editor's commands. Every command takes the index from the page parameter and the search from the edit page's parameter, never from its arguments.
/// </summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="searches">Kentico provider of stored search rows.</param>
/// <param name="permissionEvaluator">Checks Manage searches for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds the edit page path navigated to after saving.</param>
/// <param name="searchService">Runs the sample and Preview searches unless the index's strategy registers a search service of its own.</param>
/// <param name="binder">Binds Preview's filter values as the runtime does.</param>
/// <param name="eventLog">Receives sample, value and Preview failures.</param>
/// <param name="serviceProvider">Resolves the Suite's internal catalogs, name check and field value reader.</param>
public abstract partial class SearchEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<SearchDefinitionInfo> searches,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    ISuiteSearchService searchService,
    ISuiteSearchBinder binder,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : ModelEditPage<SearchEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Shown when the search changed after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.concurrency");

    /// <summary>Shown when the search was deleted or moved out of the index before saving.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.missing");

    /// <summary>Page message of a save refused by validation; the details are under the fields.</summary>
    internal static string InvalidMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.invalid");

    /// <summary>Shown when saving over a definition this build can't read.</summary>
    internal static string UnreadableSaveMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.unreadablesave");

    /// <summary>The Name field's explanation on the edit page.</summary>
    internal static string RenameExplanation => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.renameexplanation");

    /// <summary>The warning of a search whose name a code search took.</summary>
    internal static string ShadowedMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.shadowed");

    /// <summary>Preview's answer to a query over the length limit.</summary>
    internal static string QueryTooLongMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.querytoolong");

    /// <summary>Preview's answer to a failed search.</summary>
    internal static string PreviewFailedMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.previewfailed");

    /// <summary>The sample's answer to a failed search.</summary>
    internal static string SampleFailedMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.samplefailed");

    /// <summary>The sample's note while the show-only conditions are not valid.</summary>
    internal static string SampleIncompleteMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.sampleincomplete");

    /// <summary>The sample's note when the show-only conditions match nothing.</summary>
    internal static string SampleEmptyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.sampleempty");

    /// <summary>The value picker's answer to a field outside the allow-list.</summary>
    internal static string UnknownFieldMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.unknownfield");

    /// <summary>The value picker's answer to search text over the length limit.</summary>
    internal static string ValueSearchTooLongMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.valuesearchtoolong");

    /// <summary>The value picker's answer to a failed read.</summary>
    internal static string FieldValuesFailedMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.fieldvaluesfailed");

    /// <summary>Values the picker lists without search text.</summary>
    internal const int TopValues = 12;

    /// <summary>Most values the picker lists for search text.</summary>
    internal const int MaxValues = 50;

    /// <summary>Documents in the sample.</summary>
    internal const int SampleSize = 3;

    /// <summary>Separates an option's value from its text in the drop-downs' option lists; field names never hold it.</summary>
    private const string OptionSeparator = "\u001F";

    private SearchEditModel? model;
    private SuiteDocumentCatalog? catalog;
    private (StoredSearchRow Row, StoredSearchRead Read)? stored;
    private bool storedLoaded;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited search, or null on the create page.</summary>
    protected abstract int? EditedSearchId { get; }

    /// <inheritdoc />
    protected override SearchEditModel Model =>
        model ??= Stored() is { } current ? SearchEditMapping.FromStored(current.Row, current.Read, Catalog()) : new SearchEditModel();

    /// <summary>The index must exist and, when editing, the search must belong to it; Kentico runs this before every command too.</summary>
    /// <returns>Invalid (index-missing page) otherwise.</returns>
    public override Task<PageValidationResult> ValidatePage()
    {
        var result = SearchTuningSectionPage.Validate(indexManager, IndexIdentifier);
        if (result.IsValid && EditedSearchId is not null && Stored() is null)
        {
            result = new PageValidationResult { IsValid = false, ErrorMessageKey = SearchTuningSectionPage.IndexMissingMessageKey };
        }

        return Task.FromResult(result);
    }

    /// <summary>Makes the form read-only, without a Save button, for users who may not manage searches and for a definition this build can't read.</summary>
    /// <returns>A task completing when the page is configured.</returns>
    public override async Task ConfigurePage()
    {
        if (Stored() is { Read.Model: null } || !(await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SEARCHES)).Succeeded)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        await base.ConfigurePage();
    }

    /// <summary>
    /// Gives the components this page's index: the result field options, the row components' fields, the registration callout, the stored
    /// search's problems and the messages above the form. Kentico also builds the items this way for submits and commands.
    /// </summary>
    /// <returns>The form items.</returns>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        var current = Catalog();
        bool registered = !ReferenceEquals(current, SuiteDocumentCatalog.Fallback);
        var loaded = Stored();
        var check = loaded is { Read.Model: { } storedModel } ? StoredSearch.Check(storedModel, current) : null;
        foreach (var component in items.OfType<IFormComponent>())
        {
            if (component.Name == nameof(SearchEditModel.Name) && EditedSearchId is not null)
            {
                component.Properties.ExplanationText = RenameExplanation;
            }
            else if (component is DropDownComponent dropDown
                && component.Name is nameof(SearchEditModel.TitleField) or nameof(SearchEditModel.UrlField) or nameof(SearchEditModel.SummaryField))
            {
                SetOptions(dropDown, ResultFieldOptions(current, registered, component.Name));

                // A stored mapping the check refuses (a field no longer marked for display, say) is explained under its field on open.
                if (ResultFieldProblem(check, component.Name) is { } problem)
                {
                    component.Properties.ExplanationText = problem;
                }
            }
        }

        string? unregistered = registered ? null : UnregisteredMessage(StrategyName());
        foreach (var component in items.OfType<SearchRowsFormComponent>())
        {
            component.Fields = registered ? RowFields(current, component.Path) : [];
            component.Unregistered = unregistered;
            component.Errors = At(check?.Errors ?? [], component.Path);
        }

        foreach (var component in items.OfType<SearchStatusFormComponent>())
        {
            component.Notices = loaded is { } search ? Notices(search.Row.Name, search.Read, check, serviceProvider.GetRequiredService<SuiteCodeSearchNames>()) : [];
        }

        if (indexManager.GetIndex(IndexIdentifier) is { } index)
        {
            foreach (var component in items.OfType<SearchSampleFormComponent>())
            {
                component.Languages = SearchLanguageChoice.OfIndex(serviceProvider, index);
            }
        }

        return items;
    }

    /// <summary>Saving needs Manage searches; the base command would require the system Update permission, which Site search does not declare.</summary>
    /// <param name="args">Submitted form values.</param>
    /// <returns>The submission result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEARCHES)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage searches, like saving.</summary>
    /// <param name="args">Changed form values.</param>
    /// <returns>The change result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEARCHES)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>
    /// Checks the form's current values as a save would (mapping, writer, read back, check against the page index's catalog); changes nothing. A
    /// page command, unlike a form component command, doesn't put Save in progress.
    /// </summary>
    /// <param name="arguments">The form's current values.</param>
    /// <returns>Every problem by JSON path; empty when the search may be saved (the name's own check is <see cref="CheckName"/>).</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEARCHES)]
    public Task<ICommandResponse<RuleJsonValidationResult>> Validate(SearchDraftArguments arguments) =>
        Task.FromResult(ResponseFrom(new RuleJsonValidationResult(LuceneSuiteAdminResources.Localized(Prepare(arguments).Errors))));

    /// <summary>Checks a proposed name: the naming rule, the names declared in code and the other stored searches (this search may keep its own).</summary>
    /// <param name="arguments">The proposed name.</param>
    /// <returns>The problem at path <c>name</c>; empty when the name may be saved.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEARCHES)]
    public Task<ICommandResponse<RuleJsonValidationResult>> CheckName(SearchNameArguments arguments) =>
        Task.FromResult(ResponseFrom(new RuleJsonValidationResult(
            serviceProvider.GetRequiredService<SuiteSearchNameCheck>().Check(arguments.Name, EditedSearchId ?? 0) is { } error ? [error] : [])));

    /// <summary>
    /// The first documents that match the form's show-only conditions, with its result fields (when they pass the checks, else the default
    /// fields), by an untracked empty-query search without rules, synonyms or contact groups; display only, so read-only viewers get it too.
    /// </summary>
    /// <param name="arguments">The form's current values.</param>
    /// <returns>The sample; a note while the conditions are not valid, can't be read without a document definition or match nothing; an error message instead of an exception.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<SearchSampleResult>> SampleDocuments(SearchDraftArguments arguments)
    {
        // Only what the sample shows is checked, so a problem in a filter, a sort option or the page size doesn't stop it.
        var draft = Prepare(new SearchDraftArguments
        {
            TitleField = arguments.TitleField,
            UrlField = arguments.UrlField,
            SummaryField = arguments.SummaryField,
            ShowOnly = arguments.ShowOnly,
        });

        // Conditions that can't be applied must not widen the sample to the whole index.
        if (draft.Model is not { } model || At(draft.Errors, "showOnly").Count > 0)
        {
            // Without a document definition the conditions are not on screen, so there is nothing to complete.
            string note = ReferenceEquals(Catalog(), SuiteDocumentCatalog.Fallback)
                ? LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.sampleunregistered", StrategyName())
                : SampleIncompleteMessage;
            return ResponseFrom(new SearchSampleResult { Note = note });
        }

        var fields = SearchEditMapping.HitFields(draft);
        try
        {
            var showOnly = ShowOnlyQuery(model);
            var response = await SearchAsync(SampleRequest(IndexName()) with { ShowOnly = showOnly });
            if (response.Hits.Count == 0 && showOnly is not null)
            {
                return ResponseFrom(new SearchSampleResult { Note = SampleEmptyMessage });
            }

            return ResponseFrom(new SearchSampleResult { Hits = [.. response.Hits.Select(hit => SearchEditMapping.View(hit, fields))] });
        }
        catch (Exception exception)
        {
            eventLog.LogException("LuceneSuite", "SEARCH_SAMPLE", exception);
            return ResponseFrom(new SearchSampleResult { Error = SampleFailedMessage });
        }
    }

    /// <summary>
    /// The indexed values of one field of the page's index: the 12 most frequent without search text, else up to 50 containing it, plus
    /// which of the values to check no document holds. Only a text field the catalog allows in show-only rows or list-of-values filters is read.
    /// </summary>
    /// <param name="arguments">The field, the search text and the values to check.</param>
    /// <returns>The values with their document counts and the missing values, or an error message instead of an exception.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<SearchFieldValuesResult>> FieldValues(SearchFieldValuesArguments arguments)
    {
        if (arguments.Search?.Length > SearchExecutor.MaxTextLength)
        {
            return Task.FromResult(ResponseFrom(new SearchFieldValuesResult { Error = ValueSearchTooLongMessage }));
        }

        if (arguments.Field is not { } name || Catalog().Field(name) is not { Field.ValueType: SuiteValueType.String } field
            || !(field.ShowOnly || field.Allowed.HasFlag(SuiteFilterKinds.Values)))
        {
            return Task.FromResult(ResponseFrom(new SearchFieldValuesResult { Error = UnknownFieldMessage }));
        }

        try
        {
            // A condition's values and the one being typed; a longer list does no more work.
            string[] check = [.. (arguments.Check ?? []).Take(SuiteShowOnly.MaxValues + 1).Where(value => value is { Length: > 0 and <= SuiteShowOnly.MaxValueLength })];
            var (top, missing) = serviceProvider.GetRequiredService<SuiteFieldValues>()
                .Read(IndexName(), field.Field.Name, arguments.Search, string.IsNullOrEmpty(arguments.Search) ? TopValues : MaxValues, check);
            return Task.FromResult(ResponseFrom(new SearchFieldValuesResult { Values = [.. top.Select(value => new SearchFieldValueView(value.Value, value.Count))], Missing = missing }));
        }
        catch (Exception exception)
        {
            eventLog.LogException("LuceneSuite", "SEARCH_FIELD_VALUES", exception);
            return Task.FromResult(ResponseFrom(new SearchFieldValuesResult { Error = FieldValuesFailedMessage }));
        }
    }

    /// <summary>
    /// Runs the form's current (unsaved) values against the page's index the way the runtime serves a stored search, page 1 only. Nothing is saved,
    /// no search is recorded and no contact group applies.
    /// </summary>
    /// <param name="arguments">The form's values, the query and the panel's filter values.</param>
    /// <returns>The results, filters and sort control; the problems when the search can't be served; an error message instead of an exception.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<SearchPreviewResult>> Preview(SearchPreviewArguments arguments) => ResponseFrom(await RunPreviewAsync(arguments));

    /// <summary>The sample's request: an empty query with rules, synonyms, contact groups and analytics off.</summary>
    /// <param name="indexName">The page's index.</param>
    /// <returns>The request.</returns>
    internal static SuiteSearchRequest SampleRequest(string indexName) => new()
    {
        IndexName = indexName,
        Query = string.Empty,
        PageSize = SampleSize,
        ApplyRules = false,
        ApplySynonyms = false,
        TrackAnalytics = false,
    };

    /// <inheritdoc cref="Preview"/>
    internal async Task<SearchPreviewResult> RunPreviewAsync(SearchPreviewArguments arguments)
    {
        // SearchExecutor throws on a longer query; the panel gets a message instead.
        if (arguments.Query?.Length > SearchExecutor.MaxTextLength)
        {
            return new SearchPreviewResult { Error = QueryTooLongMessage };
        }

        // A language the index does not list is refused, never searched as every language.
        string? languageName = SearchLanguageChoice.Accept(indexManager.GetIndex(IndexIdentifier)?.LanguageNames ?? [], arguments.LanguageName, out string? languageError);
        if (languageError is not null)
        {
            return new SearchPreviewResult { Error = languageError };
        }

        var draft = Prepare(arguments);
        if (!draft.Servable)
        {
            return new SearchPreviewResult
            {
                Error = LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.preview.notserved", Describe(Blocking(draft.Errors))),
                Errors = LuceneSuiteAdminResources.Localized(draft.Errors),
            };
        }

        try
        {
            // The runtime's steps (SuiteSearchEndpoints.RunAsync): bind the visitor's values to the definition, then search with show-only applied
            // after binding, so no panel value can reach or remove it, then describe the filters from the results.
            string indexName = IndexName();
            var definition = StoredSearch.Definition(indexName, Catalog(), draft.Check!);
            var bound = binder.Bind(
                definition,
                arguments.Values.Select(pair => KeyValuePair.Create(pair.Key, new StringValues(pair.Value))),
                new SuiteSearchRequest
                {
                    IndexName = indexName,
                    Query = arguments.Query ?? string.Empty,
                    Page = 1,
                    PageSize = draft.Model!.PageSize!.Value,
                    TrackAnalytics = false,
                    // A preview for the editor, not the editor as a visitor: contact group and member rules see no groups and no member.
                    IsPreview = true,
                });
            // The language binds like the site's page language: after binding, so no panel value can change it.
            var response = await SearchAsync(bound.Request with { ShowOnly = ShowOnlyQuery(draft.Model), LanguageName = languageName });
            var fields = SearchEditMapping.HitFields(draft);
            var dates = draft.Check!.Filters.Where(row => SearchEditMapping.IsDate(Catalog().Field(row.Field!))).Select(row => row.Key).ToHashSet();
            return new SearchPreviewResult
            {
                TotalHits = response.TotalHits,
                Hits = [.. response.Hits.Select(hit => SearchEditMapping.View(hit, fields))],
                Filters = [.. binder.Describe(bound, response).Where(filter => filter.Visible)
                    .Select(filter => new SearchPreviewFilter(filter.Name, filter.Label, KindOf(filter.Identifier), filter.Value, filter.Data, filter.Options, dates.Contains(filter.Name)))],
            };
        }
        catch (Exception exception)
        {
            // The exception message may quote the query, so only the type and stack are logged.
            eventLog.LogError("LuceneSuite", "SEARCH_PREVIEW", $"{exception.GetType().FullName}{Environment.NewLine}{exception.StackTrace}");
            return new SearchPreviewResult { Error = PreviewFailedMessage };
        }
    }

    /// <summary>Stores the search after the ownership, concurrency, name and definition checks, then opens its edit page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items, returned to the client on failure.</param>
    /// <returns>A navigation to the edit page, or a validation failure; writes the row (and its event log and change log entries) on success.</returns>
    protected override async Task<ICommandResponse> ProcessFormData(SearchEditModel model, ICollection<IFormItem> formItems)
    {
        // Re-read the row for the ownership and concurrency checks; a new search takes its index from the page, and a save never moves a search.
        var info = EditedSearchId is { } id ? SearchOwnership.Find(searches, id, IndexName()) : new SearchDefinitionInfo { IndexName = IndexName() };
        if (info is null)
        {
            return await Failure(formItems, MissingMessage);
        }

        StoredSearchModel? previous = null;
        if (EditedSearchId is not null)
        {
            var row = StoredSearchRow.From(info);
            if (SearchEditMapping.IsStale(model.LoadedVersion, row))
            {
                foreach (var status in formItems.OfType<SearchStatusFormComponent>())
                {
                    status.Conflict = true;
                }

                return await Failure(formItems, ConcurrencyMessage);
            }

            // A definition from a newer build is never overwritten by this one.
            previous = StoredSearch.Read(row.Definition).Model;
            if (previous is null)
            {
                return await Failure(formItems, UnreadableSaveMessage);
            }
        }

        var draft = Prepare(SearchEditMapping.ToArguments(model), previous);
        var errors = new List<RuleError>(draft.Errors);
        if (serviceProvider.GetRequiredService<SuiteSearchNameCheck>().Check(model.Name, EditedSearchId ?? 0) is { } nameError)
        {
            errors.Insert(0, nameError);
        }

        if (errors.Count > 0 || draft.Json is null)
        {
            return await Failure(formItems, ShowUnderFields(formItems, errors));
        }

        info.SearchName = model.Name;
        info.Definition = draft.Json;
        try
        {
            searches.Set(info);
        }
        catch (Exception exception) when (exception.IsDuplicateKey())
        {
            // Another user saved the name between the name check above and this save; the unique index on SearchName kept it single.
            return await Failure(formItems, ShowUnderFields(formItems, [ValidationTexts.SearchNameTaken.At("name", model.Name)]));
        }

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        string url = pageLinkGenerator.GetPath<SearchEditPage>(new PageParameterValues
        {
            { typeof(SearchTuningSectionPage), IndexIdentifier },
            { typeof(SearchEditPage), info.SearchDefinitionID },
        });
        return NavigateTo(url, refetchAllTemplates: EditedSearchId is not null).AddSuccessMessage(EditedSearchId is null
            ? LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.created")
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.edit.saved"));
    }

    /// <summary>The messages above the form of a stored search: shadowed by code, unreadable, or not served with the reasons.</summary>
    /// <param name="name">The stored name.</param>
    /// <param name="read">The stored definition as read.</param>
    /// <param name="check">The check of the read model; null when unreadable.</param>
    /// <param name="code">The names declared in code.</param>
    /// <returns>The notices, in order.</returns>
    internal static IReadOnlyList<SearchNotice> Notices(string name, StoredSearchRead read, StoredSearchCheck? check, SuiteCodeSearchNames code)
    {
        var notices = new List<SearchNotice>();
        if (code.Names.Contains(name))
        {
            notices.Add(new SearchNotice("warning", ShadowedMessage));
        }

        if (read.Model is null)
        {
            notices.Add(new SearchNotice("error", LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.unreadable", Describe(read.Errors))));
        }
        else if (check is { Servable: false })
        {
            notices.Add(new SearchNotice("error", LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.notservedbecause", Describe(Blocking(check.Errors)))));
        }

        return notices;
    }

    /// <summary>
    /// Puts each problem under the form field that shows it: the name, page size and result fields on their native fields, the rows' problems
    /// highlighted in their components; problems no field shows go into the page message.
    /// </summary>
    /// <param name="formItems">Form items to mark.</param>
    /// <param name="errors">Problems by JSON path.</param>
    /// <returns>The page message: <see cref="InvalidMessage"/>, plus any problem no field shows.</returns>
    internal static string ShowUnderFields(ICollection<IFormItem> formItems, IReadOnlyList<RuleError> errors)
    {
        var unplaced = new List<RuleError>();
        var components = formItems.OfType<IFormComponent>().ToList();
        var rows = formItems.OfType<SearchRowsFormComponent>().ToList();
        foreach (var group in errors.GroupBy(error => FieldOf(error.Path, rows)))
        {
            if (group.Key is null || components.FirstOrDefault(component => component.Name == group.Key) is not { } component)
            {
                unplaced.AddRange(group);
                continue;
            }

            var problems = group.ToList();
            if (component is SearchRowsFormComponent rowsComponent)
            {
                rowsComponent.Errors = problems;
                component.AddValidationRule(new ServerFailedValidationRule(problems.Count == 1 ? LuceneSuiteAdminResources.Get("lucenesuite.admin.common.fixproblems.one") : LuceneSuiteAdminResources.Format("lucenesuite.admin.common.fixproblems.other", problems.Count)));
            }
            else
            {
                component.AddValidationRule(new ServerFailedValidationRule(string.Join(" ", problems.Select(LuceneSuiteAdminResources.Message))));
            }
        }

        return unplaced.Count == 0 ? InvalidMessage : LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.invalidbecause", Describe(unplaced));
    }

    /// <summary>The form field that shows a problem's path.</summary>
    /// <param name="path">The JSON path.</param>
    /// <param name="rows">The row components.</param>
    /// <returns>The field name; null when no field shows it.</returns>
    private static string? FieldOf(string path, IReadOnlyList<SearchRowsFormComponent> rows) => path switch
    {
        "name" => nameof(SearchEditModel.Name),
        "pageSize" => nameof(SearchEditModel.PageSize),
        "hits.title" => nameof(SearchEditModel.TitleField),
        "hits.url" => nameof(SearchEditModel.UrlField),
        "hits.summary" => nameof(SearchEditModel.SummaryField),
        _ => rows.FirstOrDefault(row => IsAt(path, row.Path))?.Name,
    };

    /// <summary>The problems at or under one JSON member.</summary>
    /// <param name="errors">The problems.</param>
    /// <param name="member">The member, for example <c>filters</c>.</param>
    /// <returns>The problems whose path is the member or one of its rows.</returns>
    private static IReadOnlyList<RuleError> At(IEnumerable<RuleError> errors, string member) => [.. errors.Where(error => IsAt(error.Path, member))];

    /// <summary>Whether a path is a member or under one of its rows.</summary>
    /// <param name="path">The JSON path.</param>
    /// <param name="member">The member.</param>
    /// <returns>True for <c>filters</c> and <c>filters[2].key</c> under <c>filters</c>.</returns>
    private static bool IsAt(string path, string member) => path == member || path.StartsWith(member + "[", StringComparison.Ordinal);

    /// <summary>The problems that keep a search from being served: those outside the visitor filters and sort options.</summary>
    /// <param name="errors">The search's problems.</param>
    /// <returns>Those problems; all of them when there are none, as for a filter bound the form could not be written with.</returns>
    private static IReadOnlyList<RuleError> Blocking(IReadOnlyList<RuleError> errors)
    {
        var blocking = errors.Where(error => !IsAt(error.Path, "filters") && !IsAt(error.Path, "sorts")).ToList();
        return blocking.Count > 0 ? blocking : errors;
    }

    /// <summary>Problems as one plain-text line, naming each field as the form does.</summary>
    /// <param name="errors">The problems.</param>
    /// <returns>"label: message" per problem, or the message alone when no field shows it, joined by spaces.</returns>
    private static string Describe(IEnumerable<RuleError> errors) =>
        string.Join(" ", errors.Select(error => LabelOf(error.Path) is { } label ? LuceneSuiteAdminResources.Format("lucenesuite.admin.common.patherror", label, LuceneSuiteAdminResources.Message(error)) : LuceneSuiteAdminResources.Message(error)));

    /// <summary>The form's name for the field, or the row, a problem's path points at.</summary>
    /// <param name="path">The JSON path.</param>
    /// <returns>For example "Title field" or "Filters for visitors, filter 2"; null when no field shows the path.</returns>
    private static string? LabelOf(string path)
    {
        var parts = RowPath().Match(path);
        string? row = parts.Groups[2].Success ? (int.Parse(parts.Groups[2].Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture) : null;
        return parts.Groups[1].Value switch
        {
            "showOnly" => row is null ? LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.showonly") : LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.field.showonly.row", row),
            "filters" => row is null ? LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.filters") : LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.field.filters.row", row),
            "sorts" => row is null ? LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.sort") : LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.field.sort.row", row),
            _ => path switch
            {
                "name" => LuceneSuiteAdminResources.Get("lucenesuite.admin.common.name"),
                "pageSize" => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.pagesize"),
                "track" => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.track"),
                "hits.title" => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.title"),
                "hits.url" => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.url"),
                "hits.summary" => LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.summary"),
                _ => null,
            },
        };
    }

    /// <summary>A path's row list and, when it is under a row, the row's index.</summary>
    [GeneratedRegex(@"^(showOnly|filters|sorts)(?:\[(\d{1,9})\])?(?![A-Za-z0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex RowPath();

    /// <summary>The query a search's show-only conditions put on every result.</summary>
    /// <param name="model">The search, whose conditions passed the check.</param>
    /// <returns>The query; null without conditions.</returns>
    private static Query? ShowOnlyQuery(StoredSearchModel model) => SuiteShowOnly.Query([.. (model.ShowOnly ?? []).OfType<SuiteShowOnlyRow>()]);

    /// <summary>The type name of the page index's indexing strategy.</summary>
    /// <returns>The name; null when the index does not exist.</returns>
    private string? StrategyName() => indexManager.GetIndex(IndexIdentifier)?.LuceneIndexingStrategyType.Name;

    /// <summary>The callout of the row sections on an index whose strategy has no registered document.</summary>
    /// <param name="strategy">The indexing strategy's type name.</param>
    /// <returns>The text.</returns>
    private static string UnregisteredMessage(string? strategy) =>
        LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.edit.filtersunregistered", strategy);

    /// <summary>The fields a row component offers: show-only fields, filter fields or sortable fields.</summary>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="member">The component's JSON member.</param>
    /// <returns>The options in the catalog's order.</returns>
    private static IReadOnlyList<SearchFieldOption> RowFields(SuiteDocumentCatalog catalog, string member) =>
    [
        .. catalog.Fields
            .Where(field => member switch
            {
                "showOnly" => field.ShowOnly,
                "filters" => (field.Allowed & (SuiteFilterKinds.Values | SuiteFilterKinds.Range | SuiteFilterKinds.YesNo)) != 0,
                _ => field.Allowed.HasFlag(SuiteFilterKinds.Sort),
            })
            .Select(field => new SearchFieldOption(field.Field.Name, field.DisplayName, KindsOf(field.Allowed), SearchEditMapping.IsDate(field))),
    ];

    /// <summary>The JSON names of a field's filter kinds.</summary>
    /// <param name="kinds">The kinds.</param>
    /// <returns>Some of <c>values</c>, <c>range</c>, <c>yesNo</c>, <c>sort</c>.</returns>
    private static IReadOnlyList<string> KindsOf(SuiteFilterKinds kinds) =>
    [
        .. new[] { (SuiteFilterKinds.Values, "values"), (SuiteFilterKinds.Range, "range"), (SuiteFilterKinds.YesNo, "yesNo"), (SuiteFilterKinds.Sort, "sort") }
            .Where(kind => kinds.HasFlag(kind.Item1))
            .Select(kind => kind.Item2),
    ];

    /// <summary>The kind of a described filter, from its filter type's identifier.</summary>
    /// <param name="identifier">The registered identifier.</param>
    /// <returns><c>values</c>, <c>range</c>, <c>yesNo</c> or <c>sort</c>.</returns>
    private static string KindOf(string identifier) => identifier switch
    {
        RangeFilter.Identifier => "range",
        BooleanFilter.Identifier => "yesNo",
        SortFilter.Identifier => "sort",
        _ => "values",
    };

    /// <summary>
    /// The options of a result field drop-down: the registered document's stored text fields its developer marked for display, plus Kentico's Url;
    /// without a registration only the default field. The summary drop-down starts with "No summary".
    /// </summary>
    /// <param name="catalog">The index's catalog.</param>
    /// <param name="registered">Whether the index's strategy has a registered document.</param>
    /// <param name="property">The edit model property.</param>
    /// <returns>Value and text pairs.</returns>
    internal static IEnumerable<(string Value, string Text)> ResultFieldOptions(SuiteDocumentCatalog catalog, bool registered, string? property)
    {
        if (property == nameof(SearchEditModel.SummaryField))
        {
            yield return (string.Empty, LuceneSuiteAdminResources.Get("lucenesuite.admin.searches.field.nosummary"));
        }

        if (!registered)
        {
            if (property == nameof(SearchEditModel.TitleField))
            {
                yield return (StoredSearch.DefaultTitleField, StoredSearch.DefaultTitleField);
            }
            else if (property == nameof(SearchEditModel.UrlField))
            {
                yield return (BaseDocumentProperties.URL, BaseDocumentProperties.URL);
            }

            yield break;
        }

        var fields = catalog.Fields.Where(field => field.HitText).ToList();
        foreach (var field in fields)
        {
            yield return (field.Field.Name, field.DisplayName == field.Field.Name ? field.Field.Name : LuceneSuiteAdminResources.Format("lucenesuite.admin.searches.field.option", field.DisplayName, field.Field.Name));
        }

        if (!fields.Any(field => field.Field.Name == BaseDocumentProperties.URL))
        {
            yield return (BaseDocumentProperties.URL, BaseDocumentProperties.URL);
        }
    }

    /// <summary>The stored search's problem with one result field, shown under the field when the editor opens.</summary>
    /// <param name="check">The check of the stored search; null on the create page or for an unreadable definition.</param>
    /// <param name="property">The edit model property of the field's drop-down.</param>
    /// <returns>The problem's message; null when the field has none.</returns>
    internal static string? ResultFieldProblem(StoredSearchCheck? check, string? property) =>
        check?.Errors.FirstOrDefault(error => FieldOf(error.Path, []) == property) is { } error ? LuceneSuiteAdminResources.Message(error) : null;

    /// <summary>Sets a drop-down's options; control characters in the text become spaces so a line holds one option.</summary>
    /// <param name="dropDown">The drop-down.</param>
    /// <param name="options">Value and text pairs.</param>
    private static void SetOptions(DropDownComponent dropDown, IEnumerable<(string Value, string Text)> options)
    {
        dropDown.Properties.OptionsValueSeparator = OptionSeparator;
        dropDown.Properties.Options = string.Join("\n", options.Select(option =>
            $"{option.Value}{OptionSeparator}{new string([.. option.Text.Select(character => char.IsControl(character) ? ' ' : character)])}"));
    }

    /// <summary>Maps, writes, reads back and checks the form against the page index's catalog, keeping the stored rows' keys.</summary>
    /// <param name="arguments">The form's values.</param>
    /// <returns>The draft.</returns>
    private SearchDraft Prepare(SearchDraftArguments arguments) => Prepare(arguments, Stored()?.Read.Model);

    /// <summary>Maps, writes, reads back and checks the form against the page index's catalog.</summary>
    /// <param name="arguments">The form's values.</param>
    /// <param name="previous">The stored model being edited, or null.</param>
    /// <returns>The draft.</returns>
    private SearchDraft Prepare(SearchDraftArguments arguments, StoredSearchModel? previous) => SearchEditMapping.Prepare(arguments, previous, Catalog());

    /// <summary>The page index's catalog, read once per request.</summary>
    /// <returns>The catalog; the fallback when the index's strategy has no registered document or the index does not exist.</returns>
    private SuiteDocumentCatalog Catalog() =>
        catalog ??= serviceProvider.GetRequiredService<SuiteDocumentCatalogs>().ForIndex(IndexName()) ?? SuiteDocumentCatalog.Fallback;

    /// <summary>
    /// Runs one search through the service visitors' stored searches on the page's index run through: the service registered for the index's
    /// strategy, created for this search and disposed after it, else the site-wide one.
    /// </summary>
    /// <param name="request">The search request.</param>
    /// <returns>The response.</returns>
    /// <exception cref="Exception">Whatever creating, running or disposing the strategy's service throws, or the site-wide search throws.</exception>
    private async Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request)
    {
        // Set here, after binding, so the sample and the preview never read the editor's variant cookie.
        request = request with { IsAdminSearch = true };
        if (serviceProvider.GetRequiredService<SuiteDocumentCatalogs>().SearchServiceType(IndexName()) is not { } type)
        {
            return await searchService.SearchAsync(request);
        }

        var search = SearchCaptureService.Create(serviceProvider, type);
        try
        {
            return await search.SearchAsync(request);
        }
        finally
        {
            search.DisposeInner();
        }
    }

    /// <summary>The edited search of the page's index and its definition as read, loaded once per request.</summary>
    /// <returns>The search; null on the create page or when it does not exist in this index.</returns>
    private (StoredSearchRow Row, StoredSearchRead Read)? Stored()
    {
        if (!storedLoaded)
        {
            storedLoaded = true;
            stored = EditedSearchId is { } id && SearchOwnership.Find(searches, id, IndexName()) is { } info
                ? (StoredSearchRow.From(info), StoredSearch.Read(info.Definition))
                : null;
        }

        return stored;
    }

    /// <summary>The section's index name, or empty when it does not exist.</summary>
    /// <returns>The name.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

    /// <summary>A validation failure that returns the form's current items (with any field errors).</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
