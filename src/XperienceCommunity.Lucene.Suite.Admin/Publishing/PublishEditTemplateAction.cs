using Kentico.Xperience.Admin.Base;

namespace XperienceCommunity.Lucene.Suite.Admin.Publishing;

/// <summary>
/// The publish split button in the edit page's toolbar, beside Save, of a saved rule, synonym, stopword set or curated suggestion: Publish,
/// Publish and schedule, Cancel schedule, Unpublish and Schedule unpublish, which call the page's Publish command on the saved item.
/// </summary>
public sealed class PublishEditTemplateAction : IEditTemplateActionComponent
{
    /// <inheritdoc />
    public string ClientComponentName => "@xperience-community/lucene-suite/Publish";

    /// <summary>Draft, Scheduled, Published or Unpublished, when the page loaded.</summary>
    public string Status { get; init; } = nameof(PublishStatus.Draft);

    /// <summary>When the item went or goes live, as a UTC ISO 8601 instant; null for a draft.</summary>
    public string? FromUtc { get; init; }

    /// <summary>When the item stopped or stops being live, as a UTC ISO 8601 instant; null while it stays live.</summary>
    public string? UntilUtc { get; init; }

    /// <summary>The item's version, which the Publish command checks.</summary>
    public string? Version { get; init; }

    /// <summary>Adds the publish button to the page's toolbar for a saved item the editor may manage; does nothing on the create page.</summary>
    /// <param name="page">The edit page's configuration.</param>
    /// <param name="item">The stored item; null on the create page.</param>
    /// <param name="canManage">Whether the editor may change the item.</param>
    /// <param name="nowUtc">The moment the status is worked out for.</param>
    internal static void AddTo(EditConfiguration page, IPublishable? item, bool canManage, DateTime nowUtc)
    {
        if (item is null || !canManage)
        {
            return;
        }

        var publication = item.Publication();
        page.AdditionalActions.Add(new PublishEditTemplateAction
        {
            Status = publication.StatusAt(nowUtc).ToString(),
            FromUtc = PublishStatusFormComponent.Iso(publication.FromUtc),
            UntilUtc = PublishStatusFormComponent.Iso(publication.UntilUtc),
            Version = PublishCommand.VersionOf(item.LastModified),
        });
    }
}
