using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Segments;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Segments;

[assembly: UIPage(
    parentType: typeof(SegmentListingPage),
    slug: "create",
    uiPageType: typeof(SegmentCreatePage),
    name: "{$lucenesuite.admin.segments.create.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

[assembly: UIPage(
    parentType: typeof(SegmentListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(SegmentEditPage),
    name: "{$lucenesuite.admin.segments.edit.name$}",
    templateName: TemplateNames.EDIT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>Creates a report segment.</summary>
[UIEvaluatePermission(SiteSearchPermissions.MANAGE_SEGMENTS)]
public sealed class SegmentCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<SegmentInfo> segments,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : SegmentEditPageBase(formItemCollectionProvider, formDataBinder, segments, permissionEvaluator, pageLinkGenerator, eventLog, serviceProvider)
{
    /// <inheritdoc />
    protected override int? EditedSegmentId => null;
}

/// <summary>Edits one report segment; read-only without Manage segments.</summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SegmentEditPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<SegmentInfo> segments,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : SegmentEditPageBase(formItemCollectionProvider, formDataBinder, segments, permissionEvaluator, pageLinkGenerator, eventLog, serviceProvider)
{
    /// <summary>Identifier of the edited segment.</summary>
    [PageParameter(typeof(IntPageModelBinder))]
    public int SegmentId { get; set; }

    /// <inheritdoc />
    protected override int? EditedSegmentId => SegmentId;
}

/// <summary>
/// Shared create/edit logic: the conditions editor without index-bound conditions, server validation, the limit of enabled segments, and the
/// first-enabled time. Every command that changes or checks a segment for saving needs Manage segments.
/// </summary>
public abstract class SegmentEditPageBase(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<SegmentInfo> segments,
    IUIPermissionEvaluator permissionEvaluator,
    IPageLinkGenerator pageLinkGenerator,
    IEventLogService eventLog,
    IServiceProvider serviceProvider)
    : ModelEditPage<SegmentEditModel>(formItemCollectionProvider, formDataBinder)
{
    private SegmentEditModel? model;

    /// <summary>Refuses a save of a segment that was deleted.</summary>
    internal static string MissingMessage => SegmentListingPage.MissingMessage;

    /// <summary>Refuses enabling a segment when the most segments are already enabled.</summary>
    internal static string TooManyEnabledMessage => LuceneSuiteAdminResources.Format("lucenesuite.admin.segments.toomanyenabled", SegmentInfo.MaxEnabled);

    /// <summary>The edited segment, or null on the create page.</summary>
    protected abstract int? EditedSegmentId { get; }

    /// <inheritdoc />
    protected override SegmentEditModel Model =>
        model ??= EditedSegmentId is { } id && Find(id) is { } segment
            ? new SegmentEditModel { DisplayName = segment.DisplayName, Enabled = segment.Enabled, Conditions = Readable(segment.Conditions) }
            : new SegmentEditModel();

    /// <summary>When editing, the segment must exist.</summary>
    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(EditedSegmentId is { } id && Find(id) is null
            ? new PageValidationResult { IsValid = false, ErrorMessageKey = "lucenesuite.admin.segments.missing" }
            : new PageValidationResult { IsValid = true });

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        if (!(await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SEGMENTS)).Succeeded)
        {
            PageConfiguration.EditMode = FormEditMode.ReadOnly;
            PageConfiguration.SubmitConfiguration.Visible = false;
        }

        await base.ConfigurePage();
    }

    /// <summary>Saving needs Manage segments; the base command would require the system Update permission, which Site search does not declare.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEGMENTS)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    /// <summary>Form change round trips need Manage segments, like saving.</summary>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEGMENTS)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    /// <summary>Validates the conditions editor's JSON with the checks a save runs; changes nothing.</summary>
    /// <param name="arguments">The field's section (only Conditions) and JSON.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEGMENTS)]
    public async Task<ICommandResponse<RuleJsonValidationResult>> ValidateSection(RuleJsonValidationArguments arguments, CancellationToken cancellationToken)
    {
        IReadOnlyList<RuleError> errors = arguments.Section == nameof(RuleJsonSection.Conditions)
            ? await RuleSectionValidator.ValidateWithSettings(RuleJsonSection.SegmentConditions, arguments.Value, serviceProvider, cancellationToken)
            : [new RuleError("section", RuleEditPageBase.UnknownSectionMessage)];
        return ResponseFrom(new RuleJsonValidationResult(LuceneSuiteAdminResources.Localized(errors)));
    }

    /// <summary>The condition types a segment can use, with their names, descriptions and icons; display only, so read-only viewers get them too.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<RuleTypeListResult>> RuleTypes() => Task.FromResult(ResponseFrom(SegmentTypes(Registry)));

    /// <summary>The settings form of one condition holding its stored values; display only, so read-only viewers get it too.</summary>
    /// <param name="arguments">The entry's kind, type and stored settings.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RuleEntryFormResult>> RuleEntryForm(RuleEntryFormArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Form(Registry, PropertiesForm, arguments, cancellationToken));

    /// <summary>Checks one condition's edited settings with its type's rules and returns them as stored, or each field's error; changes nothing.</summary>
    /// <param name="arguments">The entry's kind, type and field values.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEGMENTS)]
    public async Task<ICommandResponse<RuleEntryValidationResult>> RuleEntryValidate(RuleEntryValidateArguments arguments, CancellationToken cancellationToken) =>
        ResponseFrom(await Rules.RuleTypes.Validate(Registry, PropertiesForm, arguments, cancellationToken));

    /// <summary>The registered condition types without actions and without the ones that need the searched index.</summary>
    /// <param name="registry">The registered types.</param>
    /// <returns>The types in the rule editor's order.</returns>
    internal static RuleTypeListResult SegmentTypes(RuleTypeRegistry registry) => new([.. Rules.RuleTypes.List(registry).Types
        .Where(type => type.Kind == Rules.RuleTypes.ConditionKind && !string.Equals(type.Identifier, RulePresets.QueryMatchesField, StringComparison.OrdinalIgnoreCase))]);

    /// <inheritdoc />
    protected override async Task<ICommandResponse> ProcessFormData(SegmentEditModel model, ICollection<IFormItem> formItems)
    {
        // Re-read the row, so a segment deleted while the form was open is not saved again.
        var segment = EditedSegmentId is { } id ? Find(id) : new SegmentInfo();
        if (segment is null)
        {
            return await Failure(formItems, MissingMessage);
        }

        var errors = await RuleSectionValidator.ValidateWithSettings(RuleJsonSection.SegmentConditions, model.Conditions, serviceProvider, CancellationToken.None);
        if (errors.Count > 0)
        {
            return await Failure(formItems, string.Join(" ", errors.Select(error => LuceneSuiteAdminResources.Format("lucenesuite.admin.common.patherror", error.Path, LuceneSuiteAdminResources.Message(error)))));
        }

        segment.DisplayName = model.DisplayName;
        segment.Conditions = Readable(model.Conditions);
        segment.Enabled = model.Enabled;
        // Reports count a segment from its first enabling on; turning it off and on again keeps that start.
        if (model.Enabled && segment.RecordedSinceUtc is null)
        {
            segment.RecordedSinceUtc = DateTime.UtcNow;
        }

        if (!SaveWithinLimit(segment))
        {
            return await Failure(formItems, TooManyEnabledMessage);
        }

        eventLog.LogInformation("LuceneSuite", "SEGMENT_SAVE", SegmentListingPage.LogLine("lucenesuite.admin.segments.log.saved", segment));

        string url = pageLinkGenerator.GetPath<SegmentEditPage>(new PageParameterValues { { typeof(SegmentEditPage), segment.SegmentID } });
        return NavigateTo(url, refetchAllTemplates: EditedSegmentId is not null).AddSuccessMessage(EditedSegmentId is null
            ? LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.created")
            : LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.saved"));
    }

    /// <summary>Conditions in the grouped shape whatever shape they are stored in; unreadable ones as stored, so the editor shows their errors.</summary>
    /// <param name="conditions">The conditions JSON.</param>
    /// <returns>The JSON the editor and the database hold.</returns>
    private static string Readable(string conditions) =>
        // The serializer reads whole rules, which need an action: an empty custom data action stands in for the segment's none.
        RuleSerializer.Parse(new RuleMetadata(0, "segment", 1, Publication.Always), conditions, """{"userData":{}}""").Definition is { } definition
            ? RuleSerializer.Write(definition).Conditions
            : conditions;

    /// <summary>The registered condition and action types.</summary>
    private RuleTypeRegistry Registry => serviceProvider.GetRequiredService<RuleTypeRegistry>();

    /// <summary>Kentico's form engine over a condition's settings class.</summary>
    private RulePropertiesForm PropertiesForm => ActivatorUtilities.CreateInstance<RulePropertiesForm>(serviceProvider);

    /// <summary>
    /// Writes the segment unless it is enabled and the most segments other than it are enabled already. Enabling saves hold one database lock
    /// from the count to the write, so concurrent saves can't enable more than <see cref="SegmentInfo.MaxEnabled"/>.
    /// </summary>
    /// <param name="segment">The segment with its new values.</param>
    /// <returns>False when the limit refused it; nothing is written then.</returns>
    private bool SaveWithinLimit(SegmentInfo segment)
    {
        using var scope = new CMSTransactionScope();
        if (segment.Enabled)
        {
            // Held until the transaction ends; a negative result means it was not granted within 10 seconds.
            ConnectionHelper.ExecuteQuery(
                """
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = 'LuceneSuite.Segment.Enabled', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
                IF @result < 0 THROW 50000, 'The segment lock was not granted.', 1;
                """,
                new QueryDataParameters(),
                QueryTypeEnum.SQLQuery);
            if (OtherEnabled(segment.SegmentID) >= SegmentInfo.MaxEnabled)
            {
                return false;
            }
        }

        segments.Set(segment);
        scope.Commit();
        return true;
    }

    /// <summary>How many segments other than <paramref name="segmentId"/> are enabled.</summary>
    private int OtherEnabled(int segmentId) =>
        segments.Get().WhereTrue(nameof(SegmentInfo.Enabled)).WhereNotEquals(nameof(SegmentInfo.SegmentID), segmentId).Count;

    /// <summary>Reads one segment from the database; null when it does not exist.</summary>
    private SegmentInfo? Find(int segmentId) => segments.Get().WhereEquals(nameof(SegmentInfo.SegmentID), segmentId).FirstOrDefault();

    /// <summary>A refused save: the form stays open with its values and shows <paramref name="message"/>.</summary>
    private async Task<ICommandResponse> Failure(ICollection<IFormItem> formItems, string message) =>
        ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure) { Items = await formItems.OnlyVisible().GetClientProperties() })
            .AddErrorMessage(message);
}
