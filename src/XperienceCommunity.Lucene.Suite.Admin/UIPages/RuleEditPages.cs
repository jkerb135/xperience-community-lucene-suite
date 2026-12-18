using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;

[assembly: UIPage(
    parentType: typeof(RuleListingPage),
    slug: "create",
    uiPageType: typeof(RuleCreatePage),
    name: "{$lucenesuite.admin.rules.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(RuleListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(RuleEditPage),
    name: "{$lucenesuite.admin.rules.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a rule in the section's index.</summary>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_RULES)]
public sealed class RuleCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IServiceProvider serviceProvider)
    : RuleEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, rules, permissionEvaluator, pageLinkGenerator, serviceProvider)
{
    /// <inheritdoc />
    protected override int? EditedRuleId => null;
}

/// <summary>Edits one rule of the section's index; read-only without Manage rules.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class RuleEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IServiceProvider serviceProvider)
    : RuleEditPageBase(formItemCollectionProvider, formDataBinder, indexManager, rules, permissionEvaluator, pageLinkGenerator, serviceProvider)
{
    /// <summary>Identifier of the edited rule.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int RuleId { get; set; }

    /// <inheritdoc />
    protected override int? EditedRuleId => RuleId;
}

/// <summary>Shared create/edit logic: permission gates, index ownership, server validation and concurrency.</summary>
public abstract class RuleEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    ILuceneIndexManager indexManager,
    IInfoProvider<RuleInfo> rules,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IServiceProvider serviceProvider)
    : ModelEditPage<RuleEditModel>(formItemCollectionProvider, formDataBinder)
{
    private RuleEditModel? model;

    /// <summary>Refuses a save when someone else changed the rule after the form loaded it.</summary>
    internal static string ConcurrencyMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.edit.concurrency");

    /// <summary>Refuses a save of a rule that was deleted or belongs to another index.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.edit.missing");

    /// <summary>Refuses a validation request for a field the rule editor does not have.</summary>
    internal static string UnknownSectionMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.edit.unknownsection");

    /// <summary>Identifier of the index, bound from the section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The edited rule, or null on the create page.</summary>
    protected abstract int? EditedRuleId { get; }

    /// <inheritdoc />
    protected override RuleEditModel Model =>
        model ??= EditedRuleId is { } id && FindRule(id) is { } rule ? RuleEditMapping.FromRule(StoredRule.From(rule)) : new RuleEditModel();

    /// <summary>The index must exist and, when editing, the rule must belong to it.</summary>
    public override Task<PageValidationResult> ValidatePage()
    {
        var result = SearchTuningSectionPage.Validate(indexManager, IndexIdentifier);
        if (result.IsValid && EditedRuleId is { } id && FindRule(id) is null)
        {
            result = new PageValidationResult { IsValid = false, ErrorMessageKey = SearchTuningSectionPage.IndexMissingMessageKey };
        }

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        if (!(await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_RULES)).Succeeded)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        await base.ConfigurePage();
    }

    /// <summary>Gives the conditions and actions components this page's index; Kentico also builds the items this way for component commands.</summary>
    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        foreach (var component in items.OfType<RuleActionsFormComponent>())
        {
            component.IndexIdentifier = IndexIdentifier;
        }

        foreach (var component in items.OfType<RuleConditionsFormComponent>())
        {
            component.IndexIdentifier = IndexIdentifier;
        }

        // Saving stays allowed while a test changes the rule; the callout says what the test does with it.
        if (EditedRuleId is { } id && FindRule(id) is { } rule
            && serviceProvider.GetRequiredService<TestProvider>().RulesInRunningTest(rule.IndexName).TryGetValue(rule.RuleGuid, out var changes))
        {
            foreach (var status in items.OfType<RuleStatusFormComponent>())
            {
                status.InTest = RuleStatusFormComponent.InTestLines(changes);
            }
        }

        return items;
    }

    /// <summary>Saving needs Manage rules; the base command would require the system Update permission, which Site search does not declare.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RULES)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage rules, like saving.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RULES)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>
    /// Validates one editor field's JSON with the checks a save runs, developers' condition settings included; changes nothing. A page command,
    /// unlike a form component command, doesn't put Save in progress.
    /// </summary>
    /// <param name="arguments">The field's section and JSON.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RULES)]
    public async Task<ICommandResponse<RuleJsonValidationResult>> ValidateSection(RuleJsonValidationArguments arguments, CancellationToken cancellationToken)
    {
        RuleJsonSection? section = arguments.Section switch
        {
            nameof(RuleJsonSection.Conditions) => RuleJsonSection.Conditions,
            nameof(RuleJsonSection.Actions) => RuleJsonSection.Actions,
            _ => null,
        };
        IReadOnlyList<RuleError> errors = section is { } known
            ? await RuleSectionValidator.ValidateWithSettings(known, arguments.Value, serviceProvider, cancellationToken)
            : [new RuleError("section", UnknownSectionMessage)];
        return ResponseFrom(new RuleJsonValidationResult(LuceneSuiteAdminResources.Localized(errors)));
    }

    /// <summary>The status of the form's current (unsaved) Enabled and validity values, now; display only, so read-only viewers get it too.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RuleStatusResult>> RuleStatus(RuleStatusArguments arguments) =>
        Task.FromResult(ResponseFrom(RuleStatusFormComponent.Describe(
            arguments.Enabled, RuleStatusFormComponent.ParseUtc(arguments.ValidFromUtc), RuleStatusFormComponent.ParseUtc(arguments.ValidUntilUtc), DateTime.UtcNow)));

    /// <summary>Every registered condition and action type with its name, description and icon in the editor's admin language; display only, so read-only viewers get it too.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RuleTypeListResult>> RuleTypes() => Task.FromResult(ResponseFrom(Rules.RuleTypes.List(Registry)));

    /// <summary>The settings form of one condition or action holding its stored values; display only, so read-only viewers get it too.</summary>
    /// <param name="arguments">The entry's kind, type and stored settings.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RuleEntryFormResult>> RuleEntryForm(RuleEntryFormArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Form(Registry, PropertiesForm, arguments, cancellationToken));

    /// <summary>Checks one condition's or action's edited settings with its type's rules and returns them as stored, or each field's error; changes nothing.</summary>
    /// <param name="arguments">The entry's kind, type and field values.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_RULES)]
    public async Task<ICommandResponse<RuleEntryValidationResult>> RuleEntryValidate(RuleEntryValidateArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Validate(Registry, PropertiesForm, arguments, cancellationToken));

    /// <summary>The fields the section's index holds, for the "query matches a field" condition; display only, so read-only viewers get them too.</summary>
    /// <returns>The field names, ordinal-sorted and without internal ones, and whether the index could be read; none for a missing index.</returns>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RuleIndexFieldsResult>> IndexFields()
    {
        var catalog = indexManager.GetIndex(IndexIdentifier) is { } index
            ? serviceProvider.GetRequiredService<IndexFieldCatalog>().Read(index)
            : new IndexFieldCatalogResult([], false);
        // Fields named with a leading "$" (such as the facet field) are the index's own bookkeeping, not content a query can match.
        var fields = catalog.Fields.Where(field => !field.StartsWith('$')).ToList();
        return Task.FromResult(ResponseFrom(new RuleIndexFieldsResult(fields, catalog.Readable)));
    }

    /// <inheritdoc />
    protected override async Task<ICommandResponse> ProcessFormData(RuleEditModel model, ICollection<IFormItem> formItems)
    {
        string indexName = indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty;

        // Re-read the row for the ownership and concurrency checks.
        var rule = EditedRuleId is { } id ? FindRule(id) : new RuleInfo { IndexName = indexName };
        if (rule is null)
        {
            return await Failure(formItems, MissingMessage);
        }

        var stored = EditedRuleId is null ? StoredRule.New : StoredRule.From(rule);
        if (EditedRuleId is not null && RuleEditMapping.IsStale(model.LoadedVersion, stored))
        {
            formItems.OfType<RuleStatusFormComponent>().Single().Conflict = true;
            return await Failure(formItems, ConcurrencyMessage);
        }

        var parsed = RuleEditMapping.Validate(model, stored, indexName, serviceProvider.GetRequiredService<ContactGroupNames>());
        var errors = parsed.Definition is null
            ? parsed.Errors
            : await RuleEditMapping.CheckSettings(model.Conditions, model.Actions, Registry, PropertiesForm, CancellationToken.None);
        if (parsed.Definition is not { } definition || errors.Count > 0)
        {
            return await Failure(formItems, string.Join(" ", errors.Select(error => LuceneSuiteAdminResources.Format("lucenesuite.admin.common.patherror", error.Path, LuceneSuiteAdminResources.Message(error)))));
        }

        RuleEditMapping.Apply(model, definition, stored).CopyTo(rule);
        rules.Set(rule);

        // Kentico's client ignores the items of a successful submit, so an edit reloads the page (refetched even at the same URL) to get the new version token.
        string url = pageLinkGenerator.GetPath<RuleEditPage>(new PageParameterValues
        {
            { typeof(SearchTuningSectionPage), IndexIdentifier },
            { typeof(RuleEditPage), rule.RuleID },
        });
        return NavigateTo(url, refetchAllTemplates: EditedRuleId is not null).AddSuccessMessage(EditedRuleId is null
            ? LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.edit.created")
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.edit.saved"));
    }

    /// <summary>The registered condition and action types.</summary>
    private RuleTypeRegistry Registry => serviceProvider.GetRequiredService<RuleTypeRegistry>();

    /// <summary>Kentico's form engine over a condition's or action's settings class.</summary>
    private RulePropertiesForm PropertiesForm => ActivatorUtilities.CreateInstance<RulePropertiesForm>(serviceProvider);

    private RuleInfo? FindRule(int ruleId) =>
        RuleOwnership.Find(rules, ruleId, indexManager.GetIndex(IndexIdentifier)?.IndexName ?? string.Empty);

    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
