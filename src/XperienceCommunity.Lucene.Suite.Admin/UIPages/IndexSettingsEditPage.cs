using System.Globalization;
using System.Text.Json;

using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: UIPage(
    parentType: typeof(SearchTuningSectionPage),
    slug: "settings",
    uiPageType: typeof(IndexSettingsEditPage),
    name: "{$lucenesuite.admin.settings.name$}",
    templateName: TemplateNames.EDIT,
    order: 450,
    Icon = Icons.Cogwheel)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Edits the settings of the section's index (one row per index); read-only without Manage index settings.</summary>
/// <param name="formItemCollectionProvider">Kentico form item builder.</param>
/// <param name="formDataBinder">Kentico form data binder.</param>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="rows">Kentico provider of index settings rows.</param>
/// <param name="permissionEvaluator">Checks Manage index settings for the read-only gate.</param>
/// <param name="pageLinkGenerator">Builds this page's path (navigated to after saving) and the query tester's.</param>
/// <param name="options">Suite options; their values are the defaults the explanations name.</param>
/// <param name="serviceProvider">Resolves the index field catalog, which is internal to the Suite.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class IndexSettingsEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<IndexSettingsInfo> rows,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<SuiteSearchOptions> options,
    IServiceProvider serviceProvider)
    : ModelEditPage<IndexSettingsEditModel>(formItemCollectionProvider, formDataBinder)
{
    /// <summary>Shown when the settings changed (or were first saved) after the form loaded them.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.concurrency");

    /// <summary>Page message of a save refused by validation; the details are under the fields.</summary>
    internal static string InvalidMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.invalid");

    private IndexSettingsEditModel? model;
    private IndexFieldCatalogResult? catalog;

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <inheritdoc />
    protected override IndexSettingsEditModel Model => model ??= IndexSettingsEditMapping.FromStored(StoredIndexSettings.From(FindRow()));

    /// <summary>Repeats the section's index check (Kentico validates only the requested page).</summary>
    /// <returns>Invalid (index-missing page) when the index does not exist.</returns>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(SearchTuningSectionPage.Validate(indexManager, IndexIdentifier));

    /// <summary>Adds Reset to site defaults, or makes the form read-only, without a Save button, for users who may not manage index settings.</summary>
    /// <returns>A task completing when the page is configured.</returns>
    public override async Task ConfigurePage()
    {
        if (!(await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_INDEX_SETTINGS)).Succeeded)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }
        else
        {
            PageConfiguration.AdditionalActions.Add(new ButtonEditTemplateActionComponent(ActionType.Command)
            {
                Label = LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.reset.button"),
                Parameter = nameof(ResetToSiteDefaults),
                ButtonColor = ButtonColor.Secondary,
                SubmitFormData = true,

                // Without this, Kentico would ask about unsaved changes when the page reloads after the reset.
                ResetAllDataChanges = true,
                ConfirmationDialog = new ConfirmationDialog
                {
                    Title = LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.reset.title"),
                    Detail = LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.reset.detail"),
                    Button = LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.reset.button"),
                    Destructive = true,
                },
            });
        }

        await base.ConfigurePage();
    }

    /// <summary>Gives the fields their explanations, placeholders and options, which name the site defaults, and the field weights editor its index's fields and tester path; Kentico also builds the items this way for submits and commands.</summary>
    /// <returns>The form items.</returns>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        var defaults = options.Value;
        var numbers = IndexSettingsEditMapping.NumberSettings(defaults);
        foreach (var component in items.OfType<IFormComponent>())
        {
            if (component.Name is { } name && numbers.TryGetValue(name, out var setting))
            {
                component.Properties.ExplanationText = setting.Explanation;

                // Kentico's decimal input has no placeholder, so decimal settings name the default in the explanation only.
                if (component is NumberInputComponent number)
                {
                    number.Properties.WatermarkText = IndexSettingsEditMapping.NumberText(setting.SiteDefault);
                }
            }
        }

        foreach (var component in items.OfType<RadioGroupComponent>().Where(component => component.Name == nameof(IndexSettingsEditModel.TypoEnabled)))
        {
            component.Properties.Options = IndexSettingsEditMapping.TypoOptions(defaults.Typos.Enabled);
        }

        foreach (var component in items.OfType<FieldWeightsFormComponent>())
        {
            component.Properties.ExplanationText = IndexSettingsEditMapping.FieldWeightsExplanation(defaults, IndexName());
            component.AvailableFields = Catalog().Fields;
            component.TesterPath = pageLinkGenerator.GetPath<QueryTesterPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } });
        }

        // A stored method that is no longer registered is shown with its error on open; searches use the standard ranking meanwhile.
        var registry = serviceProvider.GetRequiredService<RankingMethodRegistry>();
        string? storedMethod = Model.RankingMethod;
        foreach (var component in items.OfType<RankingMethodFormComponent>())
        {
            component.Methods = RankingMethodOption.Of(registry);
            component.Error = string.IsNullOrEmpty(storedMethod) || IndexSettingsSerializer.CheckRankingMethod(storedMethod, IsRankingMethod) is not { } error
                ? null
                : LuceneSuiteAdminResources.Message(error);
        }

        return items;
    }

    /// <summary>Saving needs Manage index settings; the base command would require the system Update permission, which Site search does not declare.</summary>
    /// <param name="args">Submitted form values.</param>
    /// <returns>The submission result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_INDEX_SETTINGS)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage index settings, like saving.</summary>
    /// <param name="args">Changed form values.</param>
    /// <returns>The change result.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_INDEX_SETTINGS)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>Clears every stored setting of the index, so its searches use the site defaults.</summary>
    /// <param name="args">The form as open in the browser; only the version it loaded is read.</param>
    /// <returns>
    /// A navigation to this page, or only an error message, with nothing written, when someone else saved since the form loaded.
    /// An index without stored settings writes nothing.
    /// </returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_INDEX_SETTINGS)]
    public Task<ICommandResponse> ResetToSiteDefaults(FormSubmissionCommandArguments args)
    {
        var row = FindRow();
        string? loadedVersion = args.Data.TryGetValue(nameof(IndexSettingsEditModel.LoadedVersion), out var version) && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;
        if (IndexSettingsEditMapping.IsStale(loadedVersion, StoredIndexSettings.From(row)))
        {
            return Task.FromResult(Response().AddErrorMessage(ConcurrencyMessage));
        }

        if (row is not null)
        {
            StoredIndexSettings.None.CopyTo(row);
            rows.Set(row);
        }

        return Task.FromResult(Reload(LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.reset.done")));
    }

    /// <summary>Stores the settings after the concurrency and validation checks, then reloads the page.</summary>
    /// <param name="model">Bound form values.</param>
    /// <param name="formItems">Form items; refused fields get their error and are returned to the client.</param>
    /// <returns>
    /// A navigation to this page, or a validation failure that stores nothing. On success creates or updates the index's one row,
    /// which writes its event log entry and clears the cached settings.
    /// </returns>
    protected override async Task<ICommandResponse> ProcessFormData(IndexSettingsEditModel model, ICollection<IFormItem> formItems)
    {
        // Re-read the row for the concurrency check.
        var row = FindRow();
        var stored = StoredIndexSettings.From(row);
        if (IndexSettingsEditMapping.IsStale(model.LoadedVersion, stored))
        {
            return await Failure(formItems, ConcurrencyMessage);
        }

        var errors = IndexSettingsEditMapping.Validate(model, stored, Catalog(), options.Value.Typos, IsRankingMethod);
        if (errors.Count > 0)
        {
            return await Failure(formItems, ShowUnderFields(formItems, model, errors));
        }

        row ??= new IndexSettingsInfo { IndexName = IndexName(), IndexSettingsGuid = IndexSettingsInfo.GuidFor(IndexName()) };
        IndexSettingsEditMapping.ToStored(model).CopyTo(row);
        try
        {
            rows.Set(row);
        }
        catch (Exception exception) when (exception.IsDuplicateKey())
        {
            // Another user created the index's row between the read above and this insert; the unique index on IndexName kept it single.
            return await Failure(formItems, ConcurrencyMessage);
        }

        return Reload(LuceneSuiteAdminResources.Get("lucenesuite.admin.settings.saved"));
    }

    /// <summary>Reloads this page with a success message. Kentico's client ignores the items of a successful submit, so only a refetch at the same URL gives the form its new values and version token.</summary>
    /// <param name="message">Success message shown to the user.</param>
    /// <returns>The navigation response.</returns>
    private ICommandResponse Reload(string message)
    {
        string url = pageLinkGenerator.GetPath<IndexSettingsEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexIdentifier } });
        return NavigateTo(url, refetchAllTemplates: true).AddSuccessMessage(message);
    }

    /// <summary>Puts each error under the form field that shows its setting: field weight errors joined into one message naming the row, the others on their own field.</summary>
    /// <param name="formItems">Form items to mark.</param>
    /// <param name="model">Submitted form values (for the field weight row numbers).</param>
    /// <param name="errors">Validation errors by serializer path.</param>
    /// <returns>The page message: <see cref="InvalidMessage"/>, plus any error no field shows.</returns>
    internal static string ShowUnderFields(ICollection<IFormItem> formItems, IndexSettingsEditModel model, IReadOnlyList<RuleError> errors)
    {
        var unplaced = new List<string>();
        foreach (var group in errors.GroupBy(error => IndexSettingsEditMapping.FieldOf(error.Path)))
        {
            var component = group.Key is null ? null : formItems.OfType<IFormComponent>().FirstOrDefault(item => item.Name == group.Key);
            string message = group.Key == nameof(IndexSettingsEditModel.FieldWeights)
                ? IndexSettingsEditMapping.FieldWeightsMessage(model.FieldWeights, [.. group])
                : string.Join(" ", group.Select(LuceneSuiteAdminResources.Message));
            if (component is null)
            {
                unplaced.Add(message);
                continue;
            }

            component.AddValidationRule(new ServerFailedValidationRule(message));
        }

        return string.Join(" ", [InvalidMessage, .. unplaced]);
    }

    /// <summary>Whether a ranking method identifier is registered.</summary>
    /// <param name="identifier">The identifier.</param>
    /// <returns>True when a method has it, ignoring case.</returns>
    private bool IsRankingMethod(string identifier) => serviceProvider.GetRequiredService<RankingMethodRegistry>().Find(identifier) is not null;

    /// <summary>The section's index name, or empty when it does not exist.</summary>
    /// <returns>The name.</returns>
    private string IndexName() => indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

    /// <summary>The index's fields, read once per request.</summary>
    /// <returns>The catalog; empty and unreadable when the index does not exist or cannot be read.</returns>
    private IndexFieldCatalogResult Catalog() =>
        catalog ??= indexManager.GetIndex(IndexIdentifier) is { } index
            ? serviceProvider.GetRequiredService<IndexFieldCatalog>().Read(index)
            : new IndexFieldCatalogResult([], false);

    /// <summary>Loads the index's settings row (the stored columns and the version).</summary>
    /// <returns>The row, or null when the index has none (or does not exist).</returns>
    private IndexSettingsInfo? FindRow()
    {
        string indexName = IndexName();
        return indexName.Length == 0
            ? null
            : rows.Get()
                .WhereEquals(nameof(IndexSettingsInfo.IndexName), indexName)
                .TopN(1)
                .FirstOrDefault();
    }

    /// <summary>A validation failure that returns the form's current items (with any field errors).</summary>
    /// <param name="formItems">Form items to return.</param>
    /// <param name="message">Error shown to the user.</param>
    /// <returns>The failure response.</returns>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
