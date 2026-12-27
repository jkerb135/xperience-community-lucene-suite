using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite;

/// <summary>Where an item is in its publishing life at a moment.</summary>
internal enum PublishStatus
{
    /// <summary>Never published; searches don't use it.</summary>
    Draft,

    /// <summary>Goes live at its publish date; searches don't use it yet.</summary>
    Scheduled,

    /// <summary>Live; searches use it.</summary>
    Published,

    /// <summary>Was live and its unpublish date passed; searches don't use it.</summary>
    Unpublished,
}

/// <summary>When an item (rule, synonym, stopword set or curated suggestion) is live: from <see cref="FromUtc"/> (inclusive) until <see cref="UntilUtc"/> (exclusive).</summary>
/// <param name="FromUtc">When the item went or goes live; null for a draft.</param>
/// <param name="UntilUtc">When the item stopped or stops being live; null while it stays live.</param>
internal readonly record struct Publication(DateTime? FromUtc, DateTime? UntilUtc)
{
    /// <summary>A draft: never published.</summary>
    public static Publication Draft => default;

    /// <summary>Live at every moment; for items that are not stored, such as report segments read as rules.</summary>
    public static Publication Always => new(DateTime.MinValue, null);

    /// <summary>The status at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The moment, in UTC.</param>
    /// <returns>Draft without a publish date, Unpublished once the unpublish date passed, Scheduled before the publish date, else Published.</returns>
    public PublishStatus StatusAt(DateTime nowUtc) =>
        FromUtc is not { } from ? PublishStatus.Draft
        : UntilUtc <= nowUtc ? PublishStatus.Unpublished
        : from > nowUtc ? PublishStatus.Scheduled
        : PublishStatus.Published;

    /// <summary>Whether searches at <paramref name="nowUtc"/> use the item.</summary>
    /// <param name="nowUtc">The moment, in UTC.</param>
    public bool IsLiveAt(DateTime nowUtc) => StatusAt(nowUtc) == PublishStatus.Published;

    /// <summary>The first moment after <paramref name="nowUtc"/> at which <see cref="IsLiveAt"/> can change.</summary>
    /// <param name="nowUtc">The moment, in UTC.</param>
    /// <returns>The publish or unpublish date still ahead, earliest first; null when neither is.</returns>
    public DateTime? NextChangeAfter(DateTime nowUtc) =>
        FromUtc > nowUtc ? FromUtc
        : UntilUtc > nowUtc ? UntilUtc
        : null;

    /// <summary>The error of a publication that can't be stored, or null.</summary>
    /// <returns>An unpublish date without a publish date, or one not later than it.</returns>
    public ValidationText? Error() =>
        UntilUtc is not { } until ? null
        : FromUtc is not { } from ? ValidationTexts.UnpublishWithoutPublish
        : until <= from ? ValidationTexts.UnpublishAfterPublish
        : null;
}

/// <summary>A stored item with a <see cref="Publication"/>.</summary>
internal interface IPublishable
{
    /// <summary>When the item went or goes live; null for a draft.</summary>
    DateTime? PublishedFromUtc { get; set; }

    /// <summary>When the item stopped or stops being live; null while it stays live.</summary>
    DateTime? PublishedUntilUtc { get; set; }

    /// <summary>Last change, maintained by Kentico; the version token of the publish commands.</summary>
    DateTime LastModified { get; }
}

/// <summary>Reads and writes the <see cref="Publication"/> of an <see cref="IPublishable"/>.</summary>
internal static class PublishableExtensions
{
    /// <summary>The item's publication.</summary>
    /// <param name="item">The stored item.</param>
    public static Publication Publication(this IPublishable item) => new(item.PublishedFromUtc, item.PublishedUntilUtc);

    /// <summary>Sets the item's publish dates; doesn't save it.</summary>
    /// <param name="item">The stored item.</param>
    /// <param name="publication">The new dates.</param>
    public static void SetPublication(this IPublishable item, Publication publication)
    {
        item.PublishedFromUtc = publication.FromUtc;
        item.PublishedUntilUtc = publication.UntilUtc;
    }
}
