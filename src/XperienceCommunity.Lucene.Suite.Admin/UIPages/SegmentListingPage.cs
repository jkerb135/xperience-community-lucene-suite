using System.Globalization;

using CMS.Base;
using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin;
using XperienceCommunity.Lucene.Suite.Admin.Resources;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Segments;

[assembly: UIPage(
    parentType: typeof(SiteSearchApplication),
    slug: "segments",
    uiPageType: typeof(SegmentListingPage),
    name: "{$lucenesuite.admin.segments.name$}",
    templateName: TemplateNames.LISTING,
    order: 100,
    Icon = Icons.PersonalisationVariants)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The site's report segments: name, status, conditions and since when searches are counted; create and delete need Manage segments.</summary>
/// <param name="segments">Kentico provider of segment rows.</param>
/// <param name="permissionEvaluator">Checks whether the user may manage segments.</param>
/// <param name="eventLog">Receives one line per deleted segment.</param>
/// <param name="serviceProvider">Resolves the registered rule types, which name developers' conditions.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class SegmentListingPage(
    IInfoProvider<SegmentInfo> segments,
    IUIPermissionEvaluator permissionEvaluator,
    IEventLogService eventLog,
    IServiceProvider serviceProvider) : ListingPage
{
    /// <summary>Shown when a delete names a segment that no longer exists.</summary>
    internal static string MissingMessage => LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.missing");

    /// <inheritdoc />
    protected override string ObjectType => SegmentInfo.OBJECT_TYPE;

    /// <inheritdoc />
    public override async Task ConfigurePage()
    {
        var registry = serviceProvider.GetRequiredService<RuleTypeRegistry>();
        // Formatters return plain strings; the native listing renders them as text, never as markup.
        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(SegmentInfo.DisplayName), LuceneSuiteAdminResources.Get("lucenesuite.admin.common.name"), searchable: true, defaultSortDirection: SortTypeEnum.Asc, minWidth: 18, maxWidth: 50)
            .AddComponentColumn(
                nameof(SegmentInfo.Enabled),
                NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT,
                LuceneSuiteAdminResources.Get("lucenesuite.admin.common.status"),
                minWidth: 12,
                maxWidth: 12,
                modelRetriever: (value, _) => StatusCell(value is true))
            .AddColumn(nameof(SegmentInfo.Conditions), LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.column.conditions"), sortable: false, minWidth: 24, formatter: (value, _) => RuleSummaries.Conditions(value as string, registry))
            .AddColumn(nameof(SegmentInfo.RecordedSinceUtc), LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.column.recordedsince"), minWidth: 14, maxWidth: 16, formatter: (value, _) => RecordedSince(value as DateTime?));
        PageConfiguration.PageSizes = [25];
        if (!segments.Get().Column(nameof(SegmentInfo.SegmentID)).TopN(1).Any())
        {
            PageConfiguration.Callouts = [EmptyCallout()];
        }

        PageConfiguration.AddEditRowAction<SegmentEditPage>();

        // Shown only to roles that may use them; the commands check the permission again on the server.
        if ((await permissionEvaluator.Evaluate(SiteSearchPermissions.MANAGE_SEGMENTS)).Succeeded)
        {
            PageConfiguration.HeaderActions.AddLink<SegmentCreatePage>(LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.create.name"), Icons.Plus);
            PageConfiguration.TableActions.AddDeleteAction(nameof(Delete), actionStateEvaluator: ConfirmDelete);
        }

        await base.ConfigurePage();
    }

    /// <summary>Deletes a segment and logs one line naming it.</summary>
    /// <param name="id">Identifier of the segment.</param>
    /// <returns>A reload with "Segment deleted.", or an error when the segment no longer exists; nothing is deleted then.</returns>
    [PageCommand(Permission = SiteSearchPermissions.MANAGE_SEGMENTS)]
    public override Task<ICommandResponse<RowActionResult>> Delete(int id)
    {
        var response = ResponseFrom(new RowActionResult(true));
        if (segments.Get().WhereEquals(nameof(SegmentInfo.SegmentID), id).FirstOrDefault() is not { } segment)
        {
            return Task.FromResult(response.AddErrorMessage(MissingMessage));
        }

        segments.Delete(segment);
        eventLog.LogInformation("LuceneSuite", "SEGMENT_DELETE", LogLine("lucenesuite.admin.segments.log.deleted", segment));
        return Task.FromResult(response.AddSuccessMessage(LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.deleted")));
    }

    /// <summary>The status cell: Enabled as success (check circle), Disabled in the default color (minus circle).</summary>
    /// <param name="enabled">Whether the segment is enabled.</param>
    /// <returns>The cell's props.</returns>
    internal static SimpleStatusNamedComponentCellProps StatusCell(bool enabled) => enabled
        ? new() { Label = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.status.enabled"), IconName = Icons.CheckCircle, IconColor = Color.SuccessIcon, LabelColor = Color.SuccessText }
        : new() { Label = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.status.disabled"), IconName = Icons.MinusCircle, IconColor = Color.IconDefault, LabelColor = Color.TextDefaultOnLight };

    /// <summary>The UTC day a segment was first enabled, as the listing shows it, or "Not yet".</summary>
    /// <param name="stored">The column's value as the listing reads it: server-local time, as Kentico stores dates; null when never enabled.</param>
    /// <param name="zone">The server's time zone; null is this machine's, the one Kentico stores dates in.</param>
    /// <returns>Such as "2026-12-17".</returns>
    internal static string RecordedSince(DateTime? stored, TimeZoneInfo? zone = null) =>
        ServerTime.ToUtc(stored, zone)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.notyet");

    /// <summary>One event log line about a segment: its name (at most 100 characters) and identifier, never its conditions.</summary>
    /// <param name="key">The line's resource key, which takes the name and the identifier.</param>
    /// <param name="segment">The segment.</param>
    /// <returns>The line.</returns>
    internal static string LogLine(string key, SegmentInfo segment) =>
        LuceneSuiteAdminResources.Format(key, segment.DisplayName.Length > 100 ? segment.DisplayName[..100] + "…" : segment.DisplayName, segment.SegmentID);

    /// <summary>Asks before a delete, naming the segment; destructive.</summary>
    /// <param name="action">The row's delete action.</param>
    /// <param name="row">The row.</param>
    internal static void ConfirmDelete(ActionConfiguration action, IDataContainer row)
    {
        action.ConfirmationConfiguration ??= new ConfirmationConfiguration();
        action.ConfirmationConfiguration.Title = LuceneSuiteAdminResources.Format("lucenesuite.admin.segments.delete.title", row[nameof(SegmentInfo.DisplayName)] as string ?? string.Empty);
        action.ConfirmationConfiguration.Detail = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.delete.detail");
        // The name is stored data: never rendered as markup.
        action.ConfirmationConfiguration.DetailAsHtml = false;
        action.ConfirmationConfiguration.Button = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.delete.button");
        action.ConfirmationConfiguration.Destructive = true;
    }

    /// <summary>Shown while there are no segments, so an empty list explains what segments are for.</summary>
    private static CalloutConfiguration EmptyCallout() => new()
    {
        Headline = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.empty.title"),
        Content = LuceneSuiteAdminResources.Get("lucenesuite.admin.segments.empty"),
        Type = CalloutType.QuickTip,
        Placement = CalloutPlacement.OnDesk,
    };
}
