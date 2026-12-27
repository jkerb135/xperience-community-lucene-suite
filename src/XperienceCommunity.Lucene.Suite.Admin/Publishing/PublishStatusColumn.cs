using CMS.Base;
using CMS.Core;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.Publishing;

/// <summary>The publish status badge of a listing row, as the content hub shows it: an icon and a word, never color alone.</summary>
internal static class PublishStatusColumn
{
    /// <summary>
    /// Adds the Status column, which reads both publish dates of each row; the unpublish date is loaded through a hidden column.
    /// </summary>
    /// <param name="columns">The listing's columns.</param>
    /// <param name="cell">The badge of a row from its publication; null uses <see cref="Cell(Publication, DateTime)"/> at the moment of the load.</param>
    /// <returns>The columns.</returns>
    public static IList<ColumnConfiguration> AddPublishStatusColumn(this IList<ColumnConfiguration> columns, Func<Publication, IDataContainer, SimpleStatusNamedComponentCellProps>? cell = null)
    {
        var nowUtc = DateTime.UtcNow;
        return columns
            .AddColumn(nameof(IPublishable.PublishedUntilUtc), nameof(IPublishable.PublishedUntilUtc), visible: false)
            .AddComponentColumn(
                nameof(IPublishable.PublishedFromUtc),
                NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT,
                LuceneSuiteAdminResources.Get("lucenesuite.admin.common.status"),
                sortable: false,
                minWidth: 14,
                maxWidth: 16,
                modelRetriever: (value, row) =>
                {
                    // Kentico stores the dates in server-local time.
                    var publication = new Publication(ServerTime.ToUtc(value as DateTime?), ServerTime.ToUtc(row[nameof(IPublishable.PublishedUntilUtc)] as DateTime?));
                    return cell is null ? Cell(publication, nowUtc) : cell(publication, row);
                });
    }

    /// <summary>The badge of a publication: Published as success (check circle); Draft (edit), Scheduled (clock) and Unpublished (minus circle) in the default color.</summary>
    /// <param name="publication">The item's publication.</param>
    /// <param name="nowUtc">The moment the status is worked out for.</param>
    /// <returns>The cell's props.</returns>
    public static SimpleStatusNamedComponentCellProps Cell(Publication publication, DateTime nowUtc) => publication.StatusAt(nowUtc) switch
    {
        PublishStatus.Published => new() { Label = Label(PublishStatus.Published), IconName = Icons.CheckCircle, IconColor = Color.SuccessIcon, LabelColor = Color.SuccessText },
        PublishStatus.Scheduled => new() { Label = Label(PublishStatus.Scheduled), IconName = Icons.Clock, IconColor = Color.IconDefault, LabelColor = Color.TextDefaultOnLight },
        PublishStatus.Unpublished => new() { Label = Label(PublishStatus.Unpublished), IconName = Icons.MinusCircle, IconColor = Color.IconDefault, LabelColor = Color.TextDefaultOnLight },
        _ => new() { Label = Label(PublishStatus.Draft), IconName = Icons.Edit, IconColor = Color.IconDefault, LabelColor = Color.TextDefaultOnLight },
    };

    /// <summary>A status as editors read it: Draft, Scheduled, Published or Unpublished.</summary>
    /// <param name="status">The status.</param>
    public static string Label(PublishStatus status) => LuceneSuiteAdminResources.Get(status switch
    {
        PublishStatus.Scheduled => "lucenesuite.admin.publish.status.scheduled",
        PublishStatus.Published => "lucenesuite.admin.publish.status.published",
        PublishStatus.Unpublished => "lucenesuite.admin.publish.status.unpublished",
        _ => "lucenesuite.admin.publish.status.draft",
    });
}
